namespace Shared.Observability;

public sealed class CorrelationIdHandler : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (Correlation.Id is { } correlationId && !request.Headers.Contains(Correlation.HeaderName))
            request.Headers.TryAddWithoutValidation(Correlation.HeaderName, correlationId);

        return base.SendAsync(request, cancellationToken);
    }
}
