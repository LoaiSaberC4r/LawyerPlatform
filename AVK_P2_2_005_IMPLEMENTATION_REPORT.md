# AVK-P2.2-005 Lawyer Document Verification

The feature is implemented on `codex/avk-p2.2-005-lawyer-document-verification` from fetched `origin/master` at `c24947a1b0e333f47f417477b2adb290b3e2b877`. The fetched commit matched the reviewed baseline. The implementation, tests and API guide are committed at `6688181969d90dd234b5e51b822892abd79075a0`. This report is a separate documentation commit.

## Approved decisions

| Decision | Implementation |
|---|---|
| 01 Types | Required types come from configuration. Grouping and matching are case-insensitive. |
| 02 Upload | Existing private multipart validation and storage accept multiple uploads per type. Every new file has its own ID and starts PendingReview. |
| 03 States | Persisted values are 1 PendingReview, 2 Verified, 3 Rejected and 4 LegacyUnreviewed. Responses use those string names. |
| 04 Transitions | PendingReview and LegacyUnreviewed accept one terminal decision. Deleted and previously reviewed files cannot be reviewed. |
| 05 Approval | Initial approval requires completion and verification and availability of every active file, with configured required-type coverage. Submission and reactivation use the established completion criteria. |
| 06 Admin review | PendingApproval, Approved and Suspended are reviewable. Verify checks physical availability. Reject can record unavailable evidence. |
| 07 Reasons | A rejection stores a trimmed plain-text reason of 1–1000 UTF-16 code units. Owners and administrators with private-document access can see it. |
| 08 Correction | Request-changes makes a PendingApproval profile editable. The owner can soft-delete the rejected file and upload a fresh file, retaining prior verified evidence. |
| 09 Approved replacement | Required active evidence is protected by the existing count rule and the same-type, available trusted replacement rule. |
| 10 Migration | Approved and Suspended rows become LegacyUnreviewed. All other rows become PendingReview. The classification includes soft-deleted files and creates zero review records. |
| 11 Permissions | The Lawyers module adds two explicit grants to a catalog of 46. API and MediatR enforce all required grants with current credentials and active roles. |
| 12 Summary | Owner and admin details derive status, counts and required-type coverage from active document states and physical availability. |
| 13 Evidence and audit | Each real review writes one immutable history record and one administrative metadata event atomically with the document and root. |
| 14 Notifications | Owners see decisions through their current metadata and summary. Existing profile transition email delivery uses its established workflow. |
| 15 Privacy and concurrency | Private endpoints send no-store headers. Profile and document rowversions, scoped queries and the existing legal-agreement pipeline protect writes and reads. |

## API and authorization

The [API guide](AVK_P2_2_005_API_GUIDE.md) lists all three new administrative routes, the six changed endpoint contracts, private content routes, example requests and responses, and the complete error mapping. Fluent validation returns 422. Rejection reason errors use `LawyerDocument.RejectionReasonRequired` and `LawyerDocument.RejectionReasonTooLong`. An invalid document token uses the existing `Validation.Lawyer.InvalidRowVersion` convention. An empty JSON body or unmapped JSON property returns 400. A request without a supported content type returns 415. Concurrent, terminal and unavailable verification results return 409. Existing domain violations such as incomplete profile and last required document removal remain 422.

`Lawyers.VerifyDocuments` and `Lawyers.RejectDocuments` are supported permissions with zero automatic role grants. Review writes also require `Lawyers.View` and `Lawyers.ViewDocuments`, and history requires the two View grants. Initial approval uses `Lawyers.Approve`. View-only details retain the coarse summary and redact all new per-file fields. Historical evidence and private downloads use scoped profile and document IDs.

## Migration and persistence

Migration `20261210131843_AddLawyerDocumentVerification` adds four columns to `LawyerDocuments` and a `LawyerDocumentVerificationHistories` table. The migration joins each document to its profile, assigns its state, then requires `VerificationStatus` and adds default 1. Reviewer and review-date metadata remain null on the migrated rows.

