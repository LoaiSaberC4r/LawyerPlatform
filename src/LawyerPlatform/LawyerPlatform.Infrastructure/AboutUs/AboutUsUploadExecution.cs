using System.Diagnostics;
using BuildingBlock.Application.Time;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Application.Features.AboutUs;
using LawyerPlatform.Infrastructure.Media;
using LawyerPlatform.Infrastructure.Persistence;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LawyerPlatform.Infrastructure.AboutUs;

// Registered outside the command transaction. A successful SaveChanges alone does not establish commit.
internal sealed partial class AboutUsUploadExecution(AboutUsImages images, IServiceScopeFactory scopes,
    IDateTimeProvider clock, ILogger<AboutUsUploadExecution> logger) : IPipelineBehavior<UploadAboutUsImageCommand, Result<bool>>
{
    public async Task<Result<bool>> Handle(UploadAboutUsImageCommand request, RequestHandlerDelegate<Result<bool>> next,
        CancellationToken cancellationToken)
    {
        var committed = false;
        try
        {
            var result = await next(cancellationToken);
            committed = result.IsSuccess;
            return result;
        }
        finally
        {
            // Replayed attempts use fresh names. Check earlier attempts even if the final attempt succeeded.
            var pending = images.Saved.ToArray();
            images.Saved.Clear();
            if (!committed || pending.Length > 1)
                foreach (var file in pending)
                    await CompensateAsync(file.Key, file.Entity, file.Id);
        }
    }

    private async Task CompensateAsync(string key, string entity, Guid id)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var ct = timeout.Token;
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LawyerPlatformDbContext>();
            // Verify on a fresh connection after commit/rollback and again in the worker before deletion.
            if (await AboutUsImages.ReferencedAsync(db, key, ct) ||
                await db.FileCleanupJobs.AnyAsync(j => j.EntityId == id && j.StorageKey == key, ct)) return;
            db.FileCleanupJobs.Add(new FileCleanupJob(key, entity, id,
                Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N"), clock.UtcNow));
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            CompensationFailed(logger, id, ex.GetType().Name);
        }
    }

    [LoggerMessage(4363, LogLevel.Error, "Unable to register image cleanup for About Us record {RecordId} ({ExceptionType}).")]
    private static partial void CompensationFailed(ILogger logger, Guid recordId, string exceptionType);
}
