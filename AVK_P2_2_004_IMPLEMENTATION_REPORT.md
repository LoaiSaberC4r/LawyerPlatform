# AVK-P2.2-004 Digital Agreement Acceptance Implementation Report

## Source and scope

The implementation branch is `codex/avk-p2.2-004-digital-agreement-acceptance`. Implementation commit `734da2b071a4c2231131e3f6a911af29d06d53c0` includes the API guide and Source of Truth update. This report is its documentation follow-up. Local and fetched `master` matched the reviewed merge of PR #24, `d4c2cee006b6d21d3e76531a081b001688fb7177`. The handover roadmap is absent from the checkout. The supplied final implementation specification and checked-in Source of Truth govern this feature.

The [API guide](AVK_P2_2_004_API_GUIDE.md) lists all six new routes, three extended request bodies, eleven guarded mutations, response shapes, permissions and localized error codes. The [Source of Truth](LAWYER_PLATFORM_SOURCE_OF_TRUTH.md) records the approved behavior.

## Evidence, authorization and transactions

- `LegalAgreementAcceptance` is an independent `Entity<Guid>` with an append store. Its private setters and factory validate owner exclusivity, allowed actor/source pairs, language, exact version, UTC time and correlation format. Every operation uses one time and correlation. Evidence stores the server trace span ID when available and a generated operation ID otherwise. Evidence contains no caller-provided correlation header, IP address, User-Agent or copies of legal content.
- The DbContext rejects tracked updates and deletes through both `SaveChanges` paths. The table uses three non-cascading FKs, filtered owner/version uniqueness, canonical language and correlation checks, and account-history and version indexes. Append-only rows have no update token or mutable audit fields. The application and migration add no inferred history. The FKs and database checks preserve evidence and known owner/version relationships. Application validation and transactions establish actual role, Guest origin and publication eligibility. Privileged direct SQL is outside that boundary.
- Status uses a single metadata/evidence projection. History uses an owner-scoped count and ordered page. They join version and root metadata, omit legal HTML, and use the existing account and soft-delete filters. Personal routes use a combined Client/Lawyer policy and live account and credential checks. Admin routes and MediatR queries require both view grants. The fixed catalog now has 44 supported codes and the existing synchronization process handles the new code independently of grants.
- The eleven mutations register typed MediatR behavior inside the existing transaction behavior. It verifies the command's expected role and current evidence before handler side effects. Registration, Guest submission and re-acceptance use the same guarded current-version check. Registration stages account, profile, evidence and welcome outbox entries together. Guest stages evidence and notifications only after the winning request insert. The request and final save share the outer transaction. Retries for re-acceptance leave original evidence intact.
- SQL Server takes transaction-owned `sp_getapplock` Shared locks on `Avokatoo:LegalDocumentPublication:<type>` in ascending type order before selecting authoritative publications. Publication and deactivation take an Exclusive lock on the same resource before loading the target. Re-acceptance takes a per-account Exclusive `Avokatoo:LegalAgreementAccount:<account-id>` lock after the document locks, then rereads existing evidence. Different accounts can accept concurrently. Locks belong to the same EF transaction and connection and release on transaction completion. The guard allows a 10-second lock wait per resource and a 15-second SQL command timeout. The `public` database principal coordinates the lock namespace. The database principal running the application needs execution access to SQL Server's system application-lock procedure.
- SQLite fixture writes run inside immediate database transactions. Multi-instance lock behavior was exercised with SQL Server scopes and separate connections. The existing 003 SQL test barriers for two pointer writers now pause the first writer; the second can proceed only after the release. The tests retain their original winner, conflict, audit and cache assertions.
- There are no external file or email effects before a compliance refusal. Existing file mutations execute after the guard and retain their existing cleanup strategy. A SQL transaction cannot roll back effects in external file storage. Outbox entries share the database transaction. The commit-fault tests inject failure before durable commit. A lost acknowledgment after durable commit can leave the write committed.

## Migration

`20261210105758_AddLegalAgreementAcceptances` adds only the evidence table and its constraints and indexes. EF generated the designer and updated the model snapshot. `dotnet ef migrations has-pending-model-changes` reported no pending changes. The forward script creates the evidence table, four indexes and its migration history row. The reverse script drops the evidence table and removes its migration history row. Keep both available for release review and preserve recorded evidence during any rollback.

SQL Server 2022 tests exercise fresh migration and upgrade from `20261209164234_AddLegalDocumentsManagement` with existing accounts, profiles, consultations, current publications, outbox rows and RBAC data. The upgrade test asserts zero synthetic evidence and rejects invalid evidence rows, duplicates and a cascading request deletion.

## Verification

The baseline run used .NET SDK 10.0.302. It passed 871 of 878 tests. These seven failures predate this feature and were reproduced by name.