| Database object | Purpose |
|---|---|
| `CK_LawyerDocuments_Verification` | Restricts valid state and metadata combinations |
| `PK_LawyerDocumentVerificationHistories` | History ID primary key |
| `CK_LawyerDocumentVerificationHistories_Transition` | Restricts PreviousStatus to 1 or 4 and NewStatus to 2 or 3, with valid reason shape |
| `UX_LawyerDocumentVerificationHistories_DocumentId` | One history row per document, with an index for filtered history and named conflict mapping |
| `IX_LawyerDocuments_ReviewedByUserId` and `IX_LawyerDocumentVerificationHistories_ReviewedByUserId` | Reviewer foreign-key indexes created by EF |
| `FK_LawyerDocuments_UserAccounts_ReviewedByUserId` | Document reviewer, restrictive |
| `FK_LawyerDocumentVerificationHistories_UserAccounts_ReviewedByUserId` | History reviewer, restrictive |
| `FK_LawyerDocumentVerificationHistories_LawyerDocuments_LawyerDocumentId` | History parent document, restrictive |

The existing required-type index and rowversions remain in use. The history reader uses the named soft-delete filter and explicit parent visibility predicates. It projects the page from SQL and orders by UTC review time and ID. The DbContext guards both sync and async tracked changes to immutable review evidence. There are no production bulk mutations of review history.

## Concurrency, storage and privacy

- Review compares the supplied eight-byte document token before applying the decision. Review, upload and delete force an update of the tracked root by marking its current ApprovalStatus for writing. This preserves the root rowversion check even when the existing audit interceptor clears a timestamp-only modification or when the clock repeats. Initial approval checks the supplied root token and carries it through to the single SaveChanges.
- The transactional pipeline commits document state, profile rowversion, history and audit together. The composed response reaches the caller after commit. Audit metadata includes the IDs, the configured safe document type and state change. Rejection reasons, filenames and storage details stay out of administrative audit records and request logging.
- Approval and summary share the physical availability snapshot within each request. Completion accepts any available matching file of a required type. Verify checks the file at decision time. Storage can change after that check because it is outside SQL Server.
- Upload compensates a file created before a known domain or SaveChanges failure, including an optimistic concurrency failure. The transaction behavior attempts commit after the handler succeeds. An ambiguous commit can leave a storage file pending reconciliation, so the upload handler does not delete it on a commit error. Soft deletion retains physical content and history for the retention workflow.
- Private document metadata and content use `Cache-Control: no-store, private`, and routed failures suppress provider details. Scoped document metadata excludes storage keys. Public endpoints have no review fields and use the existing eligibility rules.

## Verification commands

The verification environment used Windows 10, .NET SDK 10.0.302 and runtime 10.0.16, Docker Engine 28.4.0 and SQL Server 2022 Testcontainers. The SQL Server image digest was `sha256:b1395aa51b4ec39981883560f1379ea9eba2a1c0719bf8e6477902769316bb79`. SQLite-backed tests cover additional HTTP cases.

```powershell
dotnet restore LawyerPlatform.sln
dotnet build LawyerPlatform.sln -c Release --no-restore
dotnet test LawyerPlatform.sln -c Release --no-build --logger trx --results-directory "$env:TEMP\avk005-baseline"
dotnet test LawyerPlatform.sln -c Release --no-build --logger trx --results-directory "$env:TEMP\avk005-verified"
dotnet test LawyerPlatform.sln -c Release --no-build --logger trx --results-directory "$env:TEMP\avk005-isolated"
dotnet test tests/LawyerPlatform.UnitTests -c Release --no-build --filter 'FullyQualifiedName~LawyerDocumentVerificationTests|FullyQualifiedName~RequiredDocumentAvailabilityTests|FullyQualifiedName~UploadDocumentHandlerTests|FullyQualifiedName~ArchitectureTests'
dotnet test tests/LawyerPlatform.IntegrationTests -c Release --no-build --filter 'FullyQualifiedName~LawyerDocumentVerificationSqlServerTests|FullyQualifiedName~LawyerDocumentReviewAuthorizationTests|FullyQualifiedName~LawyerOnboardingLifecycleTests|FullyQualifiedName~AdministrativeArchitectureTests|FullyQualifiedName~LegalAgreementProtectedWritesSqlServerTests' --logger 'console;verbosity=normal'
dotnet list LawyerPlatform.sln package --vulnerable --include-transitive --no-restore
git diff --check
git diff --cached --check
$opts = @('--project','src/LawyerPlatform/LawyerPlatform.Infrastructure','--startup-project','src/LawyerPlatform/LawyerPlatform.Api','--configuration','Release','--no-build')
$design = 'Server=localhost;Database=LawyerVerificationDesign;Integrated Security=true;TrustServerCertificate=true'
dotnet ef migrations has-pending-model-changes @opts -- --ConnectionStrings:Database $design
dotnet ef migrations script 20261210105758_AddLegalAgreementAcceptances 20261210131843_AddLawyerDocumentVerification --idempotent @opts --output "$env:TEMP\avk005-migration.sql" -- --ConnectionStrings:Database $design
```

