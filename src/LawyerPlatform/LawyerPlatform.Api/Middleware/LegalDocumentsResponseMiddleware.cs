using BuildingBlock.Api.ProblemDetails;
using LawyerPlatform.Api.OpenApi;

namespace LawyerPlatform.Api.Middleware;

internal sealed partial class LegalDocumentsResponseMiddleware(RequestDelegate next,
    ILogger<LegalDocumentsResponseMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context, IProblemDetailsMapper mapper)
    {
        var endpoint = context.GetEndpoint()?.Metadata.GetMetadata<LegalDocumentsEndpointAttribute>();
        if (endpoint is null)
        {
            await next(context);
            return;
        }

        context.Response.OnStarting(() =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (endpoint.IsPublic)
            {
                context.Response.Headers.AppendCommaSeparatedValues("Vary", "Accept-Language");
            }
            return Task.CompletedTask;
        });

        try
        {
            await next(context);
        }
        catch (Exception exception) when (exception is not OperationCanceledException && !context.Response.HasStarted)
        {
            // Parser, provider and serialization exceptions can contain submitted or stored text.
            RequestFailed(logger, exception.GetType().Name, context.TraceIdentifier);
            var problem = mapper.MapException(context, exception);
            context.Response.Clear();
            if (exception is BadHttpRequestException badRequest)
            {
                problem.Status = badRequest.StatusCode;
            }
            await Results.Problem(problem).ExecuteAsync(context);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Legal document request failed ({ExceptionType}). Trace identifier {TraceIdentifier}.")]
    private static partial void RequestFailed(ILogger logger, string exceptionType, string traceIdentifier);
}
