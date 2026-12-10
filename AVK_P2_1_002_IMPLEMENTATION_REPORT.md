# AVK-P2.1-002 implementation report

## Scope and status

Implemented on `codex/avk-p2.1-002-business-data-export`, based on the fetched `origin/master` at `f9697b55765ef4a29536d17aa84ac005887fb93b`. The backend produces independent XLSX and CSV files in Arabic and English. The 73 ordered columns and 46 filter dimensions are listed in the [API guide](AVK_P2_1_002_API_GUIDE.md).

| Route | Columns | Filter dimensions | Required grants for Admin |
| --- | ---: | ---: | --- |
| `GET /api/v1/admin/lawyers/export` | 30 | 19 | `Lawyers.View` and `Lawyers.Export` |
| `GET /api/v1/admin/clients/export` | 17 | 9 | `Clients.View` and `Clients.Export` |
| `GET /api/v1/admin/consultation-requests/export` | 26 | 18 | `Consultations.View` and `Consultations.Export` |

## Architecture and behavior

The versioned controllers bind typed query filters, enforce both permissions, and return the attachment or an existing ProblemDetails result. The Application authorization behavior checks both grants when called through MediatR. It retains the existing single-permission contract. SuperAdmin uses the supported-catalog bypass and must have an eligible session. Admin grants can come from separate active roles.

The Application handler acquires a per-instance permit, validates reference selections, materializes a bounded report, and generates an in-memory attachment. It then checks authorization in a fresh DI scope so the normal request-scoped permission and authentication state reuse cannot authorize release with stale records. The existing write unit of work saves one audit entry in that isolated scope before returning bytes. Direct MediatR calls can retain unrelated tracked changes without committing them through export. A failed write, failed generation, rejected filter, excess record count, or revoked permission or session prevents release. Cancellation is observed during reads, during row generation, immediately before and after the synchronous XLSX save, and again before returning.

The shared typed column schemas drive both writers. XLSX has Summary and Data sheets with localized headers, filters, styling and typed cells. CSV has data only with RFC 4180-style quoting, a UTF-8 BOM, CRLF record endings, and an apostrophe safety prefix for formula-like text. Both writers represent missing values as blank. Excel's numeric type has roughly 15 significant digits. Use CSV to retain exact cents when prices exceed Excel's numeric precision.

The report defaults to English when the existing localization pipeline has not negotiated a supported locale. User-entered names, addresses and biographies retain their original text. Summary totals and averages are derived from the exported rows. The consultation report uses current linked identity and location values, stored guest contacts and request prices, and UTC event times. The privacy interpretation preserves historical requests with their original source when linked profiles are deleted and omits the inaccessible identity and office values.