Restore and Release build returned 0, with zero build warnings. EF reported zero pending model changes. The generated transactional, idempotent upgrade SQL was reviewed for the backfill, PendingReview default, named checks, unique index and restrictive delete actions. NuGet vulnerability auditing returned 0 with no vulnerable direct or transitive packages reported by the configured sources. The feature changes no BuildingBlock sources or package declarations.

## Test results

| Suite | Baseline passed / total | Isolated feature run passed / total |
|---|---:|---:|
| BuildingBlock | 317 / 323 | 317 / 323 |
| LawyerPlatform unit | 402 / 403 | 409 / 410 |
| LawyerPlatform integration | 172 / 172 | 175 / 175 |
| All tests | 891 / 898 | 901 / 908 |

Both full runs returned exit code 1. The TRX failure names match exactly, with seven failures, zero newly failing or skipped tests, and ten additional passing tests.

The focused unit run passed all 11 checks. The focused integration run passed all nine checks, including fresh and upgraded SQL Server schemas, review authorization, legal-agreement protected writes, onboarding, audit/history rollback and conflicts across document and profile writes. The SQL tests also exercised legacy replacement, deleted evidence, exclusive removal of one of two trusted files, compensation after a stale upload and a concurrent request-changes action during approval.

The freshly executed baseline returned exit code 1 with these seven test failures.

- `LawyerPlatform.UnitTests.Lawyers.LawyerProfileLifecycleTests.ApprovedProfile_AllowsPublicEditsButProtectsIdentityFields` expected a full-name edit to fail.
- `BuildingBlock.Tests.Phase1FoundationTests.Global_json_pins_a_stable_dotnet10_feature_band_to_patch_roll_forward` expected `latestPatch`. The repository's `global.json` sets `latestFeature`.
- `BuildingBlock.Tests.Phase5PublicApiBaselineTests.Shipped_baseline_covers_exported_types_and_members` failed its five cases for `BuildingBlock.Domain`, `BuildingBlock.Application`, `BuildingBlock.Infrastructure`, `BuildingBlock.Api` and `BuildingBlock.Infrastructure.EntityFrameworkCore.SqlServer`. Those cases look for `PublicAPI.Shipped.txt` underneath the solution root and report missing directories.

An intermediate run that overlapped the focused test process timed out during area seeding in `LawyerPlatform.IntegrationTests.LegalAgreementAcceptanceSqlServerTests.PublicationAndAllFourBusinessPathsSerializeThroughCommitInBothOrders`. That test passed in the isolated full run.

## Production rollout

1. Back up the SQL database and private storage metadata. Review and apply the generated migration SQL as a controlled deployment. Keep runtime migration and seed switches disabled.
2. Run `dotnet LawyerPlatform.Api.dll --sync-permission-catalog`. Verify the 46 supported permission definitions and grant the two new permissions explicitly to designated reviewers.
3. Check migrated document counts and states, preserved profile statuses, and empty initial review history. Coordinate Admin and Lawyer Portal releases so reviewers can finish initial approval.
4. Smoke-test over encrypted transport with synthetic files. Exercise owner upload, downloads, a rejected-file correction, verify, history, explicit approval, legacy visibility, permission revocation and concurrent conflict recovery.

