using BuildingBlock.Domain.Results;
using LawyerPlatform.Application.Features.LegalAgreementAcceptances;
using LawyerPlatform.Domain.LegalDocuments;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace LawyerPlatform.Application.Behaviors;

public interface IRequiresCurrentLegalAgreementAcceptance
{
    LegalAgreementActorType AgreementActor { get; }
}

public interface IRequiresCurrentClientAgreements : IRequiresCurrentLegalAgreementAcceptance
{
    LegalAgreementActorType IRequiresCurrentLegalAgreementAcceptance.AgreementActor => LegalAgreementActorType.Client;
}

public interface IRequiresCurrentLawyerAgreements : IRequiresCurrentLegalAgreementAcceptance
{
    LegalAgreementActorType IRequiresCurrentLegalAgreementAcceptance.AgreementActor => LegalAgreementActorType.Lawyer;
}

internal sealed class LegalAgreementAcceptanceBehavior<TRequest, TResponse>(
    LegalAgreementAcceptanceService agreements, Func<Error, TResponse> fail) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull, IRequest<TResponse>, IRequiresCurrentLegalAgreementAcceptance
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        var error = await agreements.RequireCurrentAsync(request.AgreementActor, cancellationToken);
        return error is null ? await next(cancellationToken) : fail(error);
    }
}

internal static class LegalAgreementBehaviorRegistration
{
    public static void AddLegalAgreementEnforcement<TRequest, TValue>(this IServiceCollection services)
        where TRequest : notnull, IRequest<Result<TValue>>, IRequiresCurrentLegalAgreementAcceptance =>
        services.AddAgreementBehavior<TRequest, Result<TValue>>(Result<TValue>.Fail);

    public static void AddLegalAgreementEnforcement<TRequest>(this IServiceCollection services)
        where TRequest : notnull, IRequest<Result>, IRequiresCurrentLegalAgreementAcceptance =>
        services.AddAgreementBehavior<TRequest, Result>(Result.Fail);

    private static void AddAgreementBehavior<TRequest, TResponse>(this IServiceCollection services, Func<Error, TResponse> fail)
        where TRequest : notnull, IRequest<TResponse>, IRequiresCurrentLegalAgreementAcceptance =>
        services.AddTransient<IPipelineBehavior<TRequest, TResponse>>(provider =>
            new LegalAgreementAcceptanceBehavior<TRequest, TResponse>(
                provider.GetRequiredService<LegalAgreementAcceptanceService>(), fail));
}
