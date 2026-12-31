# AVK-P2 account lifecycle and permanent deletion

Branch `feature/account-lifecycle-deletion-refactoring` targets `master` at `6aa2c6e`. The changes cover the .NET backend, tests and documentation. This report records the lifecycle commit `7752e33`. The [review module report](AVK_LAWYER_REVIEWS_RATINGS_STATISTICS_IMPLEMENTATION_REPORT.md) covers the subsequent commit on the same pull request. BuildingBlock and the frontend are unchanged.

## Business rules

| Action | Required state and authority |
|---|---|
| Deactivate | Active Lawyer or Client acting for themselves, or SuperAdmin. New, UnderReview and Approved consultations block both paths. Rejected and Completed permit deactivation. |
| Self-reactivate | Inactive owner with Self origin and no administrative restriction. The owner signs in again after the change. Existing approval and public visibility checks still apply. |
| Suspend | Authorized administrators can suspend with open consultations. A professional suspension revokes Lawyer access, including older profile-only suspensions. Lifting it preserves an inactive account. |
| Permanently delete | Inactive owner with zero consultations of any status. The owner must supply a management session and email OTP. SuperAdmin must supply both versions, explicit confirmation and a safe reason. Neither can bypass eligibility. |

Approval, rejection, document review and administrative history no longer block Lawyer or Client deletion. Standalone document, administrator and role deletion retain their own rules. No deactivation or deletion alters consultation history. Lawyer ownership includes guest requests. Client ownership uses only the registered profile ID. Account deletion releases the applicable username, email, phone and professional registration number immediately. The model has no separate national ID or bar number. New registrations receive fresh IDs and agreements. Lawyers start in Draft.

## API changes

All paths use `/api/v1`. See [the integration guide](AVK_P2_ACCOUNT_LIFECYCLE_API_GUIDE.md) for JSON examples, error codes, recovery, timeouts and client behavior. No routes were removed.

- `POST /auth/login` preserves active login. Verified inactive owners get `sessionType=AccountManagement`, `accountStatus=Inactive`, `managementToken` and `expiresOnUtc`. Mandatory password changes require recovery first. No normal access token is issued to inactive owners.
- New `GET /account/lifecycle` accepts either owner session and returns status, origin, actions, history flags and deletion blockers. New `POST /account/deactivate` requires active access. New `POST /account/reactivate` requires management access. Both return 204.
- New management-only `POST /account/hard-delete/request-otp` returns `challengeId`, `expiresInSeconds` and `resendAfterSeconds`. Only `POST /account/hard-delete/confirm` takes an owner request body with `challengeId` and string `otp`. Success returns 204 after commit. All target IDs and the recipient come from the authenticated account.
- New SuperAdmin-only `POST /admin/clients/{clientId}/deactivate` and `POST /admin/lawyers/{lawyerId}/deactivate` use the account row version. The permission catalog has no delegated deactivation grant. No permissions were added.
- New `POST /admin/lawyers/{lawyerId}/reactivate-account` and extended `POST /admin/clients/{clientId}/reactivate` use the respective Reactivate grant or SuperAdmin. Send `rowVersion` from `account.rowVersion` in administrative details, newly exposed for Lawyers. Professional Lawyer suspension and reactivation still use the profile version and existing workflow.
- Existing [SuperAdmin previews and permanent deletes](AVK_P2_3_HARD_DELETE_API_GUIDE.md) for both account types share the revised policy. OpenAPI describes the session types, requests and outcomes.

## Storage, security and concurrency

