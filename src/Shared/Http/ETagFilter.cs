using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace Shared.Http;

/// <summary>
/// HTTP caching with ETag (Requirement 3).
/// Streams the serialized payload directly into SHA-256 without allocating a full response buffer.
/// Returns 304 Not Modified when If-None-Match matches, while Cache-Control: private, no-cache, must-revalidate
/// forces revalidation so product updates appear immediately.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class ETagAttribute : Attribute, IFilterFactory
{
    public bool IsReusable => true;

    public IFilterMetadata CreateInstance(IServiceProvider serviceProvider)
    {
        var jsonOptions = serviceProvider
            .GetService<IOptions<JsonOptions>>()?
            .Value.JsonSerializerOptions;

        return new ETagFilter(jsonOptions);
    }
}

public sealed class ETagFilter(JsonSerializerOptions? jsonOptions = null) : IAsyncResultFilter
{
    private static readonly JsonSerializerOptions FallbackJsonOptions = new(JsonSerializerDefaults.Web);
    private readonly JsonSerializerOptions _jsonOptions = jsonOptions ?? FallbackJsonOptions;

    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        var request = context.HttpContext.Request;
        var response = context.HttpContext.Response;

        if ((!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method)) ||
            context.Result is not ObjectResult { StatusCode: null or StatusCodes.Status200OK, Value: not null } ok)
        {
            await next();
            return;
        }

        var etag = ComputeStrongETag(ok.Value, _jsonOptions);

        response.Headers.ETag = etag.ToString();
        response.Headers.CacheControl = "private, no-cache, must-revalidate";
        AppendVary(response.Headers, HeaderNames.Authorization);
        AppendVary(response.Headers, HeaderNames.AcceptEncoding);

        var clientTags = request.GetTypedHeaders().IfNoneMatch;
        if (clientTags is { Count: > 0 } &&
            clientTags.Any(t => t.Equals(EntityTagHeaderValue.Any) || t.Compare(etag, useStrongComparison: false)))
        {
            context.Result = new StatusCodeResult(StatusCodes.Status304NotModified);
        }

        await next();
    }

    private static EntityTagHeaderValue ComputeStrongETag(object value, JsonSerializerOptions options)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var hashStream = new IncrementalHashStream(hasher);

        JsonSerializer.Serialize(hashStream, value, value.GetType(), options);

        Span<byte> digest = stackalloc byte[32];
        hasher.GetHashAndReset(digest);

        return new EntityTagHeaderValue($"\"{Convert.ToBase64String(digest[..16])}\"");
    }

    private static void AppendVary(IHeaderDictionary headers, string value)
    {
        foreach (var existing in headers.Vary)
        {
            if (existing is not null &&
                existing.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                        .Contains(value, StringComparer.OrdinalIgnoreCase))
            {
                return;
            }
        }

        headers.Append(HeaderNames.Vary, value);
    }

    private sealed class IncrementalHashStream(IncrementalHash hasher) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count) =>
            hasher.AppendData(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer) =>
            hasher.AppendData(buffer);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            hasher.AppendData(buffer.Span);
            return ValueTask.CompletedTask;
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            hasher.AppendData(buffer.AsSpan(offset, count));
            return Task.CompletedTask;
        }

        public override void Flush() { }
        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}