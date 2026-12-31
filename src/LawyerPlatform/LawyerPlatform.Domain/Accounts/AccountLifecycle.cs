using BuildingBlock.Domain.Results;
using LawyerPlatform.Domain.Administration;
using LawyerPlatform.Domain.Resources;

namespace LawyerPlatform.Domain.Accounts;

public enum DeactivationSource { Self = 1, Administration = 2 }

public static class AccountLifecyclePolicy
{
    public static bool IsOwnerRole(AccountRole role) => role is AccountRole.Lawyer or AccountRole.Client;

    public static Error? DeactivationBlocker(AccountStatus status, bool openConsultations) =>
        status != AccountStatus.Active ? AccountErrors.InvalidStatusTransition :
        openConsultations ? Error.Conflict("AccountLifecycle.OpenConsultationsExist", ErrorMessage.OpenConsultationsExist) : null;

    public static bool CanSelfReactivate(AccountStatus status, DeactivationSource? source) =>
        status == AccountStatus.Inactive && source == DeactivationSource.Self;

    public static IEnumerable<Error> DeletionBlockers(AccountRole role, AccountStatus status, bool consultationHistory)
    {
        if (!IsOwnerRole(role))
        {
            yield return AdministrationErrors.AccessDenied;
            yield break;
        }

        if (status != AccountStatus.Inactive)
            yield return role == AccountRole.Client ? HardDeleteErrors.ClientHardDeleteRequiresInactiveAccount
                : HardDeleteErrors.LawyerHardDeleteRequiresInactiveAccount;
        if (consultationHistory)
            yield return role == AccountRole.Client ? HardDeleteErrors.ClientHasConsultationRequests
                : HardDeleteErrors.LawyerHasConsultationRequests;
    }
}
