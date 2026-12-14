using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Abstraction.Persistence;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Application.Features.Lawyers.Common;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.Administration;
using LawyerPlatform.Domain.SocialMedia;

namespace LawyerPlatform.Application.Features.SocialMedia;

public abstract record SocialMediaWriteCommand
    : ICommand<bool>, ITransactionalCommand<LawyerPlatformWritePersistence>, IMultiplePermissionRequest
{
    IReadOnlyList<string> IMultiplePermissionRequest.RequiredPermissions =>
        [Permissions.SocialMedia.View, Permissions.SocialMedia.Update];
}

public sealed record UpdateSocialMediaLinkCommand(Guid Id, string? Url, bool IsActive, string? RowVersion)
    : SocialMediaWriteCommand;

public sealed record ReorderSocialMediaLinkItem(Guid Id, int DisplayOrder, string? RowVersion);

public sealed record ReorderSocialMediaLinksCommand(IReadOnlyList<ReorderSocialMediaLinkItem>? Items)
    : SocialMediaWriteCommand;

public interface ISocialMediaWriteStore
{
    Task<bool> AuthorizeForUpdateAsync(UserAuthenticationState actor, IReadOnlyList<string> permissions, CancellationToken ct);
    Task<IReadOnlyList<SocialMediaLink>> LockAllAsync(CancellationToken ct);
    Task<bool> ApplyOrderAsync(IReadOnlyList<SocialMediaLink> links, CancellationToken ct);
}

internal sealed class SocialMediaCommands(AdministrativeAuthorization authorization, ISocialMediaWriteStore store,
    IUnitOfWork<LawyerPlatformWritePersistence> unitOfWork, AdministrativeAuditWriter audit)
    : ICommandHandler<UpdateSocialMediaLinkCommand, bool>, ICommandHandler<ReorderSocialMediaLinksCommand, bool>
{
    private static readonly Guid GroupId = new("23070000-0000-4000-8000-000000000000");

    public async Task<Result<bool>> Handle(UpdateSocialMediaLinkCommand request, CancellationToken cancellationToken)
    {
        if (await AuthorizeAsync(request, cancellationToken) is { } denied)
            return Result<bool>.Fail(denied);

        var link = await unitOfWork.WriteRepository<SocialMediaLink>().GetByIdAsync(request.Id, cancellationToken);
        if (link is null)
            return Result<bool>.Fail(SocialMediaErrors.NotFound);
        if (request.RowVersion != RowVersionCodec.Encode(link.RowVersion))
            return Result<bool>.Fail(SocialMediaErrors.ConcurrencyConflict);

        // EF retains the loaded token as the original concurrency value until SaveChanges.
        var oldUrl = link.Url;
        var before = new { Platform = link.Platform.ToString(), UrlConfigured = oldUrl is not null, link.IsActive };
        var update = link.Update(request.Url, request.IsActive);
        if (update.IsFailure)
            return Result<bool>.Fail(update.Errors);

        var urlChanged = oldUrl != link.Url;
        if (!urlChanged && before.IsActive == link.IsActive)
            return Result<bool>.Ok(false);

        var action = urlChanged ? "SocialMedia.Updated" : link.IsActive ? "SocialMedia.Activated" : "SocialMedia.Deactivated";
        await audit.AddAsync(action, nameof(SocialMediaLink), link.Id, cancellationToken, before,
            new { before.Platform, UrlConfigured = link.Url is not null, UrlChanged = urlChanged, link.IsActive });
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result<bool>.Ok(true);
    }

    public async Task<Result<bool>> Handle(ReorderSocialMediaLinksCommand request, CancellationToken cancellationToken)
    {
        if (await AuthorizeAsync(request, cancellationToken) is { } denied)
            return Result<bool>.Fail(denied);

        var links = await store.LockAllAsync(cancellationToken);
        var items = request.Items!.ToDictionary(item => item.Id);
        if (links.Count != SocialMediaLink.PlatformCount || links.Any(link => !items.ContainsKey(link.Id)))
            return Result<bool>.Fail(SocialMediaErrors.InvalidPlatformSelection);
        if (links.Any(link => items[link.Id].RowVersion != RowVersionCodec.Encode(link.RowVersion)))
            return Result<bool>.Fail(SocialMediaErrors.ConcurrencyConflict);
        if (links.All(link => items[link.Id].DisplayOrder == link.DisplayOrder))
            return Result<bool>.Ok(false);

        var before = OrderSnapshot(links);
        foreach (var link in links)
        {
            var result = link.ChangeDisplayOrder(items[link.Id].DisplayOrder);
            if (result.IsFailure)
                return Result<bool>.Fail(result.Errors);
        }

        if (!await store.ApplyOrderAsync(links, cancellationToken))
            return Result<bool>.Fail(SocialMediaErrors.ConcurrencyConflict);

        await audit.AddAsync("SocialMedia.Reordered", "SocialMediaLinks", GroupId, cancellationToken,
            before, OrderSnapshot(links));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result<bool>.Ok(true);
    }

    private async Task<Error?> AuthorizeAsync(IMultiplePermissionRequest request, CancellationToken ct)
    {
        var (actor, error) = await authorization.GetActorAsync(false, ct);
        return actor is not null && await store.AuthorizeForUpdateAsync(actor, request.RequiredPermissions, ct)
            ? null : error ?? AdministrationErrors.AccessDenied;
    }

    private static object OrderSnapshot(IEnumerable<SocialMediaLink> links) => new
    {
        Items = links.OrderBy(link => link.DisplayOrder)
            .Select(link => new { Platform = link.Platform.ToString(), link.DisplayOrder }).ToArray()
    };
}
