using System.Data.Common;
using BuildingBlock.Api.ProblemDetails;
using LawyerPlatform.Domain.LegalDocuments;
using LawyerPlatform.Api.OpenApi;

namespace LawyerPlatform.Api.Middleware;

internal sealed partial class LegalDocumentsResponseMiddleware(RequestDelegate next,
    ILogger<LegalDocumentsResponseMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context, IProblemDetailsMapper mapper)
    {
        var endpoint = context.GetEndpoint()?.Metadata.GetMetadata<LegalDocumentsEndpointAttribute>();
        var agreement = context.GetEndpoint()?.Metadata.GetMetadata<LegalAgreementEndpointAttribute>();
        var socialMedia = context.GetEndpoint()?.Metadata.GetMetadata<SocialMediaEndpointAttribute>() is not null;
        var aboutUs = context.GetEndpoint()?.Metadata.GetMetadata<AboutUsEndpointAttribute>() is not null;
        if (endpoint is null && agreement is null && !socialMedia && !aboutUs)
        {
            await next(context);
            return;
        }

        context.Response.OnStarting(() =>
        {
            if (agreement?.PrivateResponse == true)
            {
                context.Response.Headers.CacheControl = "no-store, private";
            }
            else if (endpoint is not null || socialMedia || aboutUs)
            {
                context.Response.Headers.CacheControl = "no-store";
            }
            if (aboutUs) context.Response.Headers.XContentTypeOptions = "nosniff";
            if (endpoint?.IsPublic == true || agreement?.PrivateResponse == true || aboutUs)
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
            var unavailable = agreement is not null && exception.GetBaseException() is DbException database &&
                (database.IsTransient || agreement.Operation == LegalAgreementOperation.Read);
            var problem = unavailable
                ? mapper.Map(context, [LegalAgreementAcceptanceErrors.TemporarilyUnavailable])
                : mapper.MapException(context, exception);
            context.Response.Clear();
            if (exception is BadHttpRequestException badRequest)
            {
                problem.Status = badRequest.StatusCode;
            }
            await Results.Problem(problem).ExecuteAsync(context);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Content request failed ({ExceptionType}). Trace identifier {TraceIdentifier}.")]
    private static partial void RequestFailed(ILogger logger, string exceptionType, string traceIdentifier);
}
