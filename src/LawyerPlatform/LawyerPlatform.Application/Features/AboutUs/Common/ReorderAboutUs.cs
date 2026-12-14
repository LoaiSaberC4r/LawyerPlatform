using System.Text.Json.Serialization;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Application.Features.Lawyers.Common;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Domain.AboutUs;

namespace LawyerPlatform.Application.Features.AboutUs;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AboutUsOrderItem(Guid Id, int DisplayOrder, string? RowVersion);

public sealed record ReorderAboutUsCommand(AboutUsTarget Collection, IReadOnlyList<AboutUsOrderItem>? Items)
    : AboutUsWrite<bool>;

internal sealed class ReorderAboutUsHandler(AboutUsWrites writes, IAboutUsWriteStore store, AdministrativeAuditWriter audit,
    IUnitOfWork<LawyerPlatformWritePersistence> unitOfWork) : ICommandHandler<ReorderAboutUsCommand, bool>
{
    private static readonly Guid SectionsGroup = new("23080000-0000-4000-8001-000000000000");
    private static readonly Guid ServicesGroup = new("23080000-0000-4000-8002-000000000000");

    public async Task<Result<bool>> Handle(ReorderAboutUsCommand request, CancellationToken cancellationToken)
    {
        if (await writes.AuthorizeAsync(request, cancellationToken) is { } denied)
            return Result<bool>.Fail(denied);

        var current = await store.LockAsync(request.Collection, cancellationToken);
        var items = request.Items!.ToDictionary(item => item.Id);
        if (current.Count != items.Count || current.Any(x => !items.ContainsKey(x.Id)))
            return Result<bool>.Fail(AboutUsErrors.InvalidReorderItems);
        if (current.Any(x => items[x.Id].RowVersion != RowVersionCodec.Encode(x.RowVersion)))
            return Result<bool>.Fail(AboutUsErrors.ConcurrencyConflict);

        var before = current.Select(x => x.Id).ToArray();
        var after = items.Values.OrderBy(x => x.DisplayOrder).Select(x => x.Id).ToArray();
        if (before.SequenceEqual(after)) return Result<bool>.Ok(false);
        if (!await store.ApplyOrderAsync(request.Collection, after, cancellationToken))
            return Result<bool>.Fail(AboutUsErrors.ConcurrencyConflict);

        var services = request.Collection == AboutUsTarget.Services;
        await audit.AddAsync(services ? "AboutUs.ServicesReordered" : "AboutUs.SectionsReordered",
            services ? "AboutUsServices" : "AboutUsSections", services ? ServicesGroup : SectionsGroup, cancellationToken,
            new { Order = before }, new { Order = after });
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result<bool>.Ok(true);
    }
}
