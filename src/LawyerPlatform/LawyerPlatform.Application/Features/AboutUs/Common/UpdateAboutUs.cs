using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Domain.AboutUs;

namespace LawyerPlatform.Application.Features.AboutUs;

public sealed record AboutUsInput(string? TitleAr, string? TitleEn, string? HtmlAr, string? HtmlEn, bool IsActive);

public sealed record UpdateAboutUsCommand(AboutUsTarget Collection, Guid Id, AboutUsInput Input, string? RowVersion)
    : AboutUsWrite<bool>;

internal sealed class UpdateAboutUsHandler(AboutUsWrites writes, AdministrativeAuditWriter audit,
    IUnitOfWork<LawyerPlatformWritePersistence> unitOfWork) : ICommandHandler<UpdateAboutUsCommand, bool>
{
    public async Task<Result<bool>> Handle(UpdateAboutUsCommand request, CancellationToken cancellationToken)
    {
        if (await writes.AuthorizeAsync(request, cancellationToken) is { } denied)
            return Result<bool>.Fail(denied);
        var service = request.Collection == AboutUsTarget.Services;
        var content = writes.Sanitize(request.Input, service, cancellationToken);
        if (content.IsFailure) return Result<bool>.Fail(content.Errors);
        var current = await writes.LoadAsync(request.Collection, request.Id, request.RowVersion, cancellationToken);
        if (current.IsFailure) return Result<bool>.Fail(current.Errors);

        var item = current.Value;
        var old = Snapshot(item);
        var changed = item.UpdateContent(content.Value);
        if (changed.IsFailure) return Result<bool>.Fail(changed.Errors);
        var after = Snapshot(item);
        if (old == after) return Result<bool>.Ok(false);

        var contentChanged = old with { IsActive = item.IsActive } != after;
        var action = (service, contentChanged, item.IsActive) switch
        {
            (true, true, _) => "AboutUs.ServiceUpdated",
            (true, false, true) => "AboutUs.ServiceActivated",
            (true, false, false) => "AboutUs.ServiceDeactivated",
            (false, true, _) => "AboutUs.SectionUpdated",
            (false, false, true) => "AboutUs.SectionActivated",
            _ => "AboutUs.SectionDeactivated"
        };
        var sectionType = (item as AboutUsSection)?.SectionType.ToString();
        // Titles of 200 UTF-16 units each fit even when every code unit requires a JSON escape.
        await audit.AddAsync(action, item.GetType().Name, item.Id, cancellationToken,
            new { sectionType, old.TitleAr, old.TitleEn, old.IsActive, ContentArLength = old.HtmlAr?.Length, ContentEnLength = old.HtmlEn?.Length },
            new
            {
                sectionType, item.TitleAr, item.TitleEn, item.IsActive,
                ContentArChanged = old.HtmlAr != after.HtmlAr, ContentEnChanged = old.HtmlEn != after.HtmlEn,
                ContentArLength = after.HtmlAr?.Length, ContentEnLength = after.HtmlEn?.Length
            });
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result<bool>.Ok(true);
    }

    private static AboutUsInput Snapshot(IAboutUsItem item) => item is AboutUsSection section
        ? new(item.TitleAr, item.TitleEn, section.ContentAr, section.ContentEn, item.IsActive)
        : new(item.TitleAr, item.TitleEn, ((AboutUsService)item).DescriptionAr, ((AboutUsService)item).DescriptionEn, item.IsActive);
}
