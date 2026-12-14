using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using BuildingBlock.Application.Abstraction.Security;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Application.Time;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Administration;

namespace LawyerPlatform.Application.Features.Administration;

internal sealed class AdministrativeAuditWriter(
    ICurrentUser currentUser, IUnitOfWork<LawyerPlatformWritePersistence> unitOfWork, IDateTimeProvider clock)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Task AddAsync(string action, string entityType, IFormattable entityId, CancellationToken cancellationToken,
        object? oldValues = null, object? newValues = null, string? correlationId = null)
    {
        if (currentUser.UserId is not { } actorId ||
            !Enum.TryParse<AccountRole>(currentUser.GetClaimValue(LawyerPlatformClaimTypes.Role), out var actorRole) ||
            actorRole is not (AccountRole.SuperAdmin or AccountRole.Admin))
        {
            throw new InvalidOperationException("Administrative audit requires an authenticated administrative actor.");
        }

        return AddAsync(actorId, actorRole, action, entityType, entityId, cancellationToken, oldValues, newValues, correlationId);
    }

    public Task AddAsync(Guid actorId, AccountRole actorRole, string action, string entityType, IFormattable entityId,
        CancellationToken cancellationToken, object? oldValues = null, object? newValues = null, string? correlationId = null)
    {
        correlationId ??= Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
        var log = new AdministrativeAuditLog(actorId, actorRole, action, entityType,
            entityId.ToString(null, CultureInfo.InvariantCulture), ToJson(oldValues), ToJson(newValues), correlationId, clock.UtcNow);
        return unitOfWork.WriteRepository<AdministrativeAuditLog>().AddAsync(log, cancellationToken);
    }

    private static string? ToJson(object? value)
    {
        if (value is null)
        {
            return null;
        }

        var json = JsonSerializer.Serialize(value, JsonOptions);
        return json.Length <= 4000 ? json : throw new InvalidOperationException("Administrative audit payload exceeds its limit.");
    }
}
