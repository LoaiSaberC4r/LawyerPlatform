# AVK-P2.2-003 Legal Documents Management implementation report

## Scope and source

- Branch `codex/avk-p2.2-003-legal-documents-management`.
- Base `master` at `049f7ecfa0ce3be497486c0a6228cf7abdb639ad`, the merge commit for PR #23. The checkout matched the reviewed baseline and had a clean working tree.
- Implementation commit `24610c3aa664884cc87b5c56d31260f716536dd6`. Deployment and production data changes are outside this review.
- The Phase 2 roadmap file was absent from the checkout. The approved rules were added to `LAWYER_PLATFORM_SOURCE_OF_TRUTH.md`.

## Implementation

The feature manages Terms and Conditions, Privacy Policy, Lawyer Agreement, and Refund Policy as fixed document identities. Each draft has one bilingual version ID and a number allocated by its root. A type supports one live draft alongside one current publication. Draft creation supports blank content, default copying of the current or latest previously published version, and explicit copying of an eligible historical version. Every successful mutation advances the root revision and targeted version token. Only drafts are editable or soft-deletable. Deleted drafts keep their version numbers.

Publication requires meaningful sanitized Arabic and English content and titles, plus a change summary for versions numbered above 1. It updates the prior and new effective intervals at one UTC instant. The previous content and ID remain available in administrative history. A reason is required to deactivate the current Refund Policy. All other types are essential and support replacement through publication. Version IDs, bilingual content, and effective intervals provide the data needed by the separate agreement-acceptance feature.

The API adds eight administrative routes and two anonymous public routes, documented in the [API guide](AVK_P2_2_003_API_GUIDE.md). The existing catalog adds six definitions for a total of 43 active codes. API attributes and MediatR both enforce View and the action grant. Permission sync is idempotent and leaves existing assignments as configured. The module reuses the same SQL Server context, transactional command behavior, Result and ProblemDetails mapping, and administrative audit records. All public responses and administrative reads use projected SQL queries. Existing request contracts, registration and BuildingBlock keep their baseline behavior.

## SQL Server migration and concurrency

`20261209164234_AddLegalDocumentsManagement` adds `LegalDocuments` and `LegalDocumentVersions`. The four roots seed with stable GUIDs, a fixed UTC timestamp, zero counters, and null current pointers. The migration inserts zero versions. Both tables have SQL Server rowversions. A root has a monotonic version counter and a revision, so version-level mutations still force a parent concurrency check.

A unique root-type index, unique root/version-number index covering deleted drafts, and filtered unique live-draft index constrain the sequence and draft lifecycle. Both the current pointer and copy source use same-document composite foreign keys. SQL checks enforce supported types, counters, version numbers, complete publication and end metadata, matching publication and effective start timestamps, valid ending order and reason metadata, and soft deletion of unpublished rows only. Foreign keys use NO ACTION. Actor GUIDs are historical values without a cascading reference to an account.

A mutation uses one tracked context and one save for the business and audit rows. A no-op draft update still uses the supplied version token and changes it after the save. Known SQL Server uniqueness violations map to the module's stable conflicts. Other provider failures use the existing infrastructure handling. SQLite uses the existing rowversion emulation and an explicit provider-specific seed token for its test model.

## HTML and cache

Infrastructure pins `HtmlSanitizer` 11.0.88 under the MIT license. NuGet resolves AngleSharp 1.11.1 and AngleSharp.Css 1.6.0 for the .NET 10 build. The parser-backed allowlist limits tags, attribute names and values, and link schemes. It uses a standalone parser without an external-resource loader. Raw and normalized HTML are bounded at 100,000 UTF-16 code units per language, and the parser caps nesting at 80. The endpoint limit is 1,250,000 bytes. The allowed alignment representation is the `align` attribute. Relative links and inline CSS are stripped. Titles use plain text. Meaningful HTML is checked from parsed text, including a check for whitespace and invisible formatting.

The audit allowlist includes action, stable version identifiers, status, version number, actor metadata, correlation, source and replacement links where available, and change indicators. The document body, titles, summaries, and deactivation reason stay out of the audit payload. Legal routes use type-only unexpected exception logging and generic localized error text even in Development. EF sensitive data logging and HTTP body logging are disabled in the repository configuration. Captured test-host request logs contained the legal route events and no submitted HTML, markup or reason markers.

The public detail handler selects current metadata before consulting the cache. The key contains module schema prefix, type, version GUID, and normalized language. A miss reads only that published version's localized HTML. The 15-minute cache can overlap replacement without mixing metadata and content, and a new reader after commit selects the new pointer or gets 404. Invalidation runs after commit and remains useful for removing obsolete entries. When the cache provider fails, content comes from the selected version in the authoritative database. The public list runs a fresh SQL metadata query, and public HTTP responses vary by Accept-Language and use no-store. Arabic is the application fallback.