ClosedXML 0.105.1 uses the MIT license and the package restored and built with the .NET 10 solution. The Infrastructure writer follows the in-memory workbook pattern from CustomerSurvey. [ClosedXML package](https://www.nuget.org/packages/ClosedXML/0.105.1) · [CustomerSurvey Excel reference](https://github.com/NileTronixRepositories/CustomerSurvey/blob/75d0600b3bba90db00cf4d14e0b632d60bd6c682/CustomerSurvey.infrastructure/Reports/BranchTemplateExcelReportService.cs)

## SQL strategy

Each report has one tagged, non-tracking business-data query with projected columns, SQL-side filters and a `MaxRecords + 1` limit after filtering. Stable sort order uses the profile registration or request creation timestamp descending and the internal ID ascending. Lawyer and client counts use FK-correlated SQL aggregates, with SQL distinct lawyer counting for clients. A bounded lawyer projection includes ordered specialization names in the same SQL statement. History timestamps use ordered scalar subqueries. The consultation identity joins are left joins against the globally filtered profile queries. Reference validation uses a bounded number of lookups per request, independent of the number of matching rows.

Lawyer completeness follows the existing admin list's calculator inputs. It checks professional fields, the active office hierarchy and address, an assigned active specialization, and the configured non-deleted document types. It uses document-record presence without accessing file storage. SQL uses binary comparison, a byte-length check, and ordinal case equivalents generated from .NET. This avoids SQL collation rules around accents, insensitive comparisons and trailing-space padding. Tests include Unicode whitespace, supplementary-plane case matching, and the no-policy case. Office selection uses the lowest active primary office ID and emits a count-only diagnostic if multiple candidates exist.

The query uses the deployment database's normal read isolation. Summaries share the materialized data. There is no transaction across database reads and file generation. The feature adds no schema changes or indexes. Actual plans on the isolated SQL Server dataset show the row bound and use the existing lawyer/status and client/creation request indexes for aggregates. The consultation plan uses the unique reference index and the history request/time index. Review plans using deployment-scale distributions before tuning indexes.

## Audit and request privacy

The persisted action is the report permission code. The audit includes actor ID, administrative role, UTC time, correlation ID, a generated operation GUID, report, format, locale, row and byte counts, and applied dimension names. Filter values, reference numbers, record IDs and spreadsheet contents are excluded. The record documents authorized file generation and release. It cannot establish that the browser received the file.

The API preserves parsed query parameters for binding, strips the raw export query before downstream app request logging, clears URL tags on the application activity, and supplies `Cache-Control: no-store, private` even on export errors. The original implementation rejected plain HTTP outside Development. The owner subsequently removed that restriction in PR #25. The export routes now support HTTP and HTTPS in every environment and proceed directly through the existing authenticated export pipeline. Application diagnostics use static query tags and low-cardinality report, format and outcome labels. Existing app settings suppress framework request-start logs at Information. Export filters can contain personal data. Before traffic is enabled, verify Kestrel/IIS access logs, reverse-proxy logs, ingress analytics and APM at request start, and confirm that URL query strings and request or response bodies are excluded for these paths. Also verify production transport encryption and allowed-origin header exposure at the ingress.

## Configuration and deployment

| Configuration | Default | Valid range |
| --- | ---: | ---: |
| `BusinessExport__MaxRecords` | 10,000 | 1–10,000 |
| `BusinessExport__MaxConcurrentExports` | 1 | 1–2 per instance |

Run the existing dedicated catalog synchronization against the controlled target environment after the RBAC schema has been deployed. AVK-P2.1-002 needs no EF migration. The command synchronizes 37 active permissions and preserves existing role grants. Provision the export permissions explicitly through role management and verify a user with only View and a user with both grants.

```powershell
$apiProject = 'src/LawyerPlatform/LawyerPlatform.Api'
dotnet run --project $apiProject --configuration Release --no-build --no-launch-profile -- --sync-permission-catalog
```

Keep generation concurrency at 1 for initial rollout. Start with 5,000 rows if a worker has a tight memory budget, then measure the application working set under representative traffic before raising the limit. Validate the ingress time budget for synchronous workbook generation. Keep the existing startup migration and seeding switches under the current deployment procedure.

## Verification

SDK used for verification was .NET 10.0.302. Integration tests ran against SQL Server 2022 in Docker using the test fixture, with a separate database for the exports, and a SQLite translation smoke test.

```powershell
dotnet test LawyerPlatform.sln --verbosity quiet --logger 'trx;LogFileName=avk-export-baseline.trx'
dotnet restore LawyerPlatform.sln --verbosity minimal
dotnet build LawyerPlatform.sln -c Release --no-restore --verbosity quiet
dotnet test LawyerPlatform.sln -c Release --no-build --no-restore --verbosity quiet --logger 'trx;LogFileName=avk-export-verification.trx'
dotnet test tests/LawyerPlatform.IntegrationTests/LawyerPlatform.IntegrationTests.csproj --no-restore --filter 'FullyQualifiedName~BusinessExport|FullyQualifiedName~AdministrativeArchitectureTests' --verbosity quiet --logger 'trx;LogFileName=avk-export-feature-final.trx'
dotnet test tests/LawyerPlatform.IntegrationTests/LawyerPlatform.IntegrationTests.csproj --no-restore --filter 'FullyQualifiedName~BusinessExportSqlServerTests' --verbosity quiet --logger 'trx;LogFileName=avk-export-filter-matrix.trx'
dotnet package list --project LawyerPlatform.sln --vulnerable --include-transitive --no-restore
dotnet ef migrations has-pending-model-changes --project src/LawyerPlatform/LawyerPlatform.Infrastructure --startup-project src/LawyerPlatform/LawyerPlatform.Api --configuration Release --no-build
git diff --check
```

### Release build and regression suite

The Release solution build completed with 0 warnings and 0 errors. The Release solution test run passed 831 of 838 tests. The seven failures also failed on the original baseline. All 28 added test cases passed.

| Project | Passed | Failed | Total |
| --- | ---: | ---: | ---: |
| BuildingBlock.Tests | 317 | 6 | 323 |
| LawyerPlatform.UnitTests | 367 | 1 | 368 |
| LawyerPlatform.IntegrationTests | 147 | 0 | 147 |

### Feature, architecture and SQL verification

- The focused integration run passed 11 of 11 tests. Coverage includes all three route permission matrices, separate-role grants, rejected plain HTTP in Production, permission discovery and role assignment, direct MediatR calls, audit persistence and isolation, and revocation during generation. Failure tests cover generation, audit, limit, backpressure and cancellation.
- The SQL Server filter-matrix run passed 2 of 2 tests after adding independent checks for all 46 dimensions alongside combined requests. It verifies UTC boundaries, stable ordering, document-comparison parity, retention and suppression of deleted related data, status history, and one bounded business-data command per report. The tests inspect actual execution plans. A separate SQLite smoke test passed in the focused run.
- Workbook and CSV tests verify exact bilingual schemas, actual parse or workbook reopen, header-only results, typed values, text safety, and timing metrics and summary values.

### Dependencies and model

- Package restore succeeded. The CLI vulnerability check reported no known vulnerable packages in any of the 12 solution projects from the configured sources.
- EF reported no changes since the last migration. The branch's whitespace check passed.

### Baseline failures

The unmodified baseline returned 802 passed and 8 failed out of 810. The baseline failing cases were:

- `BuildingBlock.Tests.Phase5PublicApiBaselineTests.Shipped_baseline_covers_exported_types_and_members` for Domain, Application, Infrastructure, Api, and Infrastructure.EntityFrameworkCore.SqlServer. Each resolved `PublicAPI.Shipped.txt` at a path directly under the repository root and threw `DirectoryNotFoundException`.
- `BuildingBlock.Tests.Phase1FoundationTests.Global_json_pins_a_stable_dotnet10_feature_band_to_patch_roll_forward`. Expected `latestPatch`, found `latestFeature`.
- `LawyerPlatform.UnitTests.Lawyers.LawyerProfileLifecycleTests.ApprovedProfile_AllowsPublicEditsButProtectsIdentityFields`. A pre-existing assertion expected the edit to succeed.
- `LawyerPlatform.IntegrationTests.SqlServerIdentityPersistenceTests.MigratedSqlServerReceivesTheCompleteIdempotentEgyptHierarchy`. Expected 27 governorates and found 29 in the shared baseline fixture.

The first seven cases failed again in the branch's Release verification. The hierarchy test passed in that run.

### Capacity measurement

The synthetic maximum-size test generates 10,000 Arabic lawyer rows, 30 columns and a distinct biography of 4,000 characters per row. It measures generation after data materialization on a Windows test host with 16 logical processors, an Intel Xeon E5-2630 v3 and about 16 GB of RAM. Process peak working set includes the test runner and input rows. The CSV peak is cumulative when measured after XLSX in the same process.

| Format | Generation time | Attachment bytes | Process peak working set |
| --- | ---: | ---: | ---: |
| XLSX | 10.40 s | 1,610,118 | 394,436,608 bytes |
| CSV | 0.52 s | 73,770,226 | 555,536,384 bytes |

Peak before writing was 181,350,400 bytes. The cumulative peak exceeded 512 MiB in this run. Synthetic worksheet timings exclude database reads, HTTP transfer, and concurrent application traffic. The request-level concurrency test held one export open, observed 429 for the overlapping request, and verified that a later request could acquire the permit.

### Outstanding acceptance

Target catalog synchronization, production ingress transport and request-log verification, and production load and response-time checks remain deployment acceptance steps. The repository contains the updated project source of truth and Phase 2.1 administration notes. The externally supplied `AVOKATOO_PHASE_2_BACKEND_ROADMAP(1).md` was absent from the checkout. Update its export scope and implementation status to include Consultation Requests.

## Files changed

Paths under each component are relative to `src/LawyerPlatform/<component>` unless specified.

| File | Change |
| --- | --- |
| `Directory.Packages.props` | Pins ClosedXML centrally. |
| `LAWYER_PLATFORM_SOURCE_OF_TRUTH.md` | Records the owner-approved Phase 2.1 feature scope. |
| `PHASE_2_1_ADMINISTRATION_AND_SECURITY.md` | Adds the catalog entries and links the export deployment materials. |
| `AVK_P2_1_002_API_GUIDE.md` | Defines query parameters, binary response handling and fixed schemas. |
| `AVK_P2_1_002_IMPLEMENTATION_REPORT.md` | Records architecture, deployment and verification evidence. |
| API `Configuration/CorsServiceCollectionExtensions.cs` | Exposes file attachment headers through existing CORS policies. |
| API `Controllers/AdminClientsController.cs` | Adds the protected client export route. |
| API `Controllers/AdminConsultationRequestsController.cs` | Adds the protected consultation request export route. |
| API `Controllers/AdminLawyersController.cs` | Adds the protected lawyer export route. |
| API `Middleware/BusinessExportPrivacyMiddleware.cs` | Strips raw query values downstream, applies no-store and aligns the export culture default. |
| API `OpenApi/AdministrationOperationFilter.cs` | Documents multiple required grants and binary responses. |
| API `OpenApi/BusinessExportEndpointAttribute.cs` | Enforces query token shape and sets the attachment headers. |
| API `ProblemDetails/LawyerPlatformProblemDetailsMapper.cs` | Maps export validation to HTTP 400. |
| API `Program.cs` | Wires the export privacy and localization middleware. |
| API `appsettings.json` | Supplies the export limits. |
| Application `DependencyInjection.cs` | Registers the shared per-instance permit. |
| Application `Features/BusinessExports/BusinessExportContracts.cs` | Defines report queries, typed filters and rows, writer and reader contracts, and options. |
| Application `Features/BusinessExports/BusinessExportHandler.cs` | Orchestrates bounded reads, generation, fresh authorization, metrics and audit persistence. |
| Application `Features/BusinessExports/BusinessExportSheets.cs` | Defines all column allowlists, localized values and summary metrics. |
| Application `Features/BusinessExports/BusinessExportValidation.cs` | Validates input and provides stable localized errors. |
| Application `Properties/AssemblyInfo.cs` | Allows SQL integration tests to call the existing calculator as the parity reference. |
| Application `Security/AdministrativeAuthorization.cs` | Evaluates all required permissions. |
| Application `Security/AdministrativeAuthorizationBehavior.cs` | Adds the MediatR multiple-permission contract and check. |
| Application `Security/PermissionCatalog.cs` | Adds three bilingual permission definitions. |
| Application `Security/Permissions.cs` | Defines the three fixed export codes. |
| Domain `Resources/ErrorMessage.cs` | Exposes localized error resources. |
| Domain `Resources/ErrorMessage.resx` | Adds English export errors. |
| Domain `Resources/ErrorMessage.ar.resx` | Adds Arabic export errors. |
| Infrastructure `BusinessExports/BusinessExportDataReader.cs` | Implements bounded relational report projections and reference checks. |
| Infrastructure `BusinessExports/BusinessExportWriter.cs` | Generates in-memory XLSX and CSV attachments. |
| Infrastructure `BusinessExports/ExportCompleteness.cs` | Implements SQL comparisons for lawyer completeness parity. |
| Infrastructure `DependencyInjection.cs` | Registers readers, writers and validated options. |
| Infrastructure `LawyerPlatform.Infrastructure.csproj` | References ClosedXML. |
| `tests/LawyerPlatform.IntegrationTests/AdministrativeArchitectureTests.cs` | Asserts the exact dual grants on export routes and the existing single-grant structure elsewhere. Verifies dependency boundaries. |
| `tests/LawyerPlatform.IntegrationTests/BusinessExportApiTests.cs` | Covers HTTP and MediatR permissions, files, audit, revocation, errors and backpressure. |
| `tests/LawyerPlatform.IntegrationTests/BusinessExportSqlServerTests.cs` | Covers SQL Server data behavior, query plans, calculator parity and a SQLite translation smoke test. |
| `tests/LawyerPlatform.UnitTests/Auth/AdministrativeAuthorizationTests.cs` | Verifies multiple-permission handling and unsupported or empty requirements. |
| `tests/LawyerPlatform.UnitTests/BusinessExportValidationTests.cs` | Covers filter validation. |
| `tests/LawyerPlatform.UnitTests/BusinessExportWriterTests.cs` | Reopens XLSX, parses CSV, checks schemas and summary values, and measures max-size generation. |
| `tests/LawyerPlatform.UnitTests/LawyerPlatform.UnitTests.csproj` | References ClosedXML for workbook verification. |
