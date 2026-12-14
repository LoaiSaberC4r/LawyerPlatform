# AVK-P2.3-002 — Backend remaining modules and system cleanup

Implemented on `codex/avk-p2.3-001-account-hard-delete` after Task 01 commit `8615985` for [PR #26](https://github.com/LoaiSaberC4r/LawyerPlatform/pull/26). The [frontend guide](AVK_P2_3_HARD_DELETE_API_GUIDE.md) covers all 24 operations. The [Task 01 report](AVK_P2_3_001_IMPLEMENTATION_REPORT.md) remains applicable to accounts, roles and file recovery.

## New operations

| Target | GET | DELETE |
|---|---|---|
| Governorate | `/api/v1/admin/governorates/{id}/deletion-eligibility` | `/api/v1/admin/governorates/{id}/permanent` |
| City | `/api/v1/admin/cities/{id}/deletion-eligibility` | `/api/v1/admin/cities/{id}/permanent` |
| Area | `/api/v1/admin/areas/{id}/deletion-eligibility` | `/api/v1/admin/areas/{id}/permanent` |
| LegalSpecialization | `/api/v1/admin/legal-specializations/{id}/deletion-eligibility` | `/api/v1/admin/legal-specializations/{id}/permanent` |
| Lawyer document | `/api/v1/admin/lawyers/{lawyerId}/documents/{documentId}/deletion-eligibility` | `/api/v1/admin/lawyers/{lawyerId}/documents/{documentId}/permanent` |
| Legal draft | `/api/v1/admin/legal-documents/{documentType}/versions/{versionId}/deletion-eligibility` | `/api/v1/admin/legal-documents/{documentType}/versions/{versionId}/permanent` |
| Contact inquiry | `/api/v1/admin/contact-inquiries/{id}/deletion-eligibility` | `/api/v1/admin/contact-inquiries/{id}/permanent` |

Deleted metadata is paginated through `GET /api/v1/admin/lawyers/{lawyerId}/documents/deleted` and `GET /api/v1/admin/legal-documents/{documentType}/versions/deleted`.

- SuperAdmin retains exclusive access to accounts, roles and individual lawyer documents. For the six delegated modules an Admin needs both the module's `.View` permission and one of `Governorates.HardDelete`, `Cities.HardDelete`, `Areas.HardDelete`, `LegalSpecializations.HardDelete`, `LegalDocuments.HardDeleteDraft` or `ContactInquiries.HardDelete`. The same checks protect previews and lists. No automatic grants.
- Inactive locations require no children or offices. Specializations must be inactive and unused by lawyers or consultations. Existing uniqueness scopes remain intact. Only soft-deleted PendingReview documents without protected evidence and never-published deleted drafts without references qualify. Legal version counters and publication pointers remain intact.
- The public contact form stays unchanged. Administrative lists, details and previews include the inquiry token. Direct deletion cancels pending or claimed mail by inquiry ID and notification type. The audit excludes contact fields and message content. **There is no persisted legal hold.** Check external restrictions before granting access and before each inquiry deletion, including SuperAdmin operations. Keep restricted records untouched.
- The command checks actor, grants, row versions and dependencies again inside the existing transaction. SQL Server locks protect target keys, grant chains and the legal root. Foreign keys remain restrictive. Scoped physical deletes, one append-only audit, any cancellation and cleanup jobs commit together. The Task 01 retry behavior checks the staged audit ID on uncertain commits. No SMTP or file I/O runs inside deletion transactions.
- Only request-scoped identity and permission caches need clearing, after commit. They renew on the next request. No reference, search, profile, dashboard or draft cache tag was found. Published legal cache entries stay valid. Refresh clients after success and reconcile uncertain responses using audit history.
- Individual document jobs carry the document ID and separate storage owner. Profile jobs still use the profile ID. The independent worker rejects unsafe folders, links, wrong owners and referenced files, accepts missing files and stops expired final attempts at the configured limit. A 204 can precede physical cleanup. Resolve failed jobs using the Task 01 recovery procedure. Never change a storage key based on user input.

## Deployment and retention

1. Back up and drain previous API and worker instances. Apply additive EF migration `20261214100202_CompleteHardDeleteAndDataRetention` after `20261214092735_AccountHardDeleteFoundation` through the existing controlled process. It adds inquiry rowversion, nullable job `StorageOwnerId`, nullable mail `FailureReviewedOnUtc`, hash-only `EmailOutboxReceipts` and indexes for challenge terminal times, processed mail and completed jobs. No business rows, triggers, existing migrations or startup migration settings change. Downgrade refuses to discard receipts, document jobs or review markers.
2. Deploy all writers and workers together. Every mail producer must consult receipts before enabling payload cleanup. Run the existing `--sync-permission-catalog` procedure and grant the six existing permissions selectively. Verify DELETE request bodies through the proxy and ensure only the service can write the media tree. Keep `FileCleanup` configured independently.
3. `DataRetention` defaults to `Enabled=false`, `DryRun=true`, `ExecutionIntervalHours=24`, `BatchSize=500` (1–1000). Options validate on startup. For a preview set only `Enabled=true` and restart. Inspect counts and storage safety before explicitly setting `DryRun=false`. Disable and restart to stop future runs. Completed batches cannot be undone by switching back to dry run.

| Policy under DataRetention | Defaults and safeguards |
|---|---|
| PasswordChallenges | Enabled, 7 days. All purposes. Use consumption or invalidation time, otherwise require expiry of OTP and any reset token and respect verification and resend windows. |
| EmailOutbox | Enabled, Sent after 30 days from processing. Pending, Processing, claimed, scheduled and undated legacy messages stay. A SHA-256 digest of the normalized event key remains indefinitely in the same transaction as payload removal. No recipient, subject or body is retained in the receipt. |
| EmailOutbox.FailedCleanupEnabled | Off. Opt-in requires terminal failure and review, both at least 90 days old. Unreviewed failures remain. |
| EmailOutbox.CancelledCleanupEnabled | Off. Separate optional 30 days from proven cancellation. The sender excludes cancelled rows and checks ownership before SMTP. Already handed-off messages cannot be recalled. |
| FileCleanupJobs | Enabled, 30 days after completion without lease or claim. Pending, Processing and Failed remain until resolved. |
| TemporaryFiles | Off. Minimum 24 hours since last write. Only recognized `lawyers/{owner:N}/documents` or `profile` staging files named `.{id:N}.{extension}.{nonce:N}.tmp` under the configured local root. Reject links, references, recent files and busy handles. Enable only on trusted storage with the verified naming and sharing semantics. |

**Failed mail review.** An authorized operator must confirm that retries and investigation are complete, check retention restrictions, and record the ticket, reviewer, message ID and observed rowversion in the change log. Use a parameterized update for that single row. Require one affected row. On zero, reload and reassess. Never infer a missing terminal timestamp from creation time.

```sql
UPDATE dbo.EmailOutboxMessages
SET FailureReviewedOnUtc = SYSUTCDATETIME()
WHERE Id = @messageId AND RowVersion = @observedVersion AND Status = 4
  AND ProcessingToken IS NULL AND NextAttemptOnUtc IS NULL AND FailureReviewedOnUtc IS NULL
  AND ProcessedOnUtc >= CreatedOnUtc AND ProcessedOnUtc <= SYSUTCDATETIME();
```

The worker runs on startup when enabled and then on its interval. SQL Server session application locks prevent overlap across instances sharing the database. Short, retried transactions recheck each batch. Completed batches survive a subsequent failure. Logs summarize counts and duration. Meter `LawyerPlatform.DataRetention` exposes execution, failure, eligible, deletion, duration and last-success metrics. Hosts must be running for processing. Pending file jobs survive shutdown. Periods are operational defaults subject to review. Backup deletion and third-party copies are outside this implementation.

## Verification

- `dotnet build LawyerPlatform.sln --no-restore` succeeded with 0 warnings and 0 errors. EF Core `migrations has-pending-model-changes` reported no differences.
- Final filtered integration run passed **53/53**, zero skipped. The five new scenarios and six Task 01 scenarios ran against disposable SQL Server Express databases. They cover delegation and revocation, a second connection contending on a location and legal root, physical deletion, preserved evidence and version numbers, owner isolation, cleanup retry limits, cancellation, stale tokens, audit rollback, fresh migration and upgrade, disabled/preview/live retention, overlapping runs, protected files and replay suppression. Additional checks covered API and Swagger contracts, authorization, mail, contact, media, password reset, legal agreements, reference data and verification. No production database was touched.
- The full suite was not rerun. Task 01 records seven unrelated baseline failures, five PublicAPI baseline path checks, one SDK roll-forward expectation and the approved-lawyer name-change expectation. They remain outside this change.

## Files and handoff

Paths below are relative to the corresponding LawyerPlatform project. Names without an extension denote C# files.

| Area | Created | Updated |
|---|---|---|
| API | Controllers/AdminModuleDeletionController | Controllers/AdminPermanentDeletionController, appsettings.json |
| Application | Features/Administration/ModuleDeletion | Features/Administration/HardDelete, ContactInquiries admin GetContactInquiryDetailsQuery and GetContactInquiriesQuery |
| Domain | — | Administration/HardDeleteErrors, ContactInquiries/ContactInquiry, Resources/ErrorMessage.cs, ErrorMessage.resx and ErrorMessage.ar.resx |
| Infrastructure | Administration/ModuleDeletionStore, Email/EmailOutboxReceipt, Options/DataRetentionOptions, Retention/{DataRetentionProcessor, DataRetentionBackgroundService, TemporaryUploadCleanup} | DependencyInjection, Administration/{EffectivePermissionReader, HardDeleteExecution, HardDeleteStore}, Email/{EmailNotificationOutbox, EmailOutboxMessage, EmailOutboxProcessor}, Media/{FileCleanupJob, FileCleanupProcessor} |
| Persistence | Migration and designer named above | LawyerPlatformDbContext, model snapshot and ContactInquiry, EmailOutboxMessage, FileCleanupJob and PasswordResetChallenge configurations |
| IntegrationTests | ModuleDeletionSqlServerTests | AdministrativeArchitectureTests, ContactInquiryPersistenceModelTests, EmailOutboxProcessorTests, HardDeleteSqlServerTests helper visibility, LegalDocumentsApiTests |
| Repository | This report and AVK_P2_3_HARD_DELETE_API_GUIDE.md | LAWYER_PLATFORM_SOURCE_OF_TRUTH.md |

Task 03 covers permission-aware UI actions, both deleted lists, localized blockers, explicit confirmation, token handling, refresh and audit reconciliation. No frontend, BuildingBlock or package changes.
