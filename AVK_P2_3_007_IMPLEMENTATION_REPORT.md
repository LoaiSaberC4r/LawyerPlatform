# AVK-P2.3-007 · Social media management implementation

| Revision | Value |
|---|---|
| Fetched `origin/master` | `c6f9d53c05daa360fc9945556f908db6a5b079f1` |
| Branch | `codex/avk-p2.3-007-social-media-management` |
| Final implementation, migration, tests and API guide | `a4da58d73d02c9a38b2e60295731aad7450c966c` |
| Report-only commit | Resolve with `git log -1 --format=%H -- AVK_P2_3_007_IMPLEMENTATION_REPORT.md` on the feature branch. The PR description records the final branch SHA. |

## Behavior and access

Nine fixed records cover Facebook, Instagram, YouTube, LinkedIn, TikTok, X, WhatsApp, Telegram and Snapchat. Administrators replace a link’s URL and visibility or submit the entire order. An active link requires a well-formed absolute HTTP or HTTPS URL of up to 2048 characters after trimming. Blank input clears an inactive URL. No creation, deletion, platform-specific destination checks, external requests or video management are included.

| API | Result |
|---|---|
| `GET /api/v1/admin/social-media-links` | All nine records with Base64 row versions |
| `PUT /api/v1/admin/social-media-links/{id}` | Replace URL and activation, return 204 |
| `PUT /api/v1/admin/social-media-links/reorder` | Apply one complete permutation, return 204 |
| `GET /api/v1/public/social-media-links` | Anonymous active links in stored order, or an empty array |

Each list uses one uncached no-tracking specification and DTO projection. Responses use `no-store`. API attributes and the application authorization behavior require a current, unrestricted administrative session. SuperAdmin uses the existing supported-catalog bypass. Delegates need `SocialMedia.View` for reads and both `SocialMedia.View` and `SocialMedia.Update` for writes. These two entries bring the catalog to 54. Synchronization grants nothing automatically. Writes verify account state and effective grants again with transaction locks, including grants across different roles.

See the [API guide](AVK_P2_3_007_API_GUIDE.md) for contracts, authorization, localized errors and examples.

## Persistence, concurrency and audit

- The single additive migration `20261214122943_AddSocialMediaManagement` creates `SocialMediaLinks`. It seeds nine fixed GUIDs with a constant UTC creation date, null URLs, inactive flags and unique positions 1–9. SQL Server supplies eight-byte row versions. It enforces the GUID primary key, unique platform and order indexes, range checks for both integers, and a nonempty URL for active rows. No startup synchronization touches these records.
- A tracked single-link write compares the submitted version before a no-op check. EF includes the loaded version in the update predicate. A conflicting save maps to `SocialMedia.ConcurrencyConflict` (409).
- Both commands use the existing `LawyerPlatformWritePersistence` transaction. Reordering takes one `TABLOCKX, HOLDLOCK` over the nine-row table, checks every ID and version, and validates the permutation before changing any data. A parameterized SQL Server `UPDATE ... FROM ... JOIN (VALUES ...)` applies every changed position in one statement. The unique index and range check stay in force. The update touches only order and UTC modification time, refreshes changed row versions automatically and needs no temporary SQL Server positions. A fresh projection verifies all nine positions before commit. A locking read may wait for commit. A snapshot read may see the previous complete order.
- The existing SQLite test provider uses negative staging positions inside its test transaction to accommodate per-row uniqueness checks. SQL Server tests independently exercise the production implementation.
- `AdministrativeAuditWriter` records one `SocialMedia.Updated`, `SocialMedia.Activated` or `SocialMedia.Deactivated` for a changed link, or one `SocialMedia.Reordered` containing both complete orders for group `23070000-0000-4000-8000-000000000000`. Actor, role, correlation and time use the existing append-only writer. URL presence and change flags replace URL contents. Failed audit persistence rolls back the business write. Rejections, reads and current-token no-ops have no audit or data writes.
- Request logs use route metadata, and tracing records request types and result codes. The content response middleware protects exception details. The integration logs contained no test destination, secret path, query value or fragment markers.

## Verification

Release build succeeded with **0 warnings and 0 errors**. EF reported **no pending model changes**. Git whitespace checks passed. Testing used .NET SDK 10.0.302, EF CLI 10.0.10 and disposable databases on SQL Server LocalDB 15.0.4382.1. No shared or production database was migrated.

| Run | Passed | Failed | Skipped |
|---|---:|---:|---:|
| Feature only | 19 | 0 | 0 |
| Feature plus targeted regression checks | 41 | 0 | 0 |
| Full solution · BuildingBlock | 316 | 7 | 0 |
| Full solution · LawyerPlatform unit | 422 | 1 | 0 |
| Full solution · LawyerPlatform integration | 192 | 0 | 0 |
| **Full solution total** | **930** | **8** | **0** |
| Failing cases repeated on pristine master | 0 | 8 | 0 |

The focused runs overlap the full suite. The 19 feature cases comprise 13 domain and validation cases, two API and authorization cases and four isolated SQL Server scenarios. They cover migration, constraints, role combinations and revocation, localized errors, OpenAPI, projections, visibility across hosts, no-ops, swaps, full permutations, stale tokens on moved and unmoved rows, competing writers, overlapping readers and forced audit failures. An initial authorization test reused one current-user scope for two identities. Separate scopes corrected the fixture and the rerun passed.