The Down migration drops review evidence. Prefer a forward fix after production reviews exist. Historical storage reconciliation, account deletion and retention remain separate work. Production rollout and external communications were outside this implementation.

## Changed files

`A` denotes an added file. `M` denotes a modified file.

```text
A  AVK_P2_2_005_API_GUIDE.md
A  AVK_P2_2_005_IMPLEMENTATION_REPORT.md
M  LAWYER_PLATFORM_SOURCE_OF_TRUTH.md
M  src/LawyerPlatform/LawyerPlatform.Api/Contracts/Lawyers/AdminLawyerRequests.cs
M  src/LawyerPlatform/LawyerPlatform.Api/Controllers/AdminLawyersController.cs
M  src/LawyerPlatform/LawyerPlatform.Api/Controllers/LawyerController.cs
A  src/LawyerPlatform/LawyerPlatform.Api/Middleware/PrivateLawyerDocumentResponseMiddleware.cs
M  src/LawyerPlatform/LawyerPlatform.Api/ProblemDetails/LawyerPlatformProblemDetailsMapper.cs
M  src/LawyerPlatform/LawyerPlatform.Api/Program.cs
A  src/LawyerPlatform/LawyerPlatform.Application/Abstractions/Lawyers/ILawyerDocumentVerificationHistoryReader.cs
M  src/LawyerPlatform/LawyerPlatform.Application/DependencyInjection.cs
M  src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLawyers/Common/AdminLawyerDecisionService.cs
A  src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLawyers/Common/LawyerDocumentReviewService.cs
A  src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLawyers/GetDocumentVerificationHistory/GetLawyerDocumentVerificationHistoryQuery.cs
M  src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLawyers/GetLawyerDetails/GetLawyerDetailsQuery.cs
A  src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLawyers/RejectDocument/RejectLawyerDocumentCommand.cs
A  src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLawyers/VerifyDocument/VerifyLawyerDocumentCommand.cs
M  src/LawyerPlatform/LawyerPlatform.Application/Features/Lawyers/Common/LawyerAggregateCompletionService.cs
A  src/LawyerPlatform/LawyerPlatform.Application/Features/Lawyers/Common/LawyerDocumentVerificationCalculator.cs
M  src/LawyerPlatform/LawyerPlatform.Application/Features/Lawyers/Common/LawyerResponses.cs
M  src/LawyerPlatform/LawyerPlatform.Application/Features/Lawyers/Common/RequiredDocumentAvailability.cs
M  src/LawyerPlatform/LawyerPlatform.Application/Features/Lawyers/Common/RowVersionCodec.cs
M  src/LawyerPlatform/LawyerPlatform.Application/Features/Lawyers/DeleteDocument/DeleteDocumentCommand.cs
M  src/LawyerPlatform/LawyerPlatform.Application/Features/Lawyers/GetOwnDocuments/GetOwnDocumentsQuery.cs
M  src/LawyerPlatform/LawyerPlatform.Application/Features/Lawyers/GetOwnProfile/GetOwnProfileQuery.cs
M  src/LawyerPlatform/LawyerPlatform.Application/Features/Lawyers/UpdateOwnProfile/UpdateOwnProfileCommand.cs
M  src/LawyerPlatform/LawyerPlatform.Application/Features/Lawyers/UploadDocument/UploadDocumentCommand.cs
M  src/LawyerPlatform/LawyerPlatform.Application/Security/PermissionCatalog.cs
M  src/LawyerPlatform/LawyerPlatform.Application/Security/Permissions.cs
M  src/LawyerPlatform/LawyerPlatform.Domain/Lawyers/LawyerDocument.cs
A  src/LawyerPlatform/LawyerPlatform.Domain/Lawyers/LawyerDocumentVerificationErrors.cs
A  src/LawyerPlatform/LawyerPlatform.Domain/Lawyers/LawyerDocumentVerificationHistory.cs
A  src/LawyerPlatform/LawyerPlatform.Domain/Lawyers/LawyerDocumentVerificationRules.cs
A  src/LawyerPlatform/LawyerPlatform.Domain/Lawyers/LawyerDocumentVerificationStatus.cs
M  src/LawyerPlatform/LawyerPlatform.Domain/Lawyers/LawyerProfile.cs
M  src/LawyerPlatform/LawyerPlatform.Domain/Resources/ErrorMessage.ar.resx
M  src/LawyerPlatform/LawyerPlatform.Domain/Resources/ErrorMessage.cs
M  src/LawyerPlatform/LawyerPlatform.Domain/Resources/ErrorMessage.resx
M  src/LawyerPlatform/LawyerPlatform.Infrastructure/DependencyInjection.cs
A  src/LawyerPlatform/LawyerPlatform.Infrastructure/Lawyers/LawyerDocumentVerificationHistoryReader.cs
M  src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/Configurations/LawyerDocumentConfiguration.cs
A  src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/Configurations/LawyerDocumentVerificationHistoryConfiguration.cs
M  src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/LawyerPlatformDatabaseObjectNames.cs
M  src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/LawyerPlatformDbContext.cs
M  src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/LawyerPlatformUniqueConstraintExceptionMapper.cs
A  src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/Migrations/20261210131843_AddLawyerDocumentVerification.Designer.cs
A  src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/Migrations/20261210131843_AddLawyerDocumentVerification.cs
M  src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/Migrations/LawyerPlatformDbContextModelSnapshot.cs
M  tests/LawyerPlatform.IntegrationTests/AdminConsultationRequestEndpointsTests.cs
M  tests/LawyerPlatform.IntegrationTests/AdminLegalSpecializationEndpointsTests.cs
M  tests/LawyerPlatform.IntegrationTests/AdminLocationEndpointsTests.cs
M  tests/LawyerPlatform.IntegrationTests/AdministrativeAccessSqlServerTests.cs
M  tests/LawyerPlatform.IntegrationTests/AdministrativeArchitectureTests.cs
M  tests/LawyerPlatform.IntegrationTests/BusinessExportApiTests.cs
M  tests/LawyerPlatform.IntegrationTests/BusinessExportSqlServerTests.cs
M  tests/LawyerPlatform.IntegrationTests/ClientAndGuestConsultationReadEndpointsTests.cs
M  tests/LawyerPlatform.IntegrationTests/ConsultationAvailabilityAndPriceSnapshotTests.cs
M  tests/LawyerPlatform.IntegrationTests/ConsultationRequestCreationEndpointsTests.cs
M  tests/LawyerPlatform.IntegrationTests/LawyerConsultationRequestEndpointsTests.cs
A  tests/LawyerPlatform.IntegrationTests/LawyerDocumentReviewAuthorizationTests.cs
A  tests/LawyerPlatform.IntegrationTests/LawyerDocumentVerificationSqlServerTests.cs
M  tests/LawyerPlatform.IntegrationTests/LawyerOnboardingLifecycleTests.cs
A  tests/LawyerPlatform.IntegrationTests/LegacyLawyerFixture.cs
M  tests/LawyerPlatform.IntegrationTests/LegalAgreementAcceptanceSqlServerTests.cs
M  tests/LawyerPlatform.IntegrationTests/LegalDocumentsArchitectureTests.cs
M  tests/LawyerPlatform.IntegrationTests/LegalDocumentsAuthorizationTests.cs
M  tests/LawyerPlatform.IntegrationTests/PhaseOneRemainingEndpointsTests.cs
M  tests/LawyerPlatform.UnitTests/Lawyers/LawyerConsultationSettingsTests.cs
A  tests/LawyerPlatform.UnitTests/Lawyers/LawyerDocumentVerificationTests.cs
M  tests/LawyerPlatform.UnitTests/Lawyers/LawyerProfileLifecycleTests.cs
M  tests/LawyerPlatform.UnitTests/Lawyers/RequiredDocumentAvailabilityTests.cs
M  tests/LawyerPlatform.UnitTests/Lawyers/UploadDocumentHandlerTests.cs
```