| Test | Baseline result |
|---|---|
| `BuildingBlock.Tests.Phase5PublicApiBaselineTests.Shipped_baseline_covers_exported_types_and_members` for Domain, Application, Infrastructure, Api and Infrastructure.EntityFrameworkCore.SqlServer | Five missing `PublicAPI.Shipped.txt` paths |
| `BuildingBlock.Tests.Phase1FoundationTests.Global_json_pins_a_stable_dotnet10_feature_band_to_patch_roll_forward` | The tracked `global.json` uses `latestFeature` and the test expects `latestPatch`. |
| `LawyerPlatform.UnitTests.Lawyers.LawyerProfileLifecycleTests.ApprovedProfile_AllowsPublicEditsButProtectsIdentityFields` | Assertion failure at line 113 |

The baseline restore promotes NU1903 to an error for the existing transitive `Microsoft.Bcl.Cryptography` 10.0.2 advisory. Verification used the command-line `WarningsNotAsErrors` override for NU1903 so the advisory stayed visible. Package versions and warning policy in the checkout were preserved. The vulnerability scan confirmed the advisory. [GHSA-jhxf-6qff-p2jg](https://github.com/advisories/GHSA-jhxf-6qff-p2jg)

```powershell
dotnet restore LawyerPlatform.sln -p:WarningsNotAsErrors=NU1903
dotnet build LawyerPlatform.sln -c Release --no-restore -p:WarningsNotAsErrors=NU1903
dotnet test LawyerPlatform.sln -c Release --no-build --logger 'trx;LogFileName=avk004-final.trx'
dotnet list LawyerPlatform.sln package --vulnerable --include-transitive --no-restore
git diff --check d4c2cee006b6d21d3e76531a081b001688fb7177 HEAD
git diff --name-only d4c2cee006b6d21d3e76531a081b001688fb7177 HEAD -- src/BuildingBlock
```

EF CLI 10.0.10 ran `migrations has-pending-model-changes` and generated scripts in both directions with `migrations script <from> <to>`, using `LawyerPlatform.Infrastructure` as the project and `LawyerPlatform.Api` as the startup project. The migration script generation and model check used a design-only local connection string. Data tests used disposable SQL Server 2022 databases on engine 16.00.4215 and the existing SQLite fixture.

The Release build succeeded. The final run passed 883 of 890 tests and reproduced the same seven baseline failures by exact test name. All 164 integration tests passed, including the eight new acceptance integration tests. The four new domain test cases passed. No tests were skipped.

| Suite | Baseline | Final |
|---|---:|---:|
| BuildingBlock | 317 / 323 | 317 / 323 |
| LawyerPlatform unit tests | 398 / 399 | 402 / 403 |
| LawyerPlatform integration tests | 156 / 156 | 164 / 164 |

The verification covers publication synchronization through commit for all four business paths in both orders, identical retries and separate-account concurrency. It also covers the real SQL Guest reference collision, exhaustion, final evidence-save and pre-commit failures, database constraints and live permission revocation. The upgrade and collision tests used MARS enabled, which disables EF's automatic savepoints. The failed reference insert is isolated before evidence or outbox staging, and the provider kept the outer transaction committable for the next candidate. Any final save or commit failure rolls back the full operation. The core concurrency test used the fixture's default MARS setting. SQLite verified HTTP status and metadata, append-only persistence, API schema and both grants at the MediatR boundary.

The final run measured 4.5–17.9 ms inside the contender's guard after starting each of eight controlled two-request scenarios. The completed cases took 37–523 ms per pair including assertions. A deliberately blocked publication lock returned after 10.7 seconds of wall time and the test verified cancellation and lock release. These figures characterize the disposable test environment with small concurrent groups. Production contention and throughput remain release checks. A large upload or slow handler can extend the time a publisher waits because the guard intentionally holds through commit.

The integration suite classifies all eleven protected routes and transactional commands. The SQL Server race exercises the Client profile mutation as the representative protected handler. The release smoke test should cover the eleven guarded writes with actual frontend forms and environment configuration.

## Changed files

- **API.** `Contracts/Auth/RegisterAccountRequest.cs`, `Contracts/Consultations/ConsultationRequestCreationRequests.cs`, `Contracts/LegalDocuments/LegalAgreementAcceptanceRequests.cs`. Controllers `AuthController`, `PublicConsultationRequestsController`, `MyLegalAgreementsController`, `ClientController`, `ClientConsultationRequestsController`, `LawyerController`, `LawyerConsultationRequestsController`, `AdminLawyersController`, `AdminClientsController`, and `AdminConsultationRequestsController`. Also `Middleware/LegalDocumentsResponseMiddleware.cs`, `OpenApi/LegalAgreementOpenApi.cs`, `ProblemDetails/LawyerPlatformProblemDetailsMapper.cs` and `Program.cs`.
- **Application.** `Abstractions/LegalDocuments/ILegalAgreementAcceptanceStore.cs`, `Behaviors/LegalAgreementAcceptanceBehavior.cs`, `Features/LegalAgreementAcceptances/{AdminLegalAgreementQueries,LegalAgreementAcceptanceService,LegalAgreementModels,PersonalLegalAgreementRequests}.cs`, `Features/AdminLegalDocuments/AdminLegalDocumentCommands.cs`, `Features/Auth/RegisterClient/RegisterClientCommand{,Handler,Validator}.cs`, `Features/Auth/RegisterLawyer/RegisterLawyerCommand{,Handler,Validator}.cs`, `Features/ConsultationRequests/CreateGuest/CreateGuestConsultationRequestCommand.cs`, `Features/ConsultationRequests/Create/ConsultationRequestCreationService.cs`, `DependencyInjection.cs`, `Security/PermissionCatalog.cs` and `Security/Permissions.cs`. The eleven command declarations correspond to the API guide's guarded write table.
- **Domain.** `LegalDocuments/LegalAgreementAcceptance.cs`, `LegalDocuments/LegalAgreementAcceptanceErrors.cs`, `Resources/ErrorMessage.cs`, `Resources/ErrorMessage.resx` and `Resources/ErrorMessage.ar.resx`.
- **Infrastructure.** `DependencyInjection.cs`, `LegalDocuments/LegalAgreementAcceptanceStore.cs`, `LegalDocuments/LegalAgreementPublicationGuard.cs`, `LegalDocuments/LegalDocumentReadStore.cs`, `Persistence/Configurations/LegalAgreementAcceptanceConfiguration.cs`, `Persistence/LawyerPlatformDbContext.cs`, `Persistence/LawyerPlatformDatabaseObjectNames.cs`, `Persistence/LawyerPlatformUniqueConstraintExceptionMapper.cs`, the additive migration and its designer and `Persistence/Migrations/LawyerPlatformDbContextModelSnapshot.cs`.
- **Tests.** Added `AgreementTestData.cs`, `LegalAgreementAcceptanceApiTests.cs`, `LegalAgreementAcceptanceSqlServerTests.cs` and `LegalAgreementAcceptanceTests.cs`. Updated `CustomWebApplicationFactory.cs`, `AdminConsultationRequestEndpointsTests.cs`, `AdminLegalSpecializationEndpointsTests.cs`, `AdminLocationEndpointsTests.cs`, `AdministrativeArchitectureTests.cs`, `AuthenticationEndpointsTests.cs`, `BusinessExportApiTests.cs`, `ClientAndGuestConsultationReadEndpointsTests.cs`, `ConsultationAvailabilityAndPriceSnapshotTests.cs`, `ConsultationRequestCreationEndpointsTests.cs`, `ContactInquiryEndpointsTests.cs`, `LawyerConsultationRequestEndpointsTests.cs`, `LawyerConsultationSettingsEndpointsTests.cs`, `LawyerOnboardingLifecycleTests.cs`, `LawyerSpecializationRulesTests.cs`, `LegalDocumentsApiTests.cs`, `LegalDocumentsArchitectureTests.cs`, `LegalDocumentsAuthorizationTests.cs`, `LegalDocumentsSqlServerTests.cs`, `PasswordResetEndpointsTests.cs`, `PhaseOneRemainingEndpointsTests.cs`, `Auth/ValidatorTests.cs` and `Validation/EgyptianMobileNumberValidationTests.cs`.
- **Documentation.** `LAWYER_PLATFORM_SOURCE_OF_TRUTH.md`, `AVK_P2_2_004_API_GUIDE.md` and this report. The branch diff contains no changes to BuildingBlock, package declarations or deployment configuration.

## Release checklist

1. Review and approve the current bilingual Terms and Conditions, Privacy Policy and Lawyer Agreement, their translations, frontend checkbox wording and evidence retention. Publish the approved text and confirm both language variants in the target environment.
2. Back up the target database and review the migration scripts. Confirm the prior RBAC and legal-document migrations and apply only missing migrations through the controlled deployment process. Keep startup migration and seeding switches disabled in production.
3. Synchronize the catalog with `dotnet LawyerPlatform.Api.dll --sync-permission-catalog`. Verify the 44 supported codes and grant `AgreementAcceptances.View` explicitly to intended roles in addition to the corresponding module View permissions.
4. Activate the backend and compatible frontend together. Check HTTPS, IIS, CORS, SQL lock permissions and wait times, localization and no-store headers. Smoke-test the three changed flows, legacy login and tracking, pending-only acceptance, old-token enforcement and admin evidence access.
5. Preserve acceptance records and coordinate API compatibility during rollback. Release and retention approval belong to the owner.
