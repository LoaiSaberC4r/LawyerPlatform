# Phase 2.3 permanent deletion API

Tasks AVK-P2.3-001 and AVK-P2.3-002 expose 24 operations for one target at a time. Use an active administrative bearer token after any mandatory password change. Send `Accept-Language: en` or `Accept-Language: ar`. Keep previews and deleted items out of shared caches.

For Lawyer and Client owner operations, login changes and administrative status transitions, see the [account lifecycle guide](AVK_P2_ACCOUNT_LIFECYCLE_API_GUIDE.md). The eligibility table here supersedes the account rules in the original Phase 2.3 reports. Standalone document deletion keeps its own restrictions.

## Routes

There are 11 preview and deletion pairs. Each GET takes no body. Every DELETE in the table uses the JSON body below.

| Target | GET | DELETE |
|---|---|---|
| Client | `/api/v1/admin/clients/{clientId}/deletion-eligibility` | `/api/v1/admin/clients/{clientId}/permanent` |
| Lawyer | `/api/v1/admin/lawyers/{lawyerId}/deletion-eligibility` | `/api/v1/admin/lawyers/{lawyerId}/permanent` |
| Administrator | `/api/v1/admin/administrators/{id}/deletion-eligibility` | `/api/v1/admin/administrators/{id}/permanent` |
| Role | `/api/v1/admin/roles/{id}/deletion-eligibility` | `/api/v1/admin/roles/{id}/permanent` |
| Governorate | `/api/v1/admin/governorates/{id}/deletion-eligibility` | `/api/v1/admin/governorates/{id}/permanent` |
| City | `/api/v1/admin/cities/{id}/deletion-eligibility` | `/api/v1/admin/cities/{id}/permanent` |
| Area | `/api/v1/admin/areas/{id}/deletion-eligibility` | `/api/v1/admin/areas/{id}/permanent` |
| LegalSpecialization | `/api/v1/admin/legal-specializations/{id}/deletion-eligibility` | `/api/v1/admin/legal-specializations/{id}/permanent` |
| Lawyer document | `/api/v1/admin/lawyers/{lawyerId}/documents/{documentId}/deletion-eligibility` | `/api/v1/admin/lawyers/{lawyerId}/documents/{documentId}/permanent` |
| Legal draft | `/api/v1/admin/legal-documents/{documentType}/versions/{versionId}/deletion-eligibility` | `/api/v1/admin/legal-documents/{documentType}/versions/{versionId}/permanent` |
| Contact inquiry | `/api/v1/admin/contact-inquiries/{id}/deletion-eligibility` | `/api/v1/admin/contact-inquiries/{id}/permanent` |

The remaining two operations list soft-deleted records with the same access rules as their corresponding pairs.

- `GET /api/v1/admin/lawyers/{lawyerId}/documents/deleted`
- `GET /api/v1/admin/legal-documents/{documentType}/versions/deleted`

Use positive 32-bit integers for governorate, city, area and specialization IDs. All other IDs are GUIDs. Account operations take **profile IDs**, separate from the authentication account ID. Use the owning lawyer profile ID and its document ID together. Legal versions use a GUID under a named type, one of `TermsAndConditions`, `PrivacyPolicy`, `LawyerAgreement` or `RefundPolicy`. The existing `DELETE /api/v1/admin/legal-documents/{documentType}/versions/{versionId}` with an `If-Match` header still soft-deletes a draft.

## Access and audit identifiers

SuperAdmin has access to each row. An Admin needs **both** permissions shown for a delegated row. Use effective permission codes and refresh them after grant changes or a 403. Create, edit, deactivate, draft soft-delete and document review rights grant no permanent deletion rights.

| Target | Admin requirements | Audit entityType | Audit action |
|---|---|---|---|
| Client | SuperAdmin only | `ClientProfile` | `Clients.HardDeleted` |
| Lawyer | SuperAdmin only | `LawyerProfile` | `Lawyers.HardDeleted` |
| Administrator | SuperAdmin only | `AdministratorProfile` | `Administrators.HardDeleted` |
| Role | SuperAdmin only | `AdministrativeRole` | `AdministrativeRoles.HardDeleted` |
| Governorate | `Governorates.View` and `Governorates.HardDelete` | `Governorate` | `Governorates.HardDeleted` |
| City | `Cities.View` and `Cities.HardDelete` | `City` | `Cities.HardDeleted` |
| Area | `Areas.View` and `Areas.HardDelete` | `Area` | `Areas.HardDeleted` |
| LegalSpecialization | `LegalSpecializations.View` and `LegalSpecializations.HardDelete` | `LegalSpecialization` | `LegalSpecializations.HardDeleted` |
| Lawyer document | SuperAdmin only | `LawyerDocument` | `Lawyers.Documents.HardDeleted` |
| Legal draft | `LegalDocuments.View` and `LegalDocuments.HardDeleteDraft` | `LegalDocumentVersion` | `LegalDocuments.Drafts.HardDeleted` |
| Contact inquiry | `ContactInquiries.View` and `ContactInquiries.HardDelete` | `ContactInquiry` | `ContactInquiries.HardDeleted` |

