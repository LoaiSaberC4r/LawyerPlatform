using BuildingBlock.Domain.Results;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Administration;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace LawyerPlatform.Application.Security;

public interface IAdministrativeRequest;

public interface ISuperAdminRequest : IAdministrativeRequest;

public interface IPermissionRequest : IAdministrativeRequest
{
    string RequiredPermission { get; }
}

public interface IMultiplePermissionRequest : IAdministrativeRequest
{
    IReadOnlyList<string> RequiredPermissions { get; }
}

public interface IAdministrativeAccessRequest : IAdministrativeRequest;

internal sealed class AdministrativeAuthorizationBehavior<TRequest, TValue>(
    AdministrativeAuthorization authorization) : IPipelineBehavior<TRequest, Result<TValue>>
    where TRequest : notnull, IRequest<Result<TValue>>, IAdministrativeRequest
{
    public async Task<Result<TValue>> Handle(
        TRequest request, RequestHandlerDelegate<Result<TValue>> next, CancellationToken cancellationToken)
    {
        Error? error;
        if (request is IMultiplePermissionRequest multiplePermissionRequest)
        {
            error = await authorization.CheckAllAsync(multiplePermissionRequest.RequiredPermissions, cancellationToken);
        }
        else if (request is IPermissionRequest permissionRequest)
        {
            error = await authorization.CheckAsync(permissionRequest.RequiredPermission, cancellationToken);
        }
        else
        {
            var (state, actorError) = await authorization.GetActorAsync(false, cancellationToken);
            error = actorError;
            if (error is null && request is not IAdministrativeAccessRequest &&
                (request is not ISuperAdminRequest || state!.Role != AccountRole.SuperAdmin))
            {
                error = AdministrationErrors.AccessDenied;
            }
        }

        return error is null ? await next(cancellationToken) : Result<TValue>.Fail(error);
    }
}

internal static class AdministrativeAuthorizationRegistration
{
    public static void AddAdministrativeAuthorization(this IServiceCollection services)
    {
        services.AddScoped<AdministrativeAuthorization>();
        services.AddScoped<IPermissionChecker>(provider => provider.GetRequiredService<AdministrativeAuthorization>());

        foreach (var request in typeof(IAdministrativeRequest).Assembly.DefinedTypes
            .Where(type => !type.IsAbstract && typeof(IAdministrativeRequest).IsAssignableFrom(type)))
        {
            var response = request.ImplementedInterfaces
                .Single(type => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IRequest<>))
                .GetGenericArguments()[0];
            var behavior = typeof(AdministrativeAuthorizationBehavior<,>)
                .MakeGenericType(request, response.GetGenericArguments()[0]);
            services.AddTransient(typeof(IPipelineBehavior<,>).MakeGenericType(request, response), behavior);
        }
    }
}
