using BuildingBlock.Domain.Results;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.Administration;
using LawyerPlatform.Infrastructure.Authentication;
using LawyerPlatform.Infrastructure.Persistence;
using MediatR;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LawyerPlatform.Infrastructure.Administration;

// Outside the standard transaction behavior: retry the entire command, never a DELETE in isolation.
internal sealed partial class HardDeleteExecution(LawyerPlatformDbContext db, IUserAuthenticationStateReader authentication,
    IEffectivePermissionReader permissions, ILogger<HardDeleteExecution> logger)
    : IPipelineBehavior<HardDeleteCommand, Result<bool>>
{
    public async Task<Result<bool>> Handle(HardDeleteCommand request, RequestHandlerDelegate<Result<bool>> next,
        CancellationToken cancellationToken)
    {
        var result = await ExecuteAsync(request, next, cancellationToken);
        if (result.IsSuccess)
        {
            // These dictionaries are the only account/role caches and are scoped to this request.
            (authentication as UserAuthenticationStateReader)?.Clear();
            (permissions as EffectivePermissionReader)?.Clear();
        }
        else
        {
            Rejected(logger, request.Target, result.Errors[0].Code);
        }
        return result;
    }

    private async Task<Result<bool>> ExecuteAsync(HardDeleteCommand request, RequestHandlerDelegate<Result<bool>> next,
        CancellationToken ct)
    {
        var strategy = db.Database.IsSqlServer()
            ? new SqlServerRetryingExecutionStrategy(db, 2, TimeSpan.FromSeconds(2), null)
            : db.Database.CreateExecutionStrategy();
        Guid? auditId = null;
        return await strategy.ExecuteAsync(async _ =>
        {
            for (var attempt = 0; ; attempt++)
            {
                if (auditId.HasValue && await db.AdministrativeAuditLogs.AsNoTracking().AnyAsync(a => a.Id == auditId, ct))
                    return Result<bool>.Ok(true);
                Result<bool> result;
                try
                {
                    result = await next(ct);
                }
                catch (SqlException ex) when (ex.Number == 547)
                {
                    return Result<bool>.Fail(HardDeleteErrors.ConcurrencyConflict);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Failed(logger, request.Target, ex.GetType().Name);
                    auditId = StagedAuditId(request.Id);
                    db.ChangeTracker.Clear();
                    if (auditId.HasValue && await db.AdministrativeAuditLogs.AsNoTracking().AnyAsync(a => a.Id == auditId, ct))
                        return Result<bool>.Ok(true);
                    throw;
                }

                // BuildingBlock maps these SQL failures to Results before they reach the execution strategy.
                if (result.IsSuccess || result.Errors[0].Code is not
                    (ErrorCodes.Persistence.Deadlock or ErrorCodes.Persistence.Timeout or ErrorCodes.Persistence.Unavailable))
                    return result;

                auditId = StagedAuditId(request.Id);
                db.ChangeTracker.Clear();
                if (attempt == 2)
                {
                    if (auditId.HasValue && await db.AdministrativeAuditLogs.AsNoTracking().AnyAsync(a => a.Id == auditId, ct))
                        return Result<bool>.Ok(true);
                    return result.Errors[0].Code == ErrorCodes.Persistence.Deadlock
                        ? Result<bool>.Fail(HardDeleteErrors.ConcurrencyConflict) : result;
                }
                await Task.Delay(result.Errors[0].RetryAfter ?? TimeSpan.FromSeconds(1), ct);
            }
        }, ct);
    }

    private Guid? StagedAuditId(Guid id) => db.AdministrativeAuditLogs.Local
        .SingleOrDefault(a => a.EntityId == id.ToString() && a.Action is "Clients.HardDeleted" or
            "Lawyers.HardDeleted" or "Administrators.HardDeleted" or "AdministrativeRoles.HardDeleted")?.Id;

    [LoggerMessage(4350, LogLevel.Warning, "Permanent deletion of {Target} declined with {Code}.")]
    private static partial void Rejected(ILogger logger, HardDeleteTarget target, string code);

    [LoggerMessage(4351, LogLevel.Error, "Permanent deletion of {Target} failed with {ExceptionType}.")]
    private static partial void Failed(ILogger logger, HardDeleteTarget target, string exceptionType);
}