## Preview and confirmation

1. Fetch eligibility on opening the dialog. A blocked target also returns 200. Display all blockers and disable confirmation while blocked. Each blocker has a stable `code`, localized `message` and optional nullable integer `count`. Missing or null counts mean no count was provided.
2. Clearly identify the target and explain that removal is irreversible. Require a deliberate confirmation and a non-sensitive administrative reason, at least five characters after trimming and at most 500 input characters. The reason becomes permanent audit data. Exclude names, contact details, contents, credentials, tokens and document identifiers. Automated detection is limited.
3. Send the latest preview tokens unchanged with `Content-Type: application/json`. Each token is an opaque Base64 SQL Server row version (8 bytes). Supply **both** `rowVersion` and `accountRowVersion` for client, lawyer and administrator profiles. For every other target omit `accountRowVersion`, which may be null in responses. Only the child token is needed for a lawyer document or draft. The server protects the parent during execution. Contact inquiry admin lists and details also expose `rowVersion`.

Eligible profile example

```json
{
  "canHardDelete": true,
  "blockers": [],
  "rowVersion": "AAAAAAAAB9E=",
  "accountRowVersion": "AAAAAAAAB9I="
}
```

Blocked governorate example

```json
{
  "canHardDelete": false,
  "blockers": [{"code":"Governorate.HasCities","message":"Cities still belong to this governorate.","count":null}],
  "rowVersion": "AAAAAAAAB9E=",
  "accountRowVersion": null
}
```

Profile DELETE body

```json
{
  "reason": "Duplicate registration",
  "confirmPermanentDeletion": true,
  "rowVersion": "AAAAAAAAB9E=",
  "accountRowVersion": "AAAAAAAAB9I="
}
```

Role and Task 02 DELETE body

```json
{
  "reason": "Duplicate administrative entry",
  "confirmPermanentDeletion": true,
  "rowVersion": "AAAAAAAAB9E="
}
```

## Deleted items

Append `?pageNumber=1&pageSize=20` to either listing. These are the defaults. Pages start at one, sizes are 1–100 and the offset must fit a signed 32-bit integer. Responses contain `pageNumber`, `pageSize`, `totalItems`, `totalPages`, `hasPreviousPage`, `hasNextPage` and `items`. Empty results have zero total pages. Each item has UTC `createdOnUtc`, nullable `deletedOnUtc` and `rowVersion`, plus the following fields.

| Listing | Additional item fields | Order and eligibility |
|---|---|---|
| Lawyer documents | `documentId`, `lawyerId`, `documentType`, `verificationStatus`, `contentType`, `fileSize` in bytes | Most recent deletion first, then descending ID. Protected documents may appear. Only PendingReview with no review or protected evidence can qualify. |
| Deleted drafts | `versionId`, `documentType`, integer `versionNumber` | Descending version number. Only soft-deleted, never-published drafts. Numbers remain reserved after deletion. |

Neither list exposes storage locations, private file contents or HTML. Always obtain eligibility before confirmation.

## Results and errors

| HTTP | Client behavior |
|---|---|
| 200 | Read the eligibility object or paged result. A preview cannot reserve a target or its permissions. |
| 204 | The database deletion, audit and any cleanup jobs committed. No response body. **Physical file cleanup may still be pending.** |
| 400 / 422 | Check binding, document type, pagination, reason, confirmation and versions. Show field or request errors. |
| 401 / 403 | Reauthenticate on 401. On 403 refresh the actor's access, close the dialog and disable unauthorized actions. |
| 404 | Refresh the list. The item may be missing or outside the selected parent. Do not reveal another owner's record. |
| 409 | Replace the preview, display new blockers and require fresh confirmation. A dependency or version can change between requests. |
| 500 / timeout / lost response | Treat the outcome as uncertain. Reconcile the target and audit before considering another attempt. Never automatically replay a DELETE. |