- Apply migration `20261231114203_AccountLifecycle` with old writers drained. It only adds nullable `DeactivationSource` (int, 1 Self, 2 Administration) and `DeactivatedOnUtc` (datetime2) to `UserAccounts`. No new tables, indexes, foreign keys or backfill. Earlier unknown origins require administrator reactivation. Rolling back drops the origin and timestamp. Migration verification used disposable SQL Server databases only.
- A dedicated JWT audience, bearer scheme, purpose and absence of application roles isolate the management session. Expiry defaults to 15 minutes, bounded by password expiry. The API checks live status, role and credential version. Transitions advance the version. Deleted subjects fail validation. The existing platform has no refresh-token store or grant.
- Deletion reuses `PasswordResetChallenges` with purpose 3. HMAC binds the code to account, challenge, purpose and credential version. The six-digit code expires after five minutes with a five-attempt limit. Resending replaces the challenge after a 60-second cooldown. Wrong attempts commit even when verification returns an error. Per-IP request and confirmation limits are five and 30 per 15 minutes. The existing process-local limiter applies per API instance. Account cooldown and attempts live in SQL Server.
- Email goes directly to the registered address after persistence. No raw OTP enters the outbox. A successful challenge response cannot guarantee delivery. SMTP failure requires a resend after cooldown. Tests used the test email sender.
- Consultation creation holds shared SQL Server locks on the Lawyer and then the optional registered Client through commit. Lifecycle writers take exclusive profile and account locks before checking history. History queries bypass filters. Permanent deletion checks eligibility again inside the transaction, rejects inconsistent ownership and relies on foreign keys as the last integrity check.
- Owned verification and approval details, documents including soft-deleted ones, offices, assignments, availability, settings, profile, challenges and credentials are removed atomically. Pending notifications are cancelled. Existing audit events, the deletion event with safe IDs and counts, legal acceptance evidence and shared reference data survive. Durable file jobs commit in the same transaction. The worker verifies storage ownership and remaining references before removal and retries failures. Monitor the cleanup queue after rollout.
- Deployment must provide signing, HMAC, mail and database credentials through protected configuration. Existing checked-in settings contain credential values. Review and rotate any live values before deployment. No secrets were added or copied into this report.

## Verification

Release build succeeded with zero warnings and errors. EF reported no pending model changes. Integration tests used local SQL Server Express with the existing fixture and `LAWYERPLATFORM_SQLSERVER_TEST_CONNECTION_STRING`. Focused runs are subsets of the full suites.

| Final Release runs | Passed | Failed | Skipped |
|---|---:|---:|---:|
| Integration project | 203 | 0 | 0 |
| Account and related integration subset | 33 | 0 | 0 |
| Unit project | 453 | 1 | 0 |
| Account and authentication unit subset | 30 | 0 | 0 |

The sole unit failure, `LawyerProfileLifecycleTests.ApprovedProfile_AllowsPublicEditsButProtectsIdentityFields` at line 113, also failed in a clean worktree on `6aa2c6e` (0 passed, 1 failed, 0 skipped). The test expects a name change to fail for an approved Lawyer. The existing implementation permits it. That rule and test are outside this task.

An earlier Debug run had 453 unit passes and the same failure. Integration had 200 passes and three failures, with zero skips in both projects. Two expectations were updated for the new route authorization and Client reactivation. The Egypt seed count expected 27 and saw 29 in a shared fixture where the reference concurrency test adds two governorates. The seed test passed separately and in the complete Release run. The shared fixture remains order-sensitive. No unrelated test was edited. The Release run also produced non-fatal log rotation warnings from concurrent test hosts.

### Commands

```powershell
dotnet build LawyerPlatform.sln --no-restore -v:q
dotnet build LawyerPlatform.sln -c Release --no-restore -v:q
dotnet ef migrations has-pending-model-changes --project src/LawyerPlatform/LawyerPlatform.Infrastructure --startup-project src/LawyerPlatform/LawyerPlatform.Api --context LawyerPlatformDbContext --no-build
dotnet test tests/LawyerPlatform.UnitTests --no-build
dotnet test tests/LawyerPlatform.IntegrationTests --no-build
dotnet test tests/LawyerPlatform.UnitTests -c Release --no-build
dotnet test tests/LawyerPlatform.IntegrationTests -c Release --no-build --logger "console;verbosity=normal"
dotnet test tests/LawyerPlatform.UnitTests -c Release --no-build --filter "FullyQualifiedName~UserAccountTests|FullyQualifiedName~PasswordResetChallengeTests|FullyQualifiedName~PasswordResetSecurityTests|FullyQualifiedName~AdministrativeDomainTests"
dotnet test tests/LawyerPlatform.IntegrationTests -c Release --no-build --filter "FullyQualifiedName~AccountLifecycleSqlServerTests|FullyQualifiedName~LifecycleConcurrencySqlServerTests|FullyQualifiedName~HardDeleteSqlServerTests|FullyQualifiedName~ClientProfileAndAdminClientManagementEndpointsTests|FullyQualifiedName~AdministrativeArchitectureTests|FullyQualifiedName~AuthenticationEndpointsTests|FullyQualifiedName~PasswordResetEndpointsTests|FullyQualifiedName~ConsultationRequestCreationEndpointsTests|FullyQualifiedName~LawyerOnboardingLifecycleTests"
# Baseline only, in the detached worktree at 6aa2c6e
dotnet test tests/LawyerPlatform.UnitTests --filter "FullyQualifiedName~ApprovedProfile_AllowsPublicEditsButProtectsIdentityFields" -p:NuGetAudit=false
```

