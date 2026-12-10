# Lawyer document verification API

AVK-P2.2-005 adds a manual review decision per private uploaded file. Reviewers work from Admin Lawyer Details. Lawyers see the current decision and can correct a file whenever the profile is editable.

## Administrative endpoints

Paths in this table are relative to `/api/v1/admin/lawyers/{lawyerId}`. Use the Lawyer profile GUID. All three operations return HTTP 200 on success.

| Method and path | Additional input | Required grants |
|---|---|---|
| `POST /documents/{documentId}/verify` | JSON with the document `rowVersion` | `Lawyers.View`, `Lawyers.ViewDocuments`, `Lawyers.VerifyDocuments` |
| `POST /documents/{documentId}/reject` | JSON with `reason` and the document `rowVersion` | `Lawyers.View`, `Lawyers.ViewDocuments`, `Lawyers.RejectDocuments` |
| `GET /documents/verification-history` | Optional `documentId`, `pageNumber` and `pageSize` | `Lawyers.View`, `Lawyers.ViewDocuments` |

Permissions can come from multiple active roles. SuperAdmin follows the same profile, file-state, availability and concurrency checks. The permission catalog adds both action grants with zero automatic assignments.

### Verify or reject a file

Verify request

```json
{"rowVersion":"AAAAAAAAF4E="}
```

Reject request

```json
{"reason":"The membership card image is unclear.","rowVersion":"AAAAAAAAF4E="}
```

The Base64 token must decode to eight bytes. Rejection requires 1–1000 UTF-16 code units after trimming. Display the reason as plain text. Both writes take the current document token, apply only to active PendingReview or LegacyUnreviewed files, and require a PendingApproval, Approved or Suspended profile. Verify checks storage availability. Reject also accepts an unavailable file.

Example Verify response

```json
{
  "documentId": "20000000-0000-4000-8000-000000000001",
  "lawyerId": "10000000-0000-4000-8000-000000000001",
  "documentType": "IdentityVerification",
  "verificationStatus": "Verified",
  "reviewedByUserId": "30000000-0000-4000-8000-000000000001",
  "reviewedOnUtc": "2026-12-10T12:30:00Z",
  "rejectionReason": null,
  "rowVersion": "AAAAAAAAF4I=",
  "lawyerRowVersion": "AAAAAAAAF4M="
}
```

Reject has the same response shape with `verificationStatus: "Rejected"` and the trimmed reason. The response contains both post-commit tokens. Use `lawyerRowVersion` for the profile decision or refetch details for the latest token and summary. On 409, refresh details and retry only if the document is still reviewable. Each review decision is terminal for that file.

### Read review history

For example, request `GET /api/v1/admin/lawyers/{lawyerId}/documents/verification-history?documentId={documentId}&pageNumber=1&pageSize=20`. The default page is 1 and the default page size is 20, with a maximum of 100. Items are ordered by review time descending and ID descending.

```json
{
  "pageNumber": 1,
  "pageSize": 20,
  "totalItems": 1,
  "totalPages": 1,
  "items": [{
    "id": "40000000-0000-4000-8000-000000000001",
    "documentId": "20000000-0000-4000-8000-000000000002",
    "documentType": "ProfessionalMembership",
    "previousStatus": "PendingReview",
    "newStatus": "Rejected",
    "reviewedByUserId": "30000000-0000-4000-8000-000000000001",
    "reviewedOnUtc": "2026-12-10T12:35:00Z",
    "rejectionReason": "The membership card image is unclear.",
    "isDocumentDeleted": true
  }],
  "hasPreviousPage": false,
  "hasNextPage": false
}
```

A document filter can target a soft-deleted file owned by the specified profile. A file with no review returns an empty page. Out-of-scope profile and document IDs return 404. File content is available only through the existing authorized content routes for active files.

## Changed contracts

| Method and path | Success | Change |
|---|---|---|
| `GET /api/v1/lawyer/documents` | 200 | The existing ordered list adds `verificationStatus`, `reviewedOnUtc` and `rejectionReason` per file |
| `POST /api/v1/lawyer/documents` | 201 | Multipart `DocumentType` and `File` return new `PendingReview` metadata with null date and reason |
| `GET /api/v1/lawyer/profile` | 200 | Adds `documentVerification`. The existing PUT profile response uses the same representation |
| `GET /api/v1/admin/lawyers/{lawyerId}` | 200 | Adds the summary and document metadata. With View alone, the three new per-file fields are null |
| `DELETE /api/v1/lawyer/documents/{documentId}` | 204 | Uses the current document token in `If-Match`. Approved profiles must preserve required trusted evidence |
| `POST /api/v1/admin/lawyers/{lawyerId}/approve` | 200 | Uses the current profile token in JSON. Requires existing completion plus full verification and availability |

