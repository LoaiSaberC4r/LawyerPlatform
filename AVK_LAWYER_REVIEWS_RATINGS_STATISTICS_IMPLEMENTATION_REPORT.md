# AVK-P2 verified Lawyer reviews and transactional statistics

[PR 29](https://github.com/LoaiSaberC4r/LawyerPlatform/pull/29) combines this module and [account lifecycle and deletion](AVK_P2_ACCOUNT_LIFECYCLE_IMPLEMENTATION_REPORT.md). At implementation time `master` was `6aa2c6e` and the prerequisite was still under review. Per request, this work builds directly on `7752e33` on `feature/account-lifecycle-deletion-refactoring`. The PR targets `master`. No merge, production migration, new package, frontend or BuildingBlock change is part of delivery.

## Implementation and privacy

- An active Client may review a Completed consultation belonging to their registered profile once, regardless of completion date. The server derives both profiles. Guest history counts toward bookings only. A deleted review still consumes the unique consultation key.
- Integer ratings from 1 through 5 publish immediately without text. Comments are optional plain text up to 1,000 characters and send the entire submission to PendingApproval. The owner can edit until, but excluding, creation plus three hours. New text removes the old contribution. A rejection or hide survives further edits until approved. Deletion remains available to the active owner at any age, including after an agreement update. Creation and editing require current agreements.
- Anonymous display is localized. Opt-in masking stores only a first name and optional last initial. Public and Lawyer reads expose six fields without a consultation link. General logs redact content. Revision snapshots retain private text for authorized history access. The general audit references the revision ID and the same correlation ID.
- The existing permission seeder synchronizes `Reviews.View`, `Reviews.Moderate` and `Reviews.ViewReviewerIdentity`. No role receives an automatic grant. A separate identity route requires both view and identity grants. Moderation requires both view and moderate. SuperAdmin keeps the established access path. Rejection and hiding require a reason. There is no content editing or manual statistics adjustment by administrators.
- Inactivity and suspension cannot authorize owner writes. Existing published reviews by inactive Clients still count. Inactive and suspended Lawyers are excluded from public results. Reactivation preserves timestamps and statistics. Consultation history blocks both deletion paths. The shared deletion transaction removes the statistics row for an eligible Lawyer.

## API changes

See the [API guide](AVK_LAWYER_REVIEWS_RATINGS_STATISTICS_API_GUIDE.md) for exact routes, request and response examples, transitions, filters and errors. All routes use `/api/v1`. No endpoints were removed.

| Area | Changes |
|---|---|
| Public | Extend Lawyer search and details. Add `GET /public/lawyers/{lawyerId}/reviews`. |
| Client | Add eligibility GET and review POST beneath `/client/consultation-requests/{consultationId}`. Add list and detail GET, PUT and DELETE under `/client/reviews`. Existing consultation reads include eligibility from a single batched lookup. |
| Lawyer | Add `GET /lawyer/reviews` and `GET /lawyer/reviews/statistics`. Extend `/lawyer/dashboard`. |
| Administration | Add list, details, statistics, paginated history and reviewer identity GETs under `/admin/reviews`. Add POST operations for approve, reject, hide, restore and reconsider. |
| Concurrency | Send the latest `rowVersion` for edits, deletion and moderation. Handle `Review.AlreadyExists`, `Review.EditWindowExpired` and `Review.ConcurrentModification` as conflicts. Refresh data before a new decision. |

## Database and concurrency

1. Drain older writers. Apply `20261231114203_AccountLifecycle` and `20261231154647_LawyerReviewsAndStatistics` in order. Run the permission seeder and confirm the mail worker is enabled. Take a backup first. Downgrading the second migration drops review content and history.
2. `LawyerReviews` uses restrictive foreign keys to the consultation and both profiles. An unfiltered unique consultation index includes deleted rows. A SQL Server composite FK targets a new unique `ConsultationRequests` index on ID, Lawyer and nullable Client. This prevents mismatched profile ownership while retaining Guest requests. A named soft-delete filter keeps deleted rows out of ordinary queries. `LawyerReviewHistory` is append-only through the context and references its review.
3. `LawyerStatistics` uses the profile key as its PK and restrictive FK. Profile creation initializes it. SQL checks protect the rating range, distribution, weighted sum, valid average range, booking bounds and nonnegative counts. The migration aggregates historical Approved and Completed records in sets, including Guests, without creating reviews or mail.
4. Mutations use the existing transaction pipeline. Owner writes lock the Client through the lifecycle store. A contribution change obtains `UPDLOCK, HOLDLOCK` on the Lawyer statistics key before applying its delta. Row versions on both tables reject stale changes. Failed writes roll back revisions, audit, outbox and counters. No partial retry or eventually consistent counter is used.
5. Confirmed means Approved plus Completed. Completed counts Completed only. Both status update commands use the same booking delta. Reviews affect only the rating distribution and sum. Public search joins precomputed values. Minimum rating compares authoritative inputs. Highest rated uses a 15-place average and count before the stable ID. Public details include distribution. No review cache was added and existing public queries use no application result cache.
6. Indexes support Lawyer/status/deletion, Client/date, moderation and history paging, plus the approved statistics sorts. Read projections use SQL filtering, ordering and pagination. No review collections load into search. The administrative summary uses a grouped SQL query.
7. `dbo.ReconcileLawyerStatistics` verifies a target or all Lawyers. It locks statistics before reading authoritative data and repairs only differences on explicit request. No HTTP entry point or recurring task exists. Full runs can temporarily block writes. Restrict execution to maintenance operators. [Invocation examples](AVK_LAWYER_REVIEWS_RATINGS_STATISTICS_API_GUIDE.md#deployment-and-reconciliation) include a dry run.

## Notifications

The existing bilingual completion email contains an invitation only for registered requests. The existing event ID prevents duplicate completion mail. `ReviewFirstPublished` uses a durable first-publication timestamp and a single key per review and Lawyer. `ReviewApproved`, `ReviewRejected` and `ReviewHidden` use a fresh immutable revision ID per decision. All use the existing outbox and receipt keys inside the business transaction. The worker delivers after commit and retries failures. The Lawyer message carries no reviewer details. Mail tests exercised rendered content and persistence without live SMTP.

## Verification

Both solution configurations built with zero warnings and errors. The EF model check reported no pending changes. Tests used disposable SQL Server Express databases through `LAWYERPLATFORM_SQLSERVER_TEST_CONNECTION_STRING`. Focused counts are subsets.

| Suite | Passed | Failed | Skipped |
|---|---:|---:|---:|
| Integration project | 208 | 0 | 0 |
| Combined lifecycle and review integration subset | 24 | 0 | 0 |
| Unit project | 472 | 1 | 0 |
| Focused account, review and notification units | 103 | 0 | 0 |

The one unit failure was `ApprovedProfile_AllowsPublicEditsButProtectsIdentityFields` at `LawyerProfileLifecycleTests.cs:113`. It was independently reproduced on clean `master` during the lifecycle task. The existing approved-name policy and test remain unchanged. An initial 24/25 integration pass identified the previous agreement command count. That check now covers both new protected actions and passed on rerun. See the lifecycle report for the earlier shared seed-fixture ordering issue.

```powershell
dotnet build LawyerPlatform.sln --no-restore -v:q
dotnet build LawyerPlatform.sln -c Release --no-restore -v:q
dotnet ef migrations has-pending-model-changes --project src/LawyerPlatform/LawyerPlatform.Infrastructure --startup-project src/LawyerPlatform/LawyerPlatform.Api --context LawyerPlatformDbContext --configuration Release --no-build
dotnet test tests/LawyerPlatform.IntegrationTests -c Release --no-restore
dotnet test tests/LawyerPlatform.IntegrationTests -c Release --no-build
dotnet test tests/LawyerPlatform.UnitTests -c Release --no-build
dotnet test tests/LawyerPlatform.UnitTests -c Release --no-build --filter "FullyQualifiedName~LawyerReviewTests|FullyQualifiedName~BilingualEmailNotificationFactoryTests|FullyQualifiedName~UserAccountTests|FullyQualifiedName~PasswordResetChallengeTests|FullyQualifiedName~PasswordResetSecurityTests|FullyQualifiedName~AdministrativeDomainTests"
dotnet test tests/LawyerPlatform.IntegrationTests --no-build --filter "FullyQualifiedName~LawyerReviewsSqlServerTests|FullyQualifiedName~AdministrativeArchitectureTests|FullyQualifiedName~OwnBusinessMutationsAreExplicitlyClassifiedAndTransactional|FullyQualifiedName~LifecycleConcurrencySqlServerTests|FullyQualifiedName~AccountLifecycleSqlServerTests|FullyQualifiedName~HardDeleteSqlServerTests"
```

The idempotent deployment script from `20261214132817_AddAboutUsManagement` through both new migrations was applied twice with `sqlcmd -I -b` against an isolated baseline created by EF. The history contained each migration once. The subsequent full check reported zero inconsistent rows. A separate attempt to generate a database entirely from the historical SQL script encountered an older `CredentialVersionAtCreation` batch error. Use EF migrations for a fresh baseline. The combined incremental script did not encounter that issue. Existing checked-in credential settings require deployment overrides and rotation of any live secrets.

## Created and modified files

Paths below cover the review changes relative to the lifecycle commit. The [lifecycle report](AVK_P2_ACCOUNT_LIFECYCLE_IMPLEMENTATION_REPORT.md) lists the prerequisite changes. EF Core SQL Server persistence is part of Infrastructure in this repository.

### Domain

- `src/LawyerPlatform/LawyerPlatform.Domain/Lawyers/LawyerProfile.cs`
- `src/LawyerPlatform/LawyerPlatform.Domain/Resources/ErrorMessage.ar.resx`
- `src/LawyerPlatform/LawyerPlatform.Domain/Resources/ErrorMessage.cs`
- `src/LawyerPlatform/LawyerPlatform.Domain/Resources/ErrorMessage.resx`
- `src/LawyerPlatform/LawyerPlatform.Domain/Reviews/LawyerReview.cs`
- `src/LawyerPlatform/LawyerPlatform.Domain/Reviews/LawyerReviewHistory.cs`
- `src/LawyerPlatform/LawyerPlatform.Domain/Reviews/LawyerStatistics.cs`
- `src/LawyerPlatform/LawyerPlatform.Domain/Reviews/ReviewErrors.cs`

### Application

- `src/LawyerPlatform/LawyerPlatform.Application/DependencyInjection.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/ConsultationRequests/Admin/UpdateStatus/UpdateAdminConsultationStatusCommand.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/ConsultationRequests/Client/GetRequest/GetClientConsultationRequestQuery.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/ConsultationRequests/Client/GetRequests/GetClientConsultationRequestsQuery.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/ConsultationRequests/Lawyer/UpdateStatus/UpdateLawyerConsultationStatusCommand.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Dashboards/RequestDashboardResponse.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Lawyers/Dashboard/GetLawyerDashboardQuery.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/PublicLawyers/Common/PublicLawyerSpecifications.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/PublicLawyers/SearchLawyers/SearchLawyersQuery.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Reviews/Admin/AdminReviewQueries.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Reviews/Common/ReviewContracts.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Reviews/Common/ReviewMutations.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Reviews/Common/ReviewQueries.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/Reviews/Common/ReviewStatisticsService.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Notifications/Email/BilingualEmailNotificationFactory.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Notifications/Email/EmailNotificationCoordinator.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Notifications/Email/EmailNotificationModels.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Notifications/Email/EmailNotificationType.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Security/PermissionCatalog.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Security/Permissions.cs`

### Infrastructure

- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Administration/HardDeleteStore.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/DependencyInjection.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Reviews/ReviewStore.cs`

### Infrastructure.EntityFrameworkCore.SqlServer

- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/Configurations/ConsultationRequestConfiguration.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/Configurations/ReviewConfigurations.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/LawyerPlatformDbContext.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/Migrations/20261231154647_LawyerReviewsAndStatistics.Designer.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/Migrations/20261231154647_LawyerReviewsAndStatistics.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/Migrations/LawyerPlatformDbContextModelSnapshot.cs`

### API

- `src/LawyerPlatform/LawyerPlatform.Api/Controllers/AdminReviewsController.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/Controllers/ClientReviewsController.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/Controllers/LawyerReviewsController.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/Controllers/PublicLawyersController.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/OpenApi/AdministrationOperationFilter.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/Program.cs`

### Tests

- `tests/LawyerPlatform.IntegrationTests/AboutUsApiTests.cs`
- `tests/LawyerPlatform.IntegrationTests/AdministrativeArchitectureTests.cs`
- `tests/LawyerPlatform.IntegrationTests/BusinessExportApiTests.cs`
- `tests/LawyerPlatform.IntegrationTests/HardDeleteSqlServerTests.cs`
- `tests/LawyerPlatform.IntegrationTests/LawyerDocumentReviewAuthorizationTests.cs`
- `tests/LawyerPlatform.IntegrationTests/LawyerReviewsSqlServerTests.cs`
- `tests/LawyerPlatform.IntegrationTests/LegalAgreementAcceptanceApiTests.cs`
- `tests/LawyerPlatform.IntegrationTests/LegalDocumentsArchitectureTests.cs`
- `tests/LawyerPlatform.IntegrationTests/LegalDocumentsAuthorizationTests.cs`
- `tests/LawyerPlatform.IntegrationTests/SocialMediaApiTests.cs`
- `tests/LawyerPlatform.UnitTests/Notifications/BilingualEmailNotificationFactoryTests.cs`
- `tests/LawyerPlatform.UnitTests/Reviews/LawyerReviewTests.cs`

### Documentation

- `AVK_LAWYER_REVIEWS_RATINGS_STATISTICS_API_GUIDE.md`
- `AVK_LAWYER_REVIEWS_RATINGS_STATISTICS_IMPLEMENTATION_REPORT.md`
- `AVK_P2_ACCOUNT_LIFECYCLE_API_GUIDE.md`
- `AVK_P2_ACCOUNT_LIFECYCLE_IMPLEMENTATION_REPORT.md`
- `LAWYER_PLATFORM_SOURCE_OF_TRUTH.md`
