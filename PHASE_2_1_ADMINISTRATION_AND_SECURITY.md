# Phase 2.1 administration and security

AVK-P2.1-001 adds administrative delegation to the existing .NET 10 API and SQL Server persistence layer. The [frontend API guide](PHASE_2_1_ADMIN_RBAC_API_GUIDE.md) enumerates the 26 new routes, all 43 delegated Phase 1 operations, the five affected authentication routes, and their contracts.

## Approved rules

- Account roles are SuperAdmin = 1, Lawyer = 2, Client = 3, and Admin = 4. Guest access remains anonymous. SuperAdmin creates an Admin through the management API using globally unique account credentials and contact information.
- Only SuperAdmin manages administrator profiles, account status, initial passwords, sessions, role definitions, assignments, and audit reads. Both names of a role are required and unique after normalization. A role starts active.
- Each administrator can have multiple roles, and each role can have multiple developer-defined permissions. Effective access is the distinct union from active roles and active supported permissions. Direct grants, wildcard grants, implicit permission hierarchy, account conversion, and role deletion are outside the model.
- Role deactivation preserves links and takes effect on the next authorization check. Reactivation restores the contribution for all assigned administrators. Administrator creation requires an active role. An existing administrator may have zero roles or retain an inactive assignment.
- An administrator starts Active and must change the initial password using email verification. The same flow supports voluntary changes. Anonymous email recovery is available through the existing routes. SuperAdmin resets impose the initial change again. Admin passwords have no periodic expiration.
- Administrative account lifecycle, relationship changes, successful authentication events, and delegated business mutations produce persistent audit records.

## Architecture and authorization

The Domain owns account transitions, role and profile invariants, and challenge consumption. Application uses BuildingBlock CQRS and Result contracts. Transaction-marked commands persist related entities and audit records through the existing unit of work. Infrastructure owns relational mappings, database reads, catalog synchronization and SQL Server locking. API controllers authorize, bind and send requests through MediatR.

Every bearer authentication checks signature, issuer, audience, expiration, current account status, role, and credential version. The restricted-password middleware gates ordinary API operations. Permission authorization checks mandatory password state and the source catalog before a SuperAdmin bypass or any dynamic lookup. ASP.NET Core authorization and the Application pipeline apply the same permission rule. In a request, the resolved state and distinct permission set are loaded once as needed. Separate requests read committed SQL state. A stale database definition for a retired code cannot grant access. Authorization treats private lawyer document content as a separate operation. The existing owner document route remains scoped to the owning Lawyer.

Role and profile updates compare the supplied SQL Server row version and let EF enforce it during writes. Relationship replacements preserve unchanged links and touch the aggregate so simultaneous replacements cannot silently overwrite each other. Role and permission selection uses SQL Server HOLDLOCK inside the command transaction, so concurrent deactivation or retirement cannot change the validated rows until assignment commits.

## Administrator lifecycle

- Create sets `Active`, `IsFirstLogin = true`, and credential version 1. The initial password is hashed with the existing password service.
- The valid transitions are Active to Suspended or Inactive, Suspended to Active via reactivate, and Inactive to Active via activate. Suspension and deactivation revoke all previous tokens and invalidate outstanding password challenges. An activation never changes a revoked token back to valid.
- Changing the registered email, resetting the password, and explicitly revoking sessions invalidate outstanding challenges and increase the credential version. Reset preserves the current status. A successful login records `LastLoginOnUtc` with its audit event.
- Replacing roles takes effect without issuing a JWT. The management version represents profile and management changes. The account and profile both retain database concurrency tokens.

## Password challenges

Admin login returns a limited bearer session when first login is pending. Its configured lifetime defaults to ten minutes and cannot exceed the regular access-token lifetime. Admin change OTP endpoints accept active restricted and regular Admin sessions. The legacy change endpoint returns a localized error for Admin. The original login URL and the existing Lawyer, Client, and SuperAdmin expiry rules are preserved.

Active administrators can recover their password by email. Suspended and inactive administrators receive the same anonymous request response as eligible accounts. The existing Lawyer and Client recovery behavior continues to allow password recovery without changing account or approval status.

The existing OTP generator, HMAC implementation, password service, email sender and options are shared. Persisted HMACs bind the secret to the challenge, account, purpose and credential version. Verification is time-limited, attempt-limited and single-use. The OTP request uses a transaction-scoped account lock and sends email after committing its database write. A unique filtered index allows one current challenge per account and purpose. The prior challenge is invalidated before replacement within that transaction. Failed attempts commit their counter even when verification returns a failure. Confirmation consumes the token, changes the password, increments the credential version, invalidates other outstanding challenges and records audit in the same transaction. Admin change and recovery require sign-in afterwards.

| Configuration | Default |
| --- | --- |
| `Authentication:Jwt:RestrictedAdminTokenExpirationMinutes` | 10, allowed range 1–15 |
| `PasswordReset:OtpLength` | 6, allowed range 6–12 |
| `PasswordReset:OtpExpirationMinutes` | 5 |
| `PasswordReset:MaximumVerificationAttempts` | 5 |
| `PasswordReset:ResendCooldownSeconds` | 60 |
| `PasswordReset:ResetTokenExpirationMinutes` | 10 |

The Admin OTP endpoints also apply fixed-window limits per authenticated account and per client IP. SQL state enforces resend cooldown and verification attempts across instances. Email delivery is best effort after commit using the existing sender. OTP content stays out of the persistent email outbox.

## SQL Server schema

Migration `20261207114147_AddAdministrativeAccessControl` adds the following tables and columns.

| Table | Keys and indexes |
| --- | --- |
| `AdministratorProfiles` | Guid key, unique restricted `UserAccountId` FK, index on timestamp and ID, row version |
| `AdministrativeRoles` | Guid key, unique normalized Arabic and English names, row version |
| `Permissions` | Guid key, unique code, index on module and active state |
| `AdministratorRoles` | Composite profile ID and role ID key, restricted foreign keys, index on role ID |
| `AdministrativeRolePermissions` | Composite role ID and permission ID key, restricted foreign keys, index on permission ID |
| `AdministrativeAuditLogs` | Guid key, indexes on actor and timestamp, entity and timestamp, and timestamp and ID |
| `UserAccounts` | Adds nullable `LastLoginOnUtc`. Existing identity uniqueness and row version apply |
| `PasswordResetChallenges` | Adds `Purpose` and `CredentialVersionAtCreation`. Indexes account, purpose and creation date. Filtered unique index on account and purpose applies to unconsumed, non-invalidated rows |

The migration preserves account records, passwords, role values and existing challenge history. It marks outstanding legacy challenges invalid and backfills their purpose and credential version because the old hashes were generated without the new binding. Users with an in-flight pre-deployment recovery should re-request their OTP. Downgrade is guarded when any Admin account, role, or audit rows exist. A reviewed backup or forward migration is required in that case.

## Catalog and audit

The source catalog contains these 37 codes with Arabic and English names and descriptions.

- Dashboard (1) — `Dashboard.View`
- Lawyers (8) — `Lawyers.View`, `Lawyers.ViewDocuments`, `Lawyers.Approve`, `Lawyers.Reject`, `Lawyers.RequestChanges`, `Lawyers.Suspend`, `Lawyers.Reactivate`, `Lawyers.Export`
- Clients (4) — `Clients.View`, `Clients.Suspend`, `Clients.Reactivate`, `Clients.Export`
- Consultations (3) — `Consultations.View`, `Consultations.UpdateStatus`, `Consultations.Export`
- Governorates (5) — `Governorates.View`, `Governorates.Create`, `Governorates.Update`, `Governorates.Activate`, `Governorates.Deactivate`
- Cities (5) — `Cities.View`, `Cities.Create`, `Cities.Update`, `Cities.Activate`, `Cities.Deactivate`
- Areas (5) — `Areas.View`, `Areas.Create`, `Areas.Update`, `Areas.Activate`, `Areas.Deactivate`
- LegalSpecializations (5) — `LegalSpecializations.View`, `LegalSpecializations.Create`, `LegalSpecializations.Update`, `LegalSpecializations.Activate`, `LegalSpecializations.Deactivate`
- ContactInquiries (1) — `ContactInquiries.View`

Catalog synchronization inserts new definitions, updates metadata by stable code, and retires removed definitions while preserving IDs and existing links. Returning codes become active again. SQL Server serializes deploy-time synchronization. Newly introduced codes require explicit assignment.

Audits capture the actor, role, action, affected entity, time and trace correlation. Payloads use allowlisted IDs, status values, numeric settings and field-change flags. Audit records omit raw reasons because free-text reasons can include sensitive information. Existing business status histories retain their Phase 1 behavior. Passwords, tokens, OTPs, credential material, email addresses, phone numbers and document contents are excluded. The audit list is paginated, and only SuperAdmin can retrieve details.

## Deployment and verification

Supply environment-specific `ConnectionStrings__Database`, `Authentication__Jwt__Issuer`, `Authentication__Jwt__Audience`, `Authentication__Jwt__Key`, and `PasswordReset__HmacSecret` through existing secret management. Configure `Smtp__Host`, `Smtp__Port`, `Smtp__FromEmail`, provider credentials through `Smtp__UserName` and `Smtp__Password` where required, and `EmailBranding__FooterImageUrl`. The new restricted-token lifetime is optional. Keep both `DatabaseInitialization__ApplyMigrationsOnStartup` and `DatabaseInitialization__ApplySeedingOnStartup` false for ordinary production startup.

From the repository root in PowerShell, set the controlled SQL Server connection through your environment. Use the design-time factory in Infrastructure and the API startup project.

```powershell
$infraProject = 'src/LawyerPlatform/LawyerPlatform.Infrastructure'
$apiProject = 'src/LawyerPlatform/LawyerPlatform.Api'
dotnet build LawyerPlatform.sln
dotnet ef migrations has-pending-model-changes --project $infraProject --startup-project $apiProject --no-build
dotnet ef migrations script --idempotent --project $infraProject --startup-project $apiProject --no-build --output .\lawyer-platform-migrations.sql
dotnet ef database update 20261207114147_AddAdministrativeAccessControl --project $infraProject --startup-project $apiProject --no-build
dotnet run --project $apiProject --no-build --no-launch-profile -- --sync-permission-catalog
```

For future development migrations, use `dotnet ef migrations add <Name> --project $infraProject --startup-project $apiProject --output-dir Persistence/Migrations`. The dedicated synchronization command exits without starting HTTP or running the other seeders. Startup seeding also includes catalog synchronization when intentionally enabled.

Verify the target migration in `__EFMigrationsHistory`, inspect `sys.tables` and `sys.indexes` for the new schema, and verify the active definitions in `Permissions`. The RBAC release introduced 34 active codes. The AVK-P2.1-002 catalog has 37, including three export permissions synchronized by the same command. Run a smoke test using a SuperAdmin and an Admin account created in a controlled environment before enabling traffic. Start the API with `dotnet run --project $apiProject --no-build --no-launch-profile` for development or use the deployed API executable in production. Apply schema and catalog changes before rolling out the updated API.

```powershell
dotnet test LawyerPlatform.sln
dotnet test tests/LawyerPlatform.IntegrationTests --filter 'Category=SqlServerIntegration'
dotnet test tests/LawyerPlatform.IntegrationTests --filter 'FullyQualifiedName~AdministrativeAccessSqlServerTests'
```

SQL Server tests use the repository's Testcontainers fixture or `LAWYERPLATFORM_SQLSERVER_TEST_CONNECTION_STRING` pointing to a dedicated test instance with database-create privileges. For LocalDB use `Server=(localdb)\MSSQLLocalDB;Integrated Security=True;TrustServerCertificate=True`. The test fixture creates and cleans up its own isolated database.

## Operational limits and future work

Rate-limit counters in the API are local to each process. The shared database enforces resend spacing, maximum verification attempts and single use. The existing email sender can fail after a challenge is stored, so the user may need to request a new code after the cooldown. The feature uses credential-version revocation for all sessions and leaves individual device session management and frontend implementation for future scope.

## Business data export

AVK-P2.1-002 adds independent Lawyers, Clients, and Consultation Requests exports. Each requires its View and Export permissions for an Admin. See the [API guide](AVK_P2_1_002_API_GUIDE.md) and [implementation and deployment report](AVK_P2_1_002_IMPLEMENTATION_REPORT.md).
