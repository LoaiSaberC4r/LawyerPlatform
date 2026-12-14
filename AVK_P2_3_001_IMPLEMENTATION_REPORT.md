# AVK-P2.3-001 — Permanent account and administrative role deletion

Implemented on `codex/avk-p2.3-001-account-hard-delete`. This phase covers a single client, lawyer, administrator or administrative role per operation. BuildingBlock and package versions are unchanged.

## API

Use an active SuperAdmin bearer token with a current credential version and no outstanding password-change requirement. Both ASP.NET authorization and the application enforce this rule. Admin permissions cannot grant access.

| Target GUID | GET | DELETE |
|---|---|---|
| Client profile | `/api/v1/admin/clients/{clientId}/deletion-eligibility` | `/api/v1/admin/clients/{clientId}/permanent` |
| Lawyer profile | `/api/v1/admin/lawyers/{lawyerId}/deletion-eligibility` | `/api/v1/admin/lawyers/{lawyerId}/permanent` |
| Administrator profile | `/api/v1/admin/administrators/{id}/deletion-eligibility` | `/api/v1/admin/administrators/{id}/permanent` |
| Administrative role | `/api/v1/admin/roles/{id}/deletion-eligibility` | `/api/v1/admin/roles/{id}/permanent` |

Supply the profile ID for all three accounts. A SuperAdmin normally has no administrator profile. A lookup by its account ID therefore returns 404. A malformed administrator profile linked to a SuperAdmin remains protected.

An eligible account returns HTTP 200 with both SQL Server row versions.

```json
{
  "canHardDelete": true,
  "blockers": [],
  "rowVersion": "AAAAAAAAB9E=",
  "accountRowVersion": "AAAAAAAAB9I="
}
```

Send an `application/json` DELETE body using those exact Base64 tokens. For a role, omit `accountRowVersion`.

```json
{
  "reason": "Duplicate registration created in error",
  "rowVersion": "AAAAAAAAB9E=",
  "accountRowVersion": "AAAAAAAAB9I=",
  "confirmPermanentDeletion": true
}
```

A blocked preview still returns 200 with `canHardDelete: false`, current versions and an array of localized blockers, for example `{"code":"Lawyer.HasConsultationRequests","message":"The lawyer has consultation requests.","count":null}`. No dependent records or storage keys are returned. A 204 confirms the database transaction committed. Physical cleanup can still be pending.

Use 400/422 for binding or validation errors, 401 for unauthenticated requests, 403 for denied access, 404 for missing targets, 409 for blocked or stale requests and 500 for unexpected failures. On a conflict, obtain a fresh preview. After a transport failure, check the immutable audit before repeating an operation.

## Rules and error codes

The reason must describe the administrative purpose. Send 5–500 characters after trimming and at most 500 input characters. Avoid secrets, identifiers, personal contact details and private document or consultation content. Detection is heuristic. FluentValidation adds the standard `Validation.` prefix to the following `HardDelete.` codes: `DeletionReasonRequired`, `DeletionReasonTooShort`, `DeletionReasonTooLong`, `SensitiveReason`, `InvalidRowVersion` and `ConfirmationRequired`. Stale versions return `HardDelete.ConcurrencyConflict`. Each target also uses its existing `NotFound` code.

| Code prefix | Blocker suffixes | Decision |
|---|---|---|
| `Client.` | `HardDeleteRequiresInactiveAccount`, `HasConsultationRequests`, `HasProtectedHistory`, `HasDependencies` | Only Suspended or Inactive. All consultation statuses block. |
| `Lawyer.` | `HardDeleteRequiresInactiveAccount`, `HardDeleteInvalidApprovalStatus`, `HasConsultationRequests`, `HasProtectedApprovalHistory`, `HasProtectedVerificationHistory`, `HasProtectedDocuments`, `HasDependencies` | Same account and consultation restrictions. Only Draft, ChangesRequested, Rejected or Suspended profiles qualify. Registration creates no status event. Every recorded transition, previous approval or review blocks deletion. Only PendingReview files can be removed, including soft-deleted files. |
| `Administrator.` | `HardDeleteRequiresInactiveAccount`, `CannotDeleteSelf`, `ProtectedAccount`, `HasProtectedBusinessHistory`, `HasDependencies` | Only a different Suspended or Inactive Admin. Explicitly classified identity, credential, login, session, status and assignment maintenance is allowed. Unknown actions, business audits, approvals, reviews, consultation decisions and publication history block. |
| `AdministrativeRole.` | `HardDeleteRequiresInactive`, `HasAssignedAdministrators` | Inactive with zero assignments. Remove assignments explicitly, even for inactive admins. The model has no system-role flag. SuperAdmin is an account role. |

## Transaction and evidence

- The existing transactional command pipeline commits one unit of work. SQL Server holds the actor check, locks target keys and protects history predicates. Scoped set deletes physically remove eligible rows without disabling the soft-delete interceptor. A transient retry rechecks the operation and uses the staged audit ID to verify uncertain commits.
- Account deletion removes reset challenges, profile and identity. Lawyer cleanup also removes office, specialization links, availability, consultation settings and eligible documents. Administrators lose assignments. Role deletion removes permission links only. Reference data and permission definitions survive.
- Audit actions are `Clients.HardDeleted`, `Lawyers.HardDeleted`, `Administrators.HardDeleted` and `AdministrativeRoles.HardDeleted`. The existing writer records actor, target, reason, status, counts, trace and UTC time. SQL triggers and EF reject evidence and audit edits. Audit retrieval needs no live actor.
- Identity creation reserves a new immutable subject ID. Existing unique indexes continue to reserve credentials until physical deletion. A replacement receives fresh IDs and grants. JWT validation reads account ID, status, role and credential version. Request-scoped identity and permission reads clear after commit. Lawyer and dashboard reads have no separate cache tags. The legal publication cache is unaffected.
- Pending and claimed lifecycle mail is cancelled by notification type and profile ID. The worker rechecks claim ownership before sending. An in-flight SMTP handoff cannot be recalled. Sent history and unrelated messages survive.

## Deployment and recovery

1. Back up and drain older API and worker instances. Apply `20261214092735_AccountHardDeleteFoundation` once using the existing controlled EF deployment. The migration reserves existing IDs in `LegalAgreementSubjects`, adds the replacement acceptance FK before dropping the original, and leaves evidence values, owner checks, uniqueness and guest relationships intact. It adds `FileCleanupJobs`, indexes for leases, references and dependencies, and append-only triggers. Existing concurrency columns suffice. Downgrade refuses retired subjects, cleanup jobs or deletion events. Use a reviewed forward fix after deletions.
2. Deploy the new backend, synchronize its catalog with `--sync-permission-catalog` and resume traffic. Production migration and seeding switches remain unchanged. Existing role grants stay intact. Verify DELETE bodies through the actual proxy and ensure public uploads route through the application. Purge any external cached media. Never expose the storage root directly.
3. Keep the host running and restrict filesystem writes to the trusted service. Public image requests check the committed audit for the retired lawyer namespace and use no-store. Private downloads require a live reference. The worker checks current references, ownership, path segments and reparse points before using media storage. Missing files succeed. Failed jobs remain available for review.

The `FileCleanup` defaults in API settings are `Enabled=true`, `BatchSize=50`, `MaxAttempts=10`, `PollingIntervalSeconds=30`, `LeaseDurationMinutes=5`, `InitialRetryDelaySeconds=60` and `MaxRetryDelayMinutes=60`. The worker validates these settings at startup, claims committed work by token, recovers expired leases and retries temporary failures with capped exponential backoff and jitter. Restart resumes processing. Monitor the `LawyerPlatform.FileCleanup` meter for `file_cleanup_pending_jobs`, `file_cleanup_oldest_pending_age_seconds`, `file_cleanup_completed_total`, `file_cleanup_failed_total`, `file_cleanup_retry_total` and `file_cleanup_duration_seconds`.

Only an authorized database operator should recover a failed job. Record the change ticket, job ID, error code and row version. Correct storage access or availability and confirm ownership and absence of references. Escalate unsafe keys and live references for review. Never replace a key with a supplied path. For a resolved transient failure use a parameterized, single-row update and require exactly one affected row. If zero rows change, reload the job before acting.

```sql
UPDATE dbo.FileCleanupJobs
SET Status = 1, AttemptCount = 0, NextAttemptOnUtc = SYSUTCDATETIME(),
    ProcessingToken = NULL, LeaseExpiresOnUtc = NULL, LastErrorCode = NULL
WHERE Id = @jobId AND RowVersion = @observedVersion AND Status = 4
  AND LastErrorCode = N'StorageUnavailable' AND ProcessingToken IS NULL;
```

Confirm completion using the job ID. No automatic retention or management dashboard is included. Subject separation is pseudonymization. Retention and privacy still require review.

## Verification

- `dotnet build LawyerPlatform.sln --no-restore` succeeded with zero warnings and errors. EF reported no pending model changes.
- On SQL Server 2022 Express, all six new scenarios passed. The focused integration run passed 51/51 including those six. It covered real HTTP DELETE bodies through the ASP.NET test host, concurrent deletes, a competing consultation insert, audit rollback, media access, lease recovery, retry, credential reuse, old JWT and reset rejection, and legacy evidence migration. No production database or external proxy was tested.
- The initial solution run before adding the six cases passed 900 of 908 tests. The hierarchy seeding failure passed on isolated rerun. Seven failures reproduced in unchanged areas. Five BuildingBlock public API tests look for baseline files at the repository root, one expects `latestPatch` while `global.json` specifies `latestFeature`, and `ApprovedProfile_AllowsPublicEditsButProtectsIdentityFields` expects an approved lawyer name change to fail while the existing domain permits it. These remain outside this change.

## Task 2

Implement the separate authorized workflows for `Governorates.HardDelete`, `Cities.HardDelete`, `Areas.HardDelete`, `LegalSpecializations.HardDelete`, `LegalDocuments.HardDeleteDraft` and `ContactInquiries.HardDelete`. This phase adds their catalog entries without granting them or exposing those endpoints.

## Change inventory

Paths are relative to the indicated LawyerPlatform project or the integration test project.

- **Updated Root** `LAWYER_PLATFORM_SOURCE_OF_TRUTH.md`
- **Updated Api** `Program.cs`, `appsettings.json`
- **Updated Application** `Features/Administration/AdministrativeAuditWriter.cs`, `Security/PermissionCatalog.cs`, `Security/Permissions.cs`
- **Updated Domain** `Resources/ErrorMessage.ar.resx`, `Resources/ErrorMessage.cs`, `Resources/ErrorMessage.resx`
- **Updated Infrastructure** `Administration/EffectivePermissionReader.cs`, `Authentication/UserAuthenticationStateReader.cs`, `DependencyInjection.cs`, `Email/EmailOutboxProcessor.cs`, `Email/EmailOutboxStatus.cs`, `Media/ProfileImageStaticPathPolicy.cs`, `Persistence/Configurations/EmailOutboxMessageConfiguration.cs`, `Persistence/Configurations/LawyerApprovalStatusHistoryConfiguration.cs`, `Persistence/Configurations/LawyerDocumentConfiguration.cs`, `Persistence/Configurations/LawyerProfileConfiguration.cs`, `Persistence/Configurations/LegalAgreementAcceptanceConfiguration.cs`, `Persistence/Configurations/LegalDocumentConfiguration.cs`, `Persistence/Configurations/UserAccountConfiguration.cs`, `Persistence/LawyerPlatformDbContext.cs`, `Persistence/Migrations/LawyerPlatformDbContextModelSnapshot.cs`
- **Updated Integration tests** `AdministrativeArchitectureTests.cs`, `BusinessExportApiTests.cs`, `CustomWebApplicationFactory.cs`, `LawyerDocumentReviewAuthorizationTests.cs`, `LegalDocumentsArchitectureTests.cs`, `LegalDocumentsAuthorizationTests.cs`
- **New Api** `Controllers/AdminPermanentDeletionController.cs`
- **New Application** `Features/Administration/HardDelete.cs`
- **New Domain** `Administration/HardDeleteErrors.cs`
- **New Infrastructure** `Administration/HardDeleteExecution.cs`, `Administration/HardDeleteStore.cs`, `Media/FileCleanupBackgroundService.cs`, `Media/FileCleanupJob.cs`, `Media/FileCleanupProcessor.cs`, `Options/FileCleanupOptions.cs`, `Persistence/Configurations/FileCleanupJobConfiguration.cs`, `Persistence/LegalAgreementSubject.cs`, `Persistence/Migrations/20261214092735_AccountHardDeleteFoundation.Designer.cs`, `Persistence/Migrations/20261214092735_AccountHardDeleteFoundation.cs`
- **New Integration tests** `HardDeleteSqlServerTests.cs`
- **New root guide** `AVK_P2_3_001_IMPLEMENTATION_REPORT.md`