Per-file metadata retains `id`, `documentType`, `originalFileName`, `contentType`, `fileSize`, `uploadedOnUtc`, `contentUrl` and `rowVersion`. The API status strings are `PendingReview`, `Verified`, `Rejected` and `LegacyUnreviewed`. Reviewer account IDs are present only on the administrative review result and history.

```json
{
  "documentVerification": {
    "status": "ActionRequired",
    "isFullyVerified": false,
    "totalDocuments": 3,
    "verifiedDocuments": 2,
    "pendingDocuments": 0,
    "rejectedDocuments": 1,
    "legacyUnreviewedDocuments": 0,
    "unavailableDocuments": 0,
    "missingDocumentTypes": [],
    "requirements": [
      {"documentType":"IdentityVerification","uploadedCount":2,"verifiedCount":2,"pendingCount":0,"rejectedCount":0,"legacyUnreviewedCount":0,"isSatisfied":true},
      {"documentType":"ProfessionalMembership","uploadedCount":1,"verifiedCount":0,"pendingCount":0,"rejectedCount":1,"legacyUnreviewedCount":0,"isSatisfied":false}
    ]
  }
}
```

Summary precedence is `ConfigurationUnavailable`, `MissingDocuments`, `ActionRequired`, `PendingReview`, then `FullyVerified`. `MissingDocuments` covers an unavailable active file as well as a required type with no active available file. `missingDocumentTypes` lists only required types without an available file. Unavailability counts independently of review states. Grouping is case-insensitive and uses configured required-type order.

## Error responses

| HTTP | ProblemDetails codes and cases |
|---|---|
| 400 | Invalid JSON, an empty JSON request body, an unexpected JSON property or a malformed query parameter |
| 401 | Missing or invalid session |
| 403 | Missing permission, wrong role or applicable `LegalAgreement.AcceptanceRequired` on an owner write |
| 404 | `Lawyer.NotFound`, `Lawyer.DocumentNotFound` or a route that fails the GUID constraint |
| 409 | `Lawyer.ConcurrencyConflict`, `LawyerDocument.ReviewNotAllowed`, `LawyerDocument.AlreadyReviewed`, `LawyerDocument.InvalidVerificationStatus`, `LawyerDocument.FileUnavailable`, `LawyerDocument.VerifiedReplacementRequired`, `Lawyer.DocumentsNotFullyVerified` |
| 415 | Missing or unsupported request content type for a JSON review write |
| 422 | `Validation.Lawyer.InvalidRowVersion`, `LawyerDocument.RejectionReasonRequired`, `LawyerDocument.RejectionReasonTooLong`, invalid paging or empty ID. Existing lifecycle errors include `Lawyer.InvalidApprovalStatus`, `Lawyer.ProfileIncomplete`, `Lawyer.ProfileEditNotAllowed` and `Lawyer.RequiredDocumentCannotBeRemoved` |
| 503 | `Lawyer.DocumentRequirementsNotConfigured` or existing `LegalAgreement.RequiredDocumentUnavailable` on an applicable owner write |

For initial approval, the server checks PendingApproval and the profile token before computing completion. Missing required uploads produce the existing `Lawyer.ProfileIncomplete` when completion fails. When completion passes, an unavailable supplemental file or any active unverified file produces `Lawyer.DocumentsNotFullyVerified`. On review, an outdated document token returns `Lawyer.ConcurrencyConflict` before the current review state is evaluated.

## Portal integration

- Submit complete files for approval using the existing `POST /api/v1/lawyer/submit-for-approval` and profile `If-Match`. Current agreements still govern upload, delete and submit.
- A document rejection surfaces the reason in the owner list. For a PendingApproval profile, use the separate admin request-changes action before the owner deletes and replaces the file. The replacement starts with a fresh ID and PendingReview. Previously verified files retain their decisions.
- An Approved owner can upload a new pending file. To remove Verified required evidence, another available Verified file of the same type must remain. To remove LegacyUnreviewed required evidence, another available Verified or LegacyUnreviewed file of that type must remain. A same-type pending or rejected replacement cannot satisfy those trusted-evidence rules.
- Legacy rows on Approved or Suspended profiles start LegacyUnreviewed after migration. Legacy review, replacement and reactivation follow the existing approval and visibility lifecycle. Public APIs have no verification fields or new routes.
- Private document responses use `Cache-Control: no-store, private`. Continue to download through the authenticated content URL and send bearer authentication. Review and history responses omit storage keys and file contents. Keep reasons private, display them as text and refresh profile/detail state after each mutation.