## Created and modified files

Paths are relative to the repository root. SQL Server EF Core code lives in the Infrastructure project.

### Domain

- `src/LawyerPlatform/LawyerPlatform.Domain/Accounts/AccountErrors.cs`
- `src/LawyerPlatform/LawyerPlatform.Domain/Accounts/AccountLifecycle.cs`
- `src/LawyerPlatform/LawyerPlatform.Domain/Accounts/PasswordChallengePurpose.cs`
- `src/LawyerPlatform/LawyerPlatform.Domain/Accounts/PasswordResetChallenge.cs`
- `src/LawyerPlatform/LawyerPlatform.Domain/Accounts/UserAccount.cs`
- `src/LawyerPlatform/LawyerPlatform.Domain/Administration/HardDeleteErrors.cs`
- `src/LawyerPlatform/LawyerPlatform.Domain/Resources/ErrorMessage.ar.resx`
- `src/LawyerPlatform/LawyerPlatform.Domain/Resources/ErrorMessage.cs`
- `src/LawyerPlatform/LawyerPlatform.Domain/Resources/ErrorMessage.resx`

### Application

- `src/LawyerPlatform/LawyerPlatform.Application/Abstractions/Authentication/IJwtProvider.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Abstractions/Authentication/LawyerPlatformClaimTypes.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/DependencyInjection.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AccountLifecycle/AccountDeletionHandlers.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AccountLifecycle/AccountLifecycleHandlers.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AccountLifecycle/AccountLifecycleStore.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminClients/Common/AdminClientLifecycleService.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLawyers/Common/AdminLawyerDecisionService.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLawyers/GetLawyerDetails/GetLawyerDetailsQuery.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Administration/HardDelete.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Auth/Login/LoginCommandHandler.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Auth/PasswordChallenges/PasswordChallengeService.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Auth/Shared/AuthTokenResponse.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/ConsultationRequests/Create/ConsultationRequestCreationService.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Notifications/Email/PasswordResetOtpEmailFactory.cs`

### Infrastructure

- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Administration/AccountLifecycleStore.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Administration/HardDeleteExecution.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Administration/HardDeleteStore.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Authentication/JwtProvider.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Authentication/UserAuthenticationStateReader.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/DependencyInjection.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Media/ProfileImageStaticPathPolicy.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Options/JwtOptions.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Options/PasswordResetOptions.cs`

### Infrastructure.EntityFrameworkCore.SqlServer

- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/Configurations/UserAccountConfiguration.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/Migrations/20261231114203_AccountLifecycle.Designer.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/Migrations/20261231114203_AccountLifecycle.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/Migrations/LawyerPlatformDbContextModelSnapshot.cs`

### API

- `src/LawyerPlatform/LawyerPlatform.Api/Controllers/AccountController.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/Controllers/AdminClientsController.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/Controllers/AdminLawyersController.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/Controllers/AuthController.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/OpenApi/AdministrationOperationFilter.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/Program.cs`

### Tests

- `tests/LawyerPlatform.IntegrationTests/AccountLifecycleSqlServerTests.cs`
- `tests/LawyerPlatform.IntegrationTests/AdministrativeArchitectureTests.cs`
- `tests/LawyerPlatform.IntegrationTests/AuthenticationEndpointsTests.cs`
- `tests/LawyerPlatform.IntegrationTests/HardDeleteSqlServerTests.cs`
- `tests/LawyerPlatform.IntegrationTests/LifecycleConcurrencySqlServerTests.cs`
- `tests/LawyerPlatform.IntegrationTests/PasswordResetEndpointsTests.cs`
- `tests/LawyerPlatform.IntegrationTests/PhaseOneRemainingEndpointsTests.cs`
- `tests/LawyerPlatform.UnitTests/Accounts/UserAccountTests.cs`

### Documentation

- `AVK_P2_3_HARD_DELETE_API_GUIDE.md`
- `AVK_P2_ACCOUNT_LIFECYCLE_API_GUIDE.md`
- `AVK_P2_ACCOUNT_LIFECYCLE_IMPLEMENTATION_REPORT.md`
- `LAWYER_PLATFORM_SOURCE_OF_TRUTH.md`