The solution-wide NuGet audit found no vulnerable packages in the configured sources. The upstream advisory list and the release listing were checked for the pinned version. [HtmlSanitizer release](https://github.com/mganss/HtmlSanitizer/releases/tag/v11.0.88) · [Maintainer advisories](https://github.com/mganss/HtmlSanitizer/security/advisories)

## Verification

SDK 10.0.302, .NET runtime 10.0.16, EF and EF CLI 10.0.10, SQL Server 2022 engine 16.00.4215 through the existing Testcontainers fixture and locally cached image. The SQL suite used isolated ephemeral databases.

```powershell
dotnet restore LawyerPlatform.sln
dotnet build LawyerPlatform.sln -c Release --no-restore
dotnet test LawyerPlatform.sln -c Release --no-build --logger trx
dotnet list LawyerPlatform.sln package --vulnerable --include-transitive
git diff --check
```

Build completed with zero warnings and errors. Verification totals are recorded below.

| Suite | Baseline passed / failed / skipped | Feature branch passed / failed / skipped | Feature branch test duration |
| --- | ---: | ---: | ---: |
| BuildingBlock | 317 / 6 / 0 | 317 / 6 / 0 | 28 s |
| LawyerPlatform unit | 367 / 1 / 0 | 398 / 1 / 0 | 14 s |
| LawyerPlatform integration | 147 / 0 / 0 | 156 / 0 / 0 | 2 min 18 s |
| Total | 831 / 7 / 0 | 871 / 7 / 0 | |

All 40 feature tests passed, including four real SQL Server integration tests. The TRX comparison found the same seven failure names and no new failures. The final Release build took 10 seconds. EF reported no pending model changes.

The baseline failures were all reproduced before the feature changes.

- `LawyerPlatform.UnitTests.Lawyers.LawyerProfileLifecycleTests.ApprovedProfile_AllowsPublicEditsButProtectsIdentityFields`
- `BuildingBlock.Tests.Phase1FoundationTests.Global_json_pins_a_stable_dotnet10_feature_band_to_patch_roll_forward`
- `BuildingBlock.Tests.Phase5PublicApiBaselineTests.Shipped_baseline_covers_exported_types_and_members` for Domain, Application, Infrastructure, Infrastructure.EntityFrameworkCore.SqlServer, and Api. The test could not locate `PublicAPI.Shipped.txt` at its expected root paths.

SQL verification covers fresh migration and upgrade from the PR #23 schema with an existing business row, unique and filtered indexes, same-document FKs, invalid-state checks, no cascade, and the soft-delete filter. Independent transactions race draft creation, edits, publication against publication, publication against update and delete, deactivation against replacement, and creation against a pending draft deletion. The tests check winner state, stable loser conflicts, non-reused numbering, the one-draft and one-current rules, and equal end/start timestamps. Audit-constraint, business-constraint, and pre-commit fault injection exercise rollback and suppression of cache invalidation. An invalidation fault plus an overlapping cache miss prove that new and overlapping readers return coherent IDs and HTML. The suite also checks cache outage, lookup failure, and deactivation after a warm read. The SQL error mapping test uses the provider exceptions emitted by both named unique indexes.

A warm history request for 10 of 64 synthetic versions took 24.9 ms in one local TestServer run with SQL Server. Each version stored 96,000 characters per language. The module used three SQL reads for root existence, count, and the bounded page. The query recorder confirmed that the list and history projections omitted both HTML columns and that history paging used OFFSET/FETCH. This is an observed development-fixture sample.

The failure injection represents a transaction failing before commit acknowledgment. A dropped connection after the database has durably committed was outside that simulation. SQL data was synthetic. The owner still needs to verify actual legal text and translations, deployment logging and proxy cache policies, and the final environment's permission assignments.

## Controlled deployment

Use a configured deployment connection to the intended SQL Server database. Back it up, verify baseline migration `20261207114147_AddAdministrativeAccessControl`, and inspect the generated forward SQL. The migration creates only the two feature tables and four fixed roots. The EF reverse script was generated and inspected. It drops the feature tables and their history. Preserve and back up legal records before considering a production reversal.

```powershell
$efOptions = @(
  '--project', 'src/LawyerPlatform/LawyerPlatform.Infrastructure',
  '--startup-project', 'src/LawyerPlatform/LawyerPlatform.Api',
  '--context', 'LawyerPlatformDbContext',
  '--configuration', 'Release'
)
dotnet ef migrations has-pending-model-changes @efOptions
dotnet ef migrations script 20261207114147_AddAdministrativeAccessControl 20261209164234_AddLegalDocumentsManagement @efOptions --output legal-documents-up.sql
dotnet ef database update 20261209164234_AddLegalDocumentsManagement @efOptions
```

The generated SQL and EF update are two ways to apply the migration. Use the reviewed deployment method for the target database. Deploy the backend with the existing startup migration/seeding setting. Run `dotnet LawyerPlatform.Api.dll --sync-permission-catalog` with the deployed configuration and confirm 43 supported definitions and the expected unchanged assignments. Grant the intended roles explicitly. Use HTTPS and verify If-Match preflight on the actual frontend origin, no-store response headers, localization, audit redaction, and a stale-token conflict. Publish only owner-approved content. The tests ran against local SQL Server and SQLite fixtures. TestServer covered field size limits, and the request-size attribute configures the transport limit. Host and proxy enforcement of that limit remains an environment smoke check.

## Files changed

- `AVK_P2_2_003_API_GUIDE.md`
- `AVK_P2_2_003_IMPLEMENTATION_REPORT.md`
- `Directory.Packages.props`
- `LAWYER_PLATFORM_SOURCE_OF_TRUTH.md`
- `src/LawyerPlatform/LawyerPlatform.Api/Contracts/LegalDocuments/LegalDocumentRequests.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/Controllers/AdminLegalDocumentsController.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/Controllers/PublicLegalDocumentsController.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/Middleware/LegalDocumentsResponseMiddleware.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/OpenApi/LegalDocumentsOpenApi.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/ProblemDetails/LawyerPlatformProblemDetailsMapper.cs`
- `src/LawyerPlatform/LawyerPlatform.Api/Program.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Abstractions/LegalDocuments/ILegalDocumentHtmlSanitizer.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Abstractions/LegalDocuments/ILegalDocumentPersistence.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLegalDocuments/AdminLegalDocumentCommands.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLegalDocuments/AdminLegalDocumentQueries.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLegalDocuments/AdminLegalDocumentRequests.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLegalDocuments/AdminLegalDocumentResponses.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/AdminLegalDocuments/LegalDocumentValidation.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Features/PublicLegalDocuments/PublicLegalDocumentQueries.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Security/PermissionCatalog.cs`
- `src/LawyerPlatform/LawyerPlatform.Application/Security/Permissions.cs`
- `src/LawyerPlatform/LawyerPlatform.Domain/LegalDocuments/LegalDocument.cs`
- `src/LawyerPlatform/LawyerPlatform.Domain/LegalDocuments/LegalDocumentErrors.cs`
- `src/LawyerPlatform/LawyerPlatform.Domain/LegalDocuments/LegalDocumentType.cs`
- `src/LawyerPlatform/LawyerPlatform.Domain/LegalDocuments/LegalDocumentVersion.cs`
- `src/LawyerPlatform/LawyerPlatform.Domain/Resources/ErrorMessage.ar.resx`
- `src/LawyerPlatform/LawyerPlatform.Domain/Resources/ErrorMessage.cs`
- `src/LawyerPlatform/LawyerPlatform.Domain/Resources/ErrorMessage.resx`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/DependencyInjection.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/LawyerPlatform.Infrastructure.csproj`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/LegalDocuments/LegalDocumentHtmlSanitizer.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/LegalDocuments/LegalDocumentReadStore.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/LegalDocuments/LegalDocumentWriteStore.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/Configurations/LegalDocumentConfiguration.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/LawyerPlatformDatabaseObjectNames.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/LawyerPlatformDbContext.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/LawyerPlatformUniqueConstraintExceptionMapper.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/Migrations/20261209164234_AddLegalDocumentsManagement.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/Migrations/20261209164234_AddLegalDocumentsManagement.Designer.cs`
- `src/LawyerPlatform/LawyerPlatform.Infrastructure/Persistence/Migrations/LawyerPlatformDbContextModelSnapshot.cs`
- `tests/LawyerPlatform.IntegrationTests/AdministrativeArchitectureTests.cs`
- `tests/LawyerPlatform.IntegrationTests/BusinessExportApiTests.cs`
- `tests/LawyerPlatform.IntegrationTests/LegalDocumentsApiTests.cs`
- `tests/LawyerPlatform.IntegrationTests/LegalDocumentsArchitectureTests.cs`
- `tests/LawyerPlatform.IntegrationTests/LegalDocumentsAuthorizationTests.cs`
- `tests/LawyerPlatform.IntegrationTests/LegalDocumentsSqlServerTests.cs`
- `tests/LawyerPlatform.UnitTests/LegalDocuments/LegalDocumentTests.cs`
