using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Abstraction.Persistence;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Features.Lawyers.Common;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.AboutUs;
using LawyerPlatform.Domain.Administration;

namespace LawyerPlatform.Application.Features.AboutUs;

public enum AboutUsTarget { Sections, Services }

public abstract record AboutUsWrite<T> : ICommand<T>, ITransactionalCommand<LawyerPlatformWritePersistence>, IMultiplePermissionRequest
{
    protected virtual string Permission => Permissions.AboutUs.Update;
    IReadOnlyList<string> IMultiplePermissionRequest.RequiredPermissions => [Permissions.AboutUs.View, Permission];
}

public sealed record AboutUsPosition(Guid Id, int DisplayOrder, byte[] RowVersion);

public interface IAboutUsWriteStore
{
    Task<bool> AuthorizeAsync(UserAuthenticationState actor, IReadOnlyList<string> permissions, CancellationToken ct);
    Task<IReadOnlyList<AboutUsPosition>> LockAsync(AboutUsTarget collection, CancellationToken ct);
    Task<bool> ApplyOrderAsync(AboutUsTarget collection, Guid[] orderedIds, CancellationToken ct);
    void QueueCleanup(IAboutUsItem owner, string storageKey);
}

internal sealed class AboutUsWrites(AdministrativeAuthorization authorization, IAboutUsWriteStore store,
    IUnitOfWork<LawyerPlatformWritePersistence> unitOfWork, AboutUsHtml.Sanitizer sanitizer)
{
    internal async Task<Error?> AuthorizeAsync(IMultiplePermissionRequest request, CancellationToken ct)
    {
        var (actor, error) = await authorization.GetActorAsync(false, ct);
        return actor is not null && await store.AuthorizeAsync(actor, request.RequiredPermissions, ct)
            ? null : error ?? AdministrationErrors.AccessDenied;
    }

    internal async Task<Result<IAboutUsItem>> LoadAsync(AboutUsTarget collection, Guid id, string? version, CancellationToken ct)
    {
        await store.LockAsync(collection, ct);
        IAboutUsItem? item = collection == AboutUsTarget.Services
            ? await unitOfWork.WriteRepository<AboutUsService>().GetByIdAsync(id, ct)
            : await unitOfWork.WriteRepository<AboutUsSection>().GetByIdAsync(id, ct);
        if (item is null)
            return Result<IAboutUsItem>.Fail(collection == AboutUsTarget.Services
                ? AboutUsErrors.ServiceNotFound : AboutUsErrors.SectionNotFound);
        return RowVersionCodec.Encode(item.RowVersion) == version
            ? Result<IAboutUsItem>.Ok(item) : Result<IAboutUsItem>.Fail(AboutUsErrors.ConcurrencyConflict);
    }

    internal Result<AboutUsContent> Sanitize(AboutUsInput input, bool service, CancellationToken ct)
    {
        var ar = sanitizer.Sanitize(input.HtmlAr, service, ct);
        if (ar.IsFailure) return Result<AboutUsContent>.Fail(ar.Errors);
        var en = sanitizer.Sanitize(input.HtmlEn, service, ct);
        if (en.IsFailure) return Result<AboutUsContent>.Fail(en.Errors);
        return Result<AboutUsContent>.Ok(new(input.TitleAr, input.TitleEn, ar.Value, en.Value, input.IsActive));
    }
}
