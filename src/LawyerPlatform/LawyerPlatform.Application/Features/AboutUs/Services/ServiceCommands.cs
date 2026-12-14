using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Application.Time;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Application.Features.Lawyers.Common;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.AboutUs;

namespace LawyerPlatform.Application.Features.AboutUs;

public sealed record CreateAboutUsServiceCommand(AboutUsInput Input) : AboutUsWrite<AdminAboutUsService>
{
    protected override string Permission => Permissions.AboutUs.CreateService;
}

public sealed record DeleteAboutUsServiceCommand(Guid Id, string? RowVersion, string? Reason, bool ConfirmPermanentDeletion)
    : AboutUsWrite<bool>
{
    protected override string Permission => Permissions.AboutUs.DeleteService;
}

internal sealed class ServiceCommands(AboutUsWrites writes, IAboutUsWriteStore store, AdministrativeAuditWriter audit,
    IUnitOfWork<LawyerPlatformWritePersistence> unitOfWork, IDateTimeProvider clock)
    : ICommandHandler<CreateAboutUsServiceCommand, AdminAboutUsService>, ICommandHandler<DeleteAboutUsServiceCommand, bool>
{
    public async Task<Result<AdminAboutUsService>> Handle(CreateAboutUsServiceCommand request, CancellationToken cancellationToken)
    {
        if (await writes.AuthorizeAsync(request, cancellationToken) is { } denied)
            return Result<AdminAboutUsService>.Fail(denied);
        var content = writes.Sanitize(request.Input, true, cancellationToken);
        if (content.IsFailure) return Result<AdminAboutUsService>.Fail(content.Errors);
        var current = await store.LockAsync(AboutUsTarget.Services, cancellationToken);
        if (current.Count >= AboutUsLimits.MaximumServices)
            return Result<AdminAboutUsService>.Fail(AboutUsErrors.ServiceLimitReached);

        var result = AboutUsService.Create(content.Value, current.Count + 1, clock.UtcNow);
        if (result.IsFailure) return Result<AdminAboutUsService>.Fail(result.Errors);
        var item = result.Value;
        await unitOfWork.WriteRepository<AboutUsService>().AddAsync(item, cancellationToken);
        await audit.AddAsync("AboutUs.ServiceCreated", nameof(AboutUsService), item.Id, cancellationToken,
            newValues: new { item.TitleAr, item.TitleEn, item.IsActive, item.DisplayOrder,
                DescriptionArLength = item.DescriptionAr?.Length, DescriptionEnLength = item.DescriptionEn?.Length });
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result<AdminAboutUsService>.Ok(new(item.Id, item.TitleAr, item.TitleEn, item.DescriptionAr,
            item.DescriptionEn, null, item.IsActive, item.DisplayOrder, RowVersionCodec.Encode(item.RowVersion)));
    }

    public async Task<Result<bool>> Handle(DeleteAboutUsServiceCommand request, CancellationToken cancellationToken)
    {
        if (await writes.AuthorizeAsync(request, cancellationToken) is { } denied)
            return Result<bool>.Fail(denied);
        var current = await store.LockAsync(AboutUsTarget.Services, cancellationToken);
        var repository = unitOfWork.WriteRepository<AboutUsService>();
        var item = await repository.GetByIdAsync(request.Id, cancellationToken);
        if (item is null) return Result<bool>.Fail(AboutUsErrors.ServiceNotFound);
        if (RowVersionCodec.Encode(item.RowVersion) != request.RowVersion)
            return Result<bool>.Fail(AboutUsErrors.ConcurrencyConflict);
        var deletion = item.CanDelete();
        if (deletion.IsFailure) return Result<bool>.Fail(deletion.Errors);

        var after = current.Where(x => x.Id != item.Id).Select(x => x.Id).ToArray();
        repository.Delete(item);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        if (!await store.ApplyOrderAsync(AboutUsTarget.Services, after, cancellationToken))
            return Result<bool>.Fail(AboutUsErrors.ConcurrencyConflict);

        if (item.ImageStorageKey is { } key) store.QueueCleanup(item, key);
        // The position and remaining IDs reconstruct the original order. Keep the escaped reason in its own payload.
        await audit.AddAsync("AboutUs.ServiceHardDeleted", nameof(AboutUsService), item.Id, cancellationToken,
            new { item.Id, item.DisplayOrder, item.TitleAr, item.TitleEn, item.IsActive, HasImage = item.ImageStorageKey != null,
                RemainingOrder = after }, new { Reason = request.Reason!.Trim() });
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result<bool>.Ok(true);
    }
}
