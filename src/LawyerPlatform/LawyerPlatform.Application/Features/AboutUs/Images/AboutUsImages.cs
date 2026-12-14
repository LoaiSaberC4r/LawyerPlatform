using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Abstraction.Media;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using FluentValidation;
using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.AboutUs;

namespace LawyerPlatform.Application.Features.AboutUs;

public sealed record AboutUsImage(Stream Content, string ContentType);

public interface IAboutUsImages
{
    Task<Result<ValidatedMediaUpload>> ValidateAsync(MediaUpload file, CancellationToken ct);
    Task<Result<string>> SaveAsync(IAboutUsItem owner, ValidatedMediaUpload file, CancellationToken ct);
    Result<AboutUsImage> Open(AboutUsTarget collection, Guid id, string key);
}

public sealed record PreviewAboutUsImageQuery(AboutUsTarget Collection, Guid Id) : IQuery<AboutUsImage>, IPermissionRequest
{
    string IPermissionRequest.RequiredPermission => Permissions.AboutUs.View;
}

public sealed record GetPublicAboutUsImageQuery(AboutUsTarget Collection, Guid Id) : IQuery<AboutUsImage>;

internal sealed class AboutUsImageQueries(IAboutUsReader reader, IAboutUsImages images)
    : IQueryHandler<PreviewAboutUsImageQuery, AboutUsImage>, IQueryHandler<GetPublicAboutUsImageQuery, AboutUsImage>
{
    public Task<Result<AboutUsImage>> Handle(PreviewAboutUsImageQuery request, CancellationToken cancellationToken) =>
        ReadAsync(request.Collection, request.Id, false, cancellationToken);

    public Task<Result<AboutUsImage>> Handle(GetPublicAboutUsImageQuery request, CancellationToken cancellationToken) =>
        ReadAsync(request.Collection, request.Id, true, cancellationToken);

    private async Task<Result<AboutUsImage>> ReadAsync(AboutUsTarget collection, Guid id, bool publicOnly, CancellationToken ct)
    {
        var key = await reader.ImageKeyAsync(collection, id, publicOnly, ct);
        return key is null ? Result<AboutUsImage>.Fail(AboutUsErrors.ImageNotFound) : images.Open(collection, id, key);
    }
}

public sealed record UploadAboutUsImageCommand(AboutUsTarget Collection, Guid Id, string? RowVersion, MediaUpload File)
    : AboutUsWrite<bool>;
public sealed record RemoveAboutUsImageCommand(AboutUsTarget Collection, Guid Id, string? RowVersion)
    : AboutUsWrite<bool>;

internal sealed class UploadAboutUsImageValidator : AbstractValidator<UploadAboutUsImageCommand>
{
    public UploadAboutUsImageValidator()
    {
        RuleFor(x => x.RowVersion).Must(AboutUsValidation.ValidVersion).WithError(() => AboutUsErrors.InvalidRowVersion);
        RuleFor(x => x.File).NotNull().WithError(() => AboutUsErrors.InvalidImage);
    }
}

internal sealed class RemoveAboutUsImageValidator : AbstractValidator<RemoveAboutUsImageCommand>
{
    public RemoveAboutUsImageValidator() =>
        RuleFor(x => x.RowVersion).Must(AboutUsValidation.ValidVersion).WithError(() => AboutUsErrors.InvalidRowVersion);
}

internal sealed class AboutUsImageCommands(AboutUsWrites writes, IAboutUsImages images, IAboutUsWriteStore store,
    AdministrativeAuditWriter audit, IUnitOfWork<LawyerPlatformWritePersistence> unitOfWork)
    : ICommandHandler<UploadAboutUsImageCommand, bool>, ICommandHandler<RemoveAboutUsImageCommand, bool>
{
    public async Task<Result<bool>> Handle(UploadAboutUsImageCommand request, CancellationToken cancellationToken)
    {
        if (await writes.AuthorizeAsync(request, cancellationToken) is { } denied)
            return Result<bool>.Fail(denied);
        var validation = await images.ValidateAsync(request.File, cancellationToken);
        if (validation.IsFailure) return Result<bool>.Fail(validation.Errors);
        await using var file = validation.Value;
        var current = await writes.LoadAsync(request.Collection, request.Id, request.RowVersion, cancellationToken);
        if (current.IsFailure) return Result<bool>.Fail(current.Errors);
        var saved = await images.SaveAsync(current.Value, file, cancellationToken);
        if (saved.IsFailure) return Result<bool>.Fail(saved.Errors);
        return await ChangeAsync(current.Value, saved.Value, cancellationToken);
    }

    public async Task<Result<bool>> Handle(RemoveAboutUsImageCommand request, CancellationToken cancellationToken)
    {
        if (await writes.AuthorizeAsync(request, cancellationToken) is { } denied)
            return Result<bool>.Fail(denied);
        var current = await writes.LoadAsync(request.Collection, request.Id, request.RowVersion, cancellationToken);
        if (current.IsFailure) return Result<bool>.Fail(current.Errors);
        if (current.Value.ImageStorageKey is null) return Result<bool>.Ok(false);
        return await ChangeAsync(current.Value, null, cancellationToken);
    }

    private async Task<Result<bool>> ChangeAsync(IAboutUsItem item, string? key, CancellationToken ct)
    {
        var old = item.ImageStorageKey;
        if (key is null) item.RemoveImage();
        else item.ReplaceImage(key);
        if (old is not null) store.QueueCleanup(item, old);

        var action = (item is AboutUsService, old, key) switch
        {
            (true, _, null) => "AboutUs.ServiceImageRemoved",
            (true, null, _) => "AboutUs.ServiceImageUploaded",
            (true, _, _) => "AboutUs.ServiceImageReplaced",
            (false, _, null) => "AboutUs.SectionImageRemoved",
            (false, null, _) => "AboutUs.SectionImageUploaded",
            _ => "AboutUs.SectionImageReplaced"
        };
        await audit.AddAsync(action, item.GetType().Name, item.Id, ct, new { HasImage = old != null },
            new { HasImage = key != null, ImageChanged = true });
        await unitOfWork.SaveChangesAsync(ct);
        return Result<bool>.Ok(true);
    }
}
