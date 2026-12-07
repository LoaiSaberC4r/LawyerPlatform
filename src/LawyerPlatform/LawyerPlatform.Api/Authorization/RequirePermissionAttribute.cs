using LawyerPlatform.Application.Security;
using Microsoft.AspNetCore.Authorization;

namespace LawyerPlatform.Api.Authorization;

[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class RequirePermissionAttribute(string permission) : AuthorizeAttribute, IAuthorizationRequirementData
{
    public string Permission { get; } = permission;

    public IEnumerable<IAuthorizationRequirement> GetRequirements()
    {
        yield return new PermissionRequirement(Permission);
    }
}

internal sealed record PermissionRequirement(string Code) : IAuthorizationRequirement;

internal sealed class PermissionAuthorizationHandler(
    IPermissionChecker checker) : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        var cancellationToken = (context.Resource as HttpContext)?.RequestAborted ?? CancellationToken.None;
        if (await checker.CheckAsync(requirement.Code, cancellationToken) is null)
        {
            context.Succeed(requirement);
        }
    }
}
