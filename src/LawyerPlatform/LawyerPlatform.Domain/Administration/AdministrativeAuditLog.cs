using BuildingBlock.Domain.EntitiesHelper;
using LawyerPlatform.Domain.Accounts;

namespace LawyerPlatform.Domain.Administration;

public sealed class AdministrativeAuditLog : AggregateRoot<Guid>
{
    private AdministrativeAuditLog()
    {
    }

    public AdministrativeAuditLog(Guid actorUserId, AccountRole actorRole, string action, string entityType,
        string entityId, string? oldValues, string? newValues, string correlationId, DateTime createdOnUtc)
        : base(Guid.NewGuid())
    {
        ActorUserId = actorUserId;
        ActorRole = actorRole;
        Action = action;
        EntityType = entityType;
        EntityId = entityId;
        OldValues = oldValues;
        NewValues = newValues;
        CorrelationId = correlationId;
        CreatedOnUtc = createdOnUtc;
    }

    public Guid ActorUserId { get; private set; }
    public AccountRole ActorRole { get; private set; }
    public string Action { get; private set; } = string.Empty;
    public string EntityType { get; private set; } = string.Empty;
    public string EntityId { get; private set; } = string.Empty;
    public string? OldValues { get; private set; }
    public string? NewValues { get; private set; }
    public string CorrelationId { get; private set; } = string.Empty;
    public DateTime CreatedOnUtc { get; private set; }
}
