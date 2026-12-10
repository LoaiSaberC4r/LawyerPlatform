using BuildingBlock.Api.ProblemDetails;

namespace LawyerPlatform.Api.Middleware;

[AttributeUsage(AttributeTargets.Method)]
internal sealed class PrivateLawyerDocumentResponseAttribute : Attribute;

internal sealed partial class PrivateLawyerDocumentResponseMiddleware(
    RequestDelegate next,
    ILogger<PrivateLawyerDocumentResponseMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context, IProblemDetailsMapper mapper)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<PrivateLawyerDocumentResponseAttribute>() is null)
        {
            await next(context);
            return;
        }

        context.Response.OnStarting(() =>
        {
            context.Response.Headers.CacheControl = "no-store, private";
            return Task.CompletedTask;
        });

        try
        {
            await next(context);
        }
        catch (Exception exception) when (exception is not OperationCanceledException && !context.Response.HasStarted)
        {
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

    [LoggerMessage(Level = LogLevel.Error, Message = "Private lawyer document request failed ({ExceptionType}). Trace identifier {TraceIdentifier}.")]
    private static partial void RequestFailed(ILogger logger, string exceptionType, string traceIdentifier);
}
