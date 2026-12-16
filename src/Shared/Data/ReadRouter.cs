using System.Net.Sockets;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Shared.Data;

// Decides, per read, whether the read replica may answer it (Requirement 3: read replica).
//
// The replica is used only when it is SAFE:
//   1. replicas are enabled and the replica is not in its failure cooldown, and
//   2. the replica has already replayed every write the reader must see: the current user's own
//      writes plus any extra scopes (e.g. "products" for the shared catalog).
// Otherwise the read goes to the primary. If the replica lags, hangs, or fails mid-query, the read
// fails over cleanly to the primary so a reader never sees stale data after their own write.
public sealed class ReadRouter
{
    private static readonly TimeSpan LsnProbeTimeout = TimeSpan.FromMilliseconds(500);

    private readonly ReadReplicaOptions _options;
    private readonly ReplicaHealth _health;
    private readonly IWritePositionStore _positions;
    private readonly ICurrentUser _currentUser;
    private readonly ReadSourceStatus _status;
    private readonly ILogger<ReadRouter> _logger;

    public ReadRouter(
        IOptions<ReadReplicaOptions> options,
        ReplicaHealth health,
        IWritePositionStore positions,
        ICurrentUser currentUser,
        ReadSourceStatus status,
        ILogger<ReadRouter> logger)
    {
        _options = options.Value;
        _health = health;
        _positions = positions;
        _currentUser = currentUser;
        _status = status;
        _logger = logger;
    }

    // Runs `query` against the replica when safe, otherwise (or on replica failure) the primary.
    public Task<T> ReadAsync<TContext, T>(
        TContext primary,
        TContext replica,
        Func<TContext, CancellationToken, Task<T>> query,
        IReadOnlyCollection<string>? scopes = null,
        CancellationToken cancellationToken = default)
        where TContext : DbContext =>
        ReadAsync(primary, replica, static (db, fn, ct) => fn(db, ct), query, scopes, cancellationToken);

    // Zero-closure overload for pre-compiled EF queries (e.g., ProductRepository.GetByIdAsync).
    public async Task<T> ReadAsync<TContext, TState, T>(
        TContext primary,
        TContext replica,
        Func<TContext, TState, CancellationToken, Task<T>> query,
        TState state,
        IReadOnlyCollection<string>? scopes = null,
        CancellationToken cancellationToken = default)
        where TContext : DbContext
    {
        if (await CanUseReplicaAsync(replica, scopes, cancellationToken))
        {
            try
            {
                var result = await query(replica, state, cancellationToken);
                _status.Record(ReadSource.Replica);
                return result;
            }
            catch (Exception ex) when (IsReplicaProblem(ex, out var replicaDown))
            {
                if (replicaDown) _health.ReportFailure();
                _logger.LogWarning(ex, "Replica read failed; retrying on the primary");
            }
        }

        var primaryResult = await query(primary, state, cancellationToken);
        _status.Record(ReadSource.Primary);
        return primaryResult;
    }

    private async Task<bool> CanUseReplicaAsync(
        DbContext replica,
        IReadOnlyCollection<string>? scopes,
        CancellationToken cancellationToken)
    {
        if (!_options.Enabled || _health.IsUnavailable) return false;

        var scopeCount = (scopes?.Count ?? 0) + (_currentUser.UserId.HasValue ? 1 : 0);
        if (scopeCount == 0) return true; // no user or catalog write scopes to check

        var allScopes = new List<string>(scopeCount);
        if (scopes is { Count: > 0 }) allScopes.AddRange(scopes);
        if (_currentUser.UserId is { } userId) allScopes.Add(ConsistencyScopes.User(userId));

        bool known;
        WalPosition? required;
        try
        {
            (known, required) = await _positions.GetLatestAsync(allScopes);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Could not query write positions; falling back to primary");
            return false;
        }

        if (!known) return false;          // can't tell what must be visible -> be safe
        if (required is null) return true; // nothing written recently in these scopes

        using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        probeCts.CancelAfter(LsnProbeTimeout);

        try
        {
            // When in recovery, compare replay LSN (NULL while initializing -> false).
            // When not in recovery (e.g., promoted target), treat as caught up instead of logging false lag.
            var caughtUp = await replica.Database
                .SqlQuery<bool?>(
                    $"SELECT COALESCE(pg_last_wal_replay_lsn() >= {required.Value.ToString()}::pg_lsn, NOT pg_is_in_recovery()) AS \"Value\"")
                .SingleAsync(probeCts.Token);

            if (caughtUp != true)
                _logger.LogDebug("Replica has not replayed {Position} yet; reading from the primary", required.Value);

            return caughtUp == true;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _health.ReportFailure();
            _logger.LogWarning("Replica WAL position probe timed out after {TimeoutMs}ms; reading from the primary", LsnProbeTimeout.TotalMilliseconds);
            return false;
        }
        catch (Exception ex) when (IsReplicaProblem(ex, out var replicaDown))
        {
            if (replicaDown) _health.ReportFailure();
            _logger.LogWarning(ex, "Could not check replica position; reading from the primary");
            return false;
        }
    }

    private static bool IsReplicaProblem(Exception ex, out bool replicaDown)
    {
        replicaDown = false;
        if (ex is OperationCanceledException) return false;

        if (Find<PostgresException>(ex) is { } pg)
        {
            // 40001: "canceling statement due to conflict with recovery" - normal on a hot standby.
            if (pg.SqlState == PostgresErrorCodes.SerializationFailure) return true;

            // 08xxx connection errors, 57xxx shutdown/starting up, 53300 too many connections.
            if (pg.SqlState.StartsWith("08") || pg.SqlState.StartsWith("57") || pg.SqlState == PostgresErrorCodes.TooManyConnections)
            {
                replicaDown = true;
                return true;
            }

            return false; // real SQL error: primary would fail the same way
        }

        if (Find<NpgsqlException>(ex) is not null || Find<SocketException>(ex) is not null || Find<TimeoutException>(ex) is not null)
        {
            replicaDown = true;
            return true;
        }

        return false;
    }

    private static TException? Find<TException>(Exception? ex) where TException : Exception
    {
        for (; ex is not null; ex = ex.InnerException)
            if (ex is TException match) return match;
        return null;
    }
}