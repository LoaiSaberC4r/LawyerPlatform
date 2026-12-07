# AVK-P2.1-001 implementation report

Branch `codex/avk-p2.1-001-admin-rbac` starts from reviewed and remote `master` commit `118cf514861bd30365c11a7cec1e4bd9985fc27a`. The work is in the local checkout. This inventory excludes the pre-existing local edit to `src/LawyerPlatform/LawyerPlatform.Api/appsettings.json`.

## Implementation summary

- Added SuperAdmin management for administrators, account lifecycle, credentials, session revocation, administrative roles, fixed catalog reads, and filtered audit reads.
- Added 34 source-defined, bilingual permission codes with idempotent synchronization and a request-scoped SQL-backed permission check. All 43 existing administrative operations use operation-specific authorization in both API and Application.
- Added Admin login tracking, a restricted first-login JWT, nullable password expiration, email OTP for first-login and voluntary changes, purpose-aware recovery, and credential-version revocation.
- Added append-only Application audit writes for administrator and role management, successful Admin login and credential events, and sensitive delegated business operations. These writes share the relevant business transaction.
- Added the SQL Server migration, API reference, Swagger metadata, Source of Truth update, and domain, authorization, architecture, and SQL Server tests.

## Files created

- `PHASE_2_1_ADMINISTRATION_AND_SECURITY.md`
- `PHASE_2_1_ADMIN_RBAC_API_GUIDE.md`
- `PHASE_2_1_IMPLEMENTATION_REPORT.md`
- `src/LawyerPlatform/LawyerPlatform.Api/Authorization/RequirePermissionAttribute.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/Contracts/Administration/AdministrationRequests.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/Contracts/Auth/AdminPasswordChallengeRequests.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/Controllers/AdminAdministratorsController.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/Controllers/AdminAuditLogsController.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/Controllers/AdminPermissionsController.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/Controllers/AdminRolesController.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/OpenApi/AdministrationOperationFilter.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Abstractions/Authentication/IPasswordChallengePersistence.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Administration/AdministrationCommands.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Administration/AdministrationModels.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Administration/AdministrationPersistence.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Administration/AdministrationQueries.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Administration/AdministrationValidators.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Administration/AdministrativeAuditWriter.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Administration/AdministrativeRoleCommandHandler.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Administration/AdministratorCommandHandler.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Auth/Login/LoginCommand.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Auth/Login/LoginCommandHandler.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Auth/Login/LoginCommandValidator.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Auth/PasswordChallenges/AdminPasswordChallengeCommands.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Auth/PasswordChallenges/PasswordChallengeService.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Security/AdministrativeAuthorization.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Security/AdministrativeAuthorizationBehavior.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Security/PermissionCatalog.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Security/Permissions.cs`
- `src/LawyerPlatform/LawyerPlatform.Domain/Accounts/PasswordChallengePurpose.cs`
- `src/LawyerPlatform/LawyerPlatform.Domain/Administration/AdministrationErrors.cs`
- `src/LawyerPlatform/LawyerPlatform.Domain/Administration/AdministrativeAuditLog.cs`
- `src/LawyerPlatform/LawyerPlatform.Domain/Administration/AdministrativeRole.cs`
- `src/LawyerPlatform/LawyerPlatform.Domain/Administration/AdministrativeRolePermission.cs`
- `src/LawyerPlatform/LawyerPlatform.Domain/Administration/AdministratorProfile.cs`
- `src/LawyerPlatform/LawyerPlatform.Domain/Administration/AdministratorRole.cs`
- `src/LawyerPlatform/LawyerPlatform.Domain/Administration/Permission.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Administration/AdministrationPersistence.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Administration/AdministrationReader.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Administration/EffectivePermissionReader.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Authentication/PasswordChallengePersistence.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/Configurations/AdministrationConfiguration.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/Migrations/20261207114147_AddAdministrativeAccessControl.Designer.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/Migrations/20261207114147_AddAdministrativeAccessControl.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Seeding/PermissionCatalogSeeder.cs`
- `tests/LawyerPlatform.IntegrationTests/AdministrativeAccessSqlServerTests.cs`
- `tests/LawyerPlatform.IntegrationTests/AdministrativeArchitectureTests.cs`
- `tests/LawyerPlatform.UnitTests/Accounts/AdministrativeDomainTests.cs`
- `tests/LawyerPlatform.UnitTests/Auth/AdministrativeAuthorizationTests.cs`

## Files modified

Append the approved Phase 2.1 scope and cross-reference the implementation.

- `LAWYER_PLATFORM_SOURCE_OF_TRUTH.md`

Enforce the operation-specific permission for the existing route.

- `src/LawyerPlatform/LawyerPlatform.Api/Controllers/AdminAreasController.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/Controllers/AdminCitiesController.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/Controllers/AdminClientsController.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/Controllers/AdminConsultationRequestsController.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/Controllers/AdminContactInquiriesController.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/Controllers/AdminDashboardController.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/Controllers/AdminGovernoratesController.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/Controllers/AdminLawyersController.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/Controllers/AdminLegalSpecializationsController.cs`

Dispatch login as a command and expose current access and Admin OTP routes.

- `src/LawyerPlatform/LawyerPlatform.Api/Controllers/AuthController.cs`

Validate the current JWT role and credential state, register endpoint authorization and rate limiting, configure OpenAPI, and expose catalog synchronization to deployment tooling.

- `src/LawyerPlatform/LawyerPlatform.Api/Program.cs`

Represent Admin password expiry as nullable and expose the Admin password lifecycle contract.

- `src/LawyerPlatform/LawyerPlatform.Application/Abstractions/Authentication/IPasswordLifecycleService.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Auth/Shared/AuthResponseFactory.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Auth/Shared/AuthTokenResponse.cs`

Read and reuse the current account role, status, first-login flag, and credential version during requests.

- `src/LawyerPlatform/LawyerPlatform.Application/Abstractions/Authentication/IUserAuthenticationStateReader.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Authentication/UserAuthenticationStateReader.cs`

Register application authorization, administration persistence and readers, audit, password challenge services, and catalog initialization as appropriate.

- `src/LawyerPlatform/LawyerPlatform.Application/DependencyInjection.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/DependencyInjection.cs`

Persist audited administrative mutations with existing business changes and apply Application permission checks to their requests.

- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminClients/Common/AdminClientLifecycleService.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLawyers/Common/AdminLawyerDecisionService.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLegalSpecializations/ChangeLegalSpecializationStatus/ChangeLegalSpecializationStatusCommand.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLegalSpecializations/CreateLegalSpecialization/CreateLegalSpecializationCommand.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLegalSpecializations/UpdateLegalSpecialization/UpdateLegalSpecializationCommand.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLocations/Areas/AreaFeatures.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLocations/Cities/CityFeatures.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLocations/Governorates/GovernorateFeatures.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/ConsultationRequests/Admin/UpdateStatus/UpdateAdminConsultationStatusCommand.cs`

Apply the per-use-case Application permission check to existing administrative queries or commands.

- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminClients/GetClient/GetAdminClientQuery.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminClients/GetClients/GetAdminClientsQuery.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminClients/ReactivateClient/ReactivateClientCommand.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminClients/SuspendClient/SuspendClientCommand.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminDashboard/GetAdminDashboardQuery.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLawyers/ApproveLawyer/ApproveLawyerCommand.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLawyers/GetLawyerDetails/GetLawyerDetailsQuery.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLawyers/GetLawyerDocumentContent/GetLawyerDocumentContentQuery.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLawyers/GetLawyerProfileImage/GetLawyerProfileImageQuery.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLawyers/GetLawyers/GetLawyersQuery.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLawyers/ReactivateLawyer/ReactivateLawyerCommand.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLawyers/RejectLawyer/RejectLawyerCommand.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLawyers/RequestLawyerChanges/RequestLawyerChangesCommand.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLawyers/SuspendLawyer/SuspendLawyerCommand.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLegalSpecializations/GetLegalSpecialization/GetAdminLegalSpecializationQuery.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLegalSpecializations/GetLegalSpecializations/GetAdminLegalSpecializationsQuery.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/ConsultationRequests/Admin/GetRequest/GetAdminConsultationRequestQuery.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/ConsultationRequests/Admin/GetRequests/GetAdminConsultationRequestsQuery.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/ContactInquiries/Admin/GetDetails/GetContactInquiryDetailsQuery.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/ContactInquiries/Admin/GetList/GetContactInquiriesQuery.cs`

Enforce email OTP for Admin and retain the legacy password-change path for the original roles.

- `src/LawyerPlatform/LawyerPlatform.Application/Features/Auth/ChangePassword/ChangePasswordCommandHandler.cs`

Route recovery through shared purpose-bound challenges and preserve safe request, verification and confirmation contracts.

- `src/LawyerPlatform/LawyerPlatform.Application/Features/Auth/ForgotPassword/RequestOtp/RequestPasswordResetOtpCommandHandler.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Auth/ForgotPassword/RequestOtp/RequestPasswordResetOtpSpecifications.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Auth/ForgotPassword/ResetPassword/ResetPasswordCommandHandler.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Auth/ForgotPassword/ResetPassword/ResetPasswordCommandValidator.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Auth/ForgotPassword/VerifyOtp/VerifyPasswordResetOtpCommandHandler.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Auth/ForgotPassword/VerifyOtp/VerifyPasswordResetOtpCommandValidator.cs`

Use the existing email transport and bilingual template for both OTP purposes.

- `src/LawyerPlatform/LawyerPlatform.Application/Notifications/Email/IPasswordResetOtpEmailFactory.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Notifications/Email/PasswordResetOtpEmailFactory.cs`

Add the fixed Admin role value 4.

- `src/LawyerPlatform/LawyerPlatform.Domain/Accounts/AccountRole.cs`

Persist purpose and credential version and enforce account, purpose and eligibility matching.

- `src/LawyerPlatform/LawyerPlatform.Domain/Accounts/PasswordResetChallenge.cs`

Add Admin creation, account lifecycle, login tracking, email-change revocation, password reset, and session revocation.

- `src/LawyerPlatform/LawyerPlatform.Domain/Accounts/UserAccount.cs`

Add English and Arabic administration and password-challenge messages.

- `src/LawyerPlatform/LawyerPlatform.Domain/Resources/ErrorMessage.ar.resx`
- `src/LawyerPlatform/LawyerPlatform.Domain/Resources/ErrorMessage.cs`
- `src/LawyerPlatform/LawyerPlatform.Domain/Resources/ErrorMessage.resx`

Implement restricted Admin JWT lifetimes and nullable Admin password expiry.

- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Authentication/JwtProvider.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Authentication/PasswordLifecycleService.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Options/JwtOptions.cs`

Generate the configured number of cryptographically secure OTP digits with the existing secret generator.

- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Authentication/PasswordResetSecretGenerator.cs`

Index current challenges by account and purpose.

- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/Configurations/PasswordResetChallengeConfiguration.cs`

Register and describe the administration schema and added account and challenge fields.

- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/LawyerPlatformDbContext.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/Migrations/LawyerPlatformDbContextModelSnapshot.cs`

Map SQL Server administration uniqueness and concurrency conflicts to stable errors.

- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/LawyerPlatformUniqueConstraintExceptionMapper.cs`

Extend the existing test infrastructure or assertions for the approved login and password policy contracts.

- `tests/LawyerPlatform.IntegrationTests/CustomWebApplicationFactory.cs`
- `tests/LawyerPlatform.UnitTests/Accounts/PasswordLifecycleTests.cs`
- `tests/LawyerPlatform.UnitTests/Auth/PasswordResetSecurityTests.cs`
- `tests/LawyerPlatform.UnitTests/Auth/ValidatorTests.cs`

The login use case changed from a query to a command because Admin login now records activity. The corresponding query files were replaced by the login command files listed above.

- `src/LawyerPlatform/LawyerPlatform.Application/Features/Auth/Login/LoginQuery.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Auth/Login/LoginQueryHandler.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Auth/Login/LoginQueryValidator.cs`

## Database changes

Migration `20261207114147_AddAdministrativeAccessControl` adds six tables. All administration foreign keys use restrictive database deletion semantics.

| Change | Database objects |
| --- | --- |
| Administrator identity | `AdministratorProfiles` with unique `UserAccountId`, restricted FK to `UserAccounts`, row version, and creation-time pagination index |
| Role catalog | `AdministrativeRoles` with unique normalized Arabic and English names and a row version |
| Fixed permissions | `Permissions` with unique code and module plus active-state index |
| Role membership | `AdministratorRoles` with a profile and role composite key, both foreign keys, assignment metadata, and role ID index |
| Role grants | `AdministrativeRolePermissions` with a role and permission composite key, both foreign keys, and permission ID index |
| Audit | `AdministrativeAuditLogs` with bounded payload columns and indexes on actor and creation time, entity type and ID plus creation time, and creation time plus ID |
| Account changes | Nullable `UserAccounts.LastLoginOnUtc` and the existing account concurrency and identity uniqueness constraints |
| OTP changes | `PasswordResetChallenges.Purpose` and `CredentialVersionAtCreation`, plus an account, purpose, and timestamp index and a filtered unique current-challenge index |

Migration backfills old challenges as ForgotPassword with the associated account credential version and invalidates outstanding legacy secrets. Existing rows, identity enum values and password hashes are preserved. The downgrade guard protects persisted administrators, roles, and audit records.

## API changes

The reviewed route inventory matches the current source. The 26 new routes cover 11 administrator management, eight role management, one permission catalog, two audit, one current user, and three OTP operations. The 48 affected routes consist of 43 delegated business operations and five existing authentication operations. The guide lists the methods, paths, required authorization, filters, write bodies, success schemas and compatibility changes for each. [Complete API inventory and authorization matrix](PHASE_2_1_ADMIN_RBAC_API_GUIDE.md)

## Security verification

| Risk | Control and verification |
| --- | --- |
| Privilege escalation and stale JWT grants | Current persisted role, status and credential version are checked. A distinct SQL-backed permission read authorizes known codes. Management requires SuperAdmin in the API and Application. Tests exercise unknown codes, inappropriate actors and retained JWTs after role changes |
| Revoked JWT reuse and first-login bypass | Shared credential-version validation rejects earlier sessions. Admin password changes require email OTP. Restricted tokens are denied administrative endpoints. SQL Server tests exercise first login, explicit revocation, password change and reset, suspension, deactivation and account reactivation |
| OTP replay, cross-account and cross-purpose use | HMAC input binds account, challenge, purpose and credential version. The filtered unique index, account lock and challenge row version enforce cooldown and single-use transitions. SQL Server tests exercise competing requests, verification and confirmation, and attempts from a different account or purpose |
| Document exposure | The private content endpoint checks `Lawyers.ViewDocuments` independently. The SQL Server acceptance test confirms denial for a lawyer manager with view and approval grants |
| Concurrent administrative mutation | SQL Server row versions detect stale writers. Transaction-scoped locks protect role and permission eligibility at assignment. SQL Server tests cover concurrent replacements and overlapping role deactivation and assignment |
| Sensitive audit data | Explicitly selected fields and bounded JSON omit credentials, full contact details and raw free-text reasons. The acceptance test verifies the actual Admin actor and forces a SQL audit failure to confirm account and profile creation roll back |

## Testing report

| Suite | Executed | Passed | Failed | Skipped |
| --- | ---: | ---: | ---: | ---: |
| LawyerPlatform unit tests | 348 | 347 | 1 | 0 |
| BuildingBlock suite | 323 | 317 | 6 | 0 |
| LawyerPlatform integration tests | 139 | 138 | 1 | 0 |
| Total | 810 | 802 | 8 | 0 |
| SQL Server integration subset | 13 | 12 | 1 | 0 |
| Administration architecture and Swagger subset | 3 | 3 | 0 | 0 |

The initial verification used a NuGet audit override because restore reported advisories for `System.Security.Cryptography.Pkcs` 10.0.0 and `SSH.NET` 2025.1.0. The dependency follow-up pinned `System.Security.Cryptography.Pkcs` 10.0.15 and `SSH.NET` 2026.0.1 through central package management. The audited restore and standard solution build then passed with zero errors and warnings. Both new SQL Server tests passed, including the end-to-end lifecycle. The focused integration run passed all eight tests. The final suite reproduced eight baseline failures and had zero new failures.

```powershell
# Baseline on 118cf51
dotnet build LawyerPlatform.sln --nologo
dotnet test LawyerPlatform.sln --nologo /p:NuGetAudit=false