**Known failures.** All eight reproduced against an archive of the exact master SHA above. Five `Phase5PublicApiBaselineTests` look for public API files at incorrect root-level paths. The SDK expectation in `Phase1FoundationTests` requires `latestPatch` while the repository uses `latestFeature`. `GlobalQueryFilterTests` identifies existing unrestricted calls in `HardDeleteSqlServerTests` and `ModuleDeletionSqlServerTests`. `ApprovedProfile_AllowsPublicEditsButProtectsIdentityFields` expects an approved name change to fail. These areas were left unchanged.

### Commands

Run from the repository root in PowerShell. The connection variables below select LocalDB for isolated test databases and design-time model inspection.

```powershell
$env:LAWYERPLATFORM_SQLSERVER_TEST_CONNECTION_STRING='Server=(localdb)\MSSQLLocalDB;Integrated Security=true;TrustServerCertificate=true'
$env:BUILDINGBLOCK_SQLSERVER_CONNECTION_STRING=$env:LAWYERPLATFORM_SQLSERVER_TEST_CONNECTION_STRING
$env:BUILDINGBLOCK_SQLSERVER_ALLOW_DATABASE_CREATE='true'
$env:ConnectionStrings__Database='Server=(localdb)\MSSQLLocalDB;Database=LawyerPlatformDesign;Integrated Security=true;TrustServerCertificate=true'
dotnet build LawyerPlatform.sln -c Release
dotnet test LawyerPlatform.sln -c Release --no-restore --filter "FullyQualifiedName~SocialMedia"
dotnet test LawyerPlatform.sln -c Release --no-build --filter "FullyQualifiedName~SocialMedia|FullyQualifiedName~AdministrativeArchitectureTests|FullyQualifiedName~LegalDocumentsArchitectureTests|FullyQualifiedName~BusinessExportApiTests|FullyQualifiedName~LawyerDocumentReviewAuthorizationTests|FullyQualifiedName~LegalDocumentsAuthorizationTests|FullyQualifiedName~ErrorMessageTests"
dotnet test LawyerPlatform.sln -c Release --no-build
dotnet ef migrations has-pending-model-changes --project src/LawyerPlatform/LawyerPlatform.Infrastructure --startup-project src/LawyerPlatform/LawyerPlatform.Api -c LawyerPlatformDbContext --configuration Release --no-build
git diff --check
git diff --cached --check
git diff --check origin/master...HEAD
```

The baseline comparison ran in a clean extraction of `git archive c6f9d53c05daa360fc9945556f908db6a5b079f1` using the following filter.

```powershell
dotnet test LawyerPlatform.sln -c Release --filter "FullyQualifiedName~Shipped_baseline_covers_exported_types_and_members|FullyQualifiedName~Global_json_pins_a_stable_dotnet10_feature_band_to_patch_roll_forward|FullyQualifiedName~BuildingBlock_source_does_not_call_unrestricted_ignore_query_filters|FullyQualifiedName~ApprovedProfile_AllowsPublicEditsButProtectsIdentityFields"
```

## Controlled deployment

1. Review and approve the backend PR, then merge it through the authorized workflow.
2. Back up the target database. Apply `20261214122943_AddSocialMediaManagement` once with the approved EF migration job before deploying the updated backend. Keep `ApplyMigrationsOnStartup` and `ApplySeedingOnStartup` disabled.
3. Run `dotnet LawyerPlatform.Api.dll --sync-permission-catalog` with the deployment configuration. Grant View and Update selectively to authorized roles.
4. On a fresh configuration, verify nine admin entries and an anonymous HTTP 200 with `[]`. Configure official URLs, activate the selected platforms, submit all nine positions with current tokens, and verify public order and administrative audit history.

No merge, deployment or automatic grants were performed.

## Files

Paths are relative to their project. C# filenames omit `.cs` where unambiguous.

| Area | Added | Modified |
|---|---|---|
| Domain | `SocialMedia/{SocialMediaPlatform,SocialMediaLink,SocialMediaErrors}` | `Resources/ErrorMessage.cs` and both English and Arabic resx files |
| Application | `Features/SocialMedia/{SocialMediaQueries,SocialMediaCommands,SocialMediaValidation}` | `Security/{Permissions,PermissionCatalog}` |
| Infrastructure | `SocialMedia/SocialMediaWriteStore`, `Persistence/Configurations/SocialMediaLinkConfiguration`, migration and designer | `DependencyInjection`, `Persistence/{LawyerPlatformDbContext,LawyerPlatformUniqueConstraintExceptionMapper}`, EF snapshot |
| API | `Controllers/{AdminSocialMediaLinksController,PublicSocialMediaLinksController}`, `Contracts/SocialMedia/SocialMediaRequests`, `OpenApi/SocialMediaOpenApi` | `Program`, `Middleware/LegalDocumentsResponseMiddleware`, `ProblemDetails/LawyerPlatformProblemDetailsMapper` |
| Tests | `SocialMedia/SocialMediaTests`, `SocialMediaApiTests`, `SocialMediaSqlServerTests` | `AdministrativeArchitectureTests`, `BusinessExportApiTests`, `LawyerDocumentReviewAuthorizationTests`, `LegalDocumentsArchitectureTests`, `LegalDocumentsAuthorizationTests` |
| Documentation | This report and `AVK_P2_3_007_API_GUIDE.md` | `LAWYER_PLATFORM_SOURCE_OF_TRUTH.md` |

No frontend files, BuildingBlock files, earlier migrations or NuGet dependencies changed.