Read ProblemDetails `errors[].code` and `errors[].message` when available. Use a localized fallback for empty authentication, routing or transport responses. Match stable codes, never translated text. For example, Arabic `Governorate.HasCities` reads “توجد مدن تابعة للمحافظة.” Keep trace and correlation IDs for support where supplied.

- Request validation uses `Validation.HardDelete.` plus `DeletionReasonRequired`, `DeletionReasonTooShort`, `DeletionReasonTooLong`, `SensitiveReason`, `InvalidRowVersion` or `ConfirmationRequired`. Invalid pagination can return `Validation.Administration.InvalidSelection`. Invalid legal types use `LegalDocument.InvalidType`. Preserve the pipeline's `Validation.` prefix when present.
- A stale token or competing dependency can return `HardDelete.ConcurrencyConflict`. Missing targets generally return the prefix in the table plus `NotFound`. Exceptions include `Lawyer.DocumentNotFound`, `Lawyer.NotFound`, `LegalDocument.NotFound` and `LegalDocument.VersionNotFound`.
- For a blocker, combine the exact prefix and suffix below. The same decision can produce a conflict at execution.

| Prefix | Suffixes | Rule |
|---|---|---|
| `Client.` | `HardDeleteRequiresInactiveAccount`, `HasConsultationRequests`, `HasDependencies` | Inactive only. Any linked consultation blocks, including rejected and completed requests. |
| `Lawyer.` | `HardDeleteRequiresInactiveAccount`, `HasConsultationRequests`, `HasDependencies` | Inactive only. All registered and Guest consultations count. Prior approvals, reviews, documents and audits do not block deletion. Lift a current suspension first. |
| `Administrator.` | `HardDeleteRequiresInactiveAccount`, `CannotDeleteSelf`, `ProtectedAccount`, `HasProtectedBusinessHistory`, `HasDependencies` | A different suspended or inactive Admin without business or unclassified history. |
| `AdministrativeRole.` | `HardDeleteRequiresInactive`, `HasAssignedAdministrators` | Inactive with no assignments. |
| `Governorate.` | `HardDeleteRequiresInactive`, `HasCities`, `HasLawyerOffices` | Inactive, no child cities or offices. Inactive children also count. |
| `City.` | `HardDeleteRequiresInactive`, `HasAreas`, `HasLawyerOffices` | Inactive, no child areas or offices. |
| `Area.` | `HardDeleteRequiresInactive`, `HasLawyerOffices` | Inactive and unused. |
| `LegalSpecialization.` | `HardDeleteRequiresInactive`, `HasAssociatedLawyers`, `HasConsultationRequests` | Inactive with no lawyer links or consultations. |
| `LawyerDocument.` | `HardDeleteRequiresSoftDelete`, `HasVerificationHistory`, `ProtectedVerificationStatus`, `HasDependencies` | Soft-deleted PendingReview only, with no verification or decision evidence. |
| `LegalDocumentVersion.` | `HardDeleteRequiresSoftDelete`, `PreviouslyPublished`, `HasAcceptances`, `HasDependencies` | No publication, acceptance or source links. Published and superseded versions remain protected. |

Contact inquiries allow direct deletion. Operators must check applicable restrictions before deleting an inquiry. The platform has no persisted legal-hold flag. Cancellation covers only connected pending or claimed notifications. SMTP delivery already underway cannot be recalled.

## Refresh and reconciliation

After 204 close the dialog, clear selection and version tokens, reload the current page and step back if the last row disappeared. Refresh affected parents, dependent location selectors, specialization options, related profile or role details and counts. Refresh deleted files and drafts separately from active views. Preserve the current legal publication. Account credentials become reusable after commit and a replacement account has new IDs.

SuperAdmin can reconcile a result using `GET /api/v1/admin/audit-logs` and `GET /api/v1/admin/audit-logs/{id}` (audit GUID). Filter by the exact `action`, `entityType` above and `entityId` as text. The target is the child ID for a document or version. Other query fields are `actorUserId`, `actorRole`, `fromUtc`, `toUtc`, `pageNumber` and `pageSize`. For example, use `?action=Areas.HardDeleted&entityType=Area&entityId=87003`. Include time and actor to distinguish repeated use of reference IDs. A delegated Admin should request SuperAdmin reconciliation if the outcome remains unclear. A missing record alone cannot identify who deleted it.