# Verification with isolated SQL Server LocalDB test databases
$env:LAWYERPLATFORM_SQLSERVER_TEST_CONNECTION_STRING = 'Server=(localdb)\MSSQLLocalDB;Integrated Security=True;TrustServerCertificate=True'
dotnet build LawyerPlatform.sln --nologo /p:NuGetAudit=false
dotnet test LawyerPlatform.sln --no-build --no-restore --nologo --logger trx --results-directory (Join-Path $env:TEMP 'LawyerPlatform-AVK-P21-VerifiedFinal')
dotnet test tests/LawyerPlatform.IntegrationTests --no-restore --nologo --filter 'FullyQualifiedName~AdministrativeAccessSqlServerTests|FullyQualifiedName~AdministrativeArchitectureTests|FullyQualifiedName~PasswordResetAccountStatusTests|FullyQualifiedName~PhaseOneAuthorizationSwaggerAndCatalogRemovalTests'

# Migration and deployment command verification
$infraProject = 'src/LawyerPlatform/LawyerPlatform.Infrastructure'
$apiProject = 'src/LawyerPlatform/LawyerPlatform.Api'
dotnet ef migrations has-pending-model-changes --project $infraProject --startup-project $apiProject --no-build
dotnet ef migrations script --idempotent --project $infraProject --startup-project $apiProject --no-build --output (Join-Path $env:TEMP 'LawyerPlatform-AVK-P21-Migrations.sql')
dotnet ef database update 20261207114147_AddAdministrativeAccessControl --project $infraProject --startup-project $apiProject --no-build
dotnet run --project $apiProject --no-build --no-launch-profile -- --sync-permission-catalog
```

EF reported that the model matches the migration snapshot. Migration application passed in LocalDB, and the catalog-only command ran twice on a disposable LocalDB database with 34 active permissions after both runs. The test fixture used a fake email sender.

## Configuration and deployment

The new `Authentication__Jwt__RestrictedAdminTokenExpirationMinutes` defaults to 10 and is capped by the regular access-token lifetime. Existing `PasswordReset__*` settings control both challenge purposes. `PasswordReset__OtpLength` defaults to six digits and supports six through twelve. Existing database, signing key, HMAC, email, and email branding settings apply. Apply the SQL migration and synchronize the catalog before routing traffic to the updated API. The schema, configuration keys, controlled migration and verification commands are documented in the technical guide. [Deployment instructions](PHASE_2_1_ADMINISTRATION_AND_SECURITY.md#deployment-and-verification)

## Remaining issues

- Six baseline BuildingBlock tests fail. One expects SDK roll-forward mode `latestPatch` while `global.json` contains `latestFeature`. Five try to resolve their `PublicAPI.Shipped.txt` files from repository-root project paths.
- `LawyerProfileLifecycleTests.ApprovedProfile_AllowsPublicEditsButProtectsIdentityFields` fails on baseline and final code.
- `SqlServerIdentityPersistenceTests.MigratedSqlServerReceivesTheCompleteIdempotentEgyptHierarchy` expects 27 governorates and finds 29 on baseline and final code.
- External SMTP delivery and production rollout remain deployment validations. Local tests cover the registered recipient, safe sender integration, failure handling and challenge contents.

## Definition of Done

| Requirement group | Result |
| --- | --- |
| Repository audit and baseline | Complete. Reviewed the attached specification, actual projects and public contracts, repository guidance, Source of Truth, current routes and handlers, account and OTP state, seeding, migrations, audit and transaction infrastructure |
| Fixed account roles and administrator lifecycle | Implemented and verified with domain and SQL Server tests |
| Multiple role assignments, active-state rules, catalog count and idempotent synchronization | Implemented and verified with domain, SQL Server and CLI checks |
| SuperAdmin management protections, default deny, current persisted state, immediate grants and protected documents | Implemented and verified with authorization, architecture and SQL Server tests |
| Mandatory first login, email OTP, recovery, absence of periodic Admin expiry and session revocation | Implemented and verified with unit and integration tests |
| SQL Server migration, concurrency, transaction atomicity and sanitized audit history | Implemented and verified in isolated LocalDB databases |
| Localized messages, OpenAPI, Source of Truth and both documentation guides | Delivered. OpenAPI assertions passed |
| Domain, authorization, integration, SQL Server, regression and architecture tests | Executed. Eight baseline failures remain and all added tests passed |
| Repository-wide clean build and all tests passing | Audited build passes. Eight baseline test failures remain |
| Scope and BuildingBlock | Application, Infrastructure, Domain, API and tests carry the feature changes. The BuildingBlock diff is empty |
