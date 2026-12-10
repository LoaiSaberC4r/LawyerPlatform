# AVK-P2.2-004 Digital Agreement Acceptance API Guide

All routes in this guide use the `/api/v1` prefix. Use `Accept-Language: en` or `ar` to select localized titles and ProblemDetails messages. Current display titles use Arabic as the fallback.

## Present the current agreements

`GET /public/legal-documents` lists current metadata. `GET /public/legal-documents/{documentType}` returns the current localized document, including its version ID, rendered language and sanitized HTML. Render that HTML using the frontend's safe HTML rendering pipeline. Before showing a checkbox on a re-acceptance form, compare the returned version ID against `currentVersionId` from the status response. If it changed, reload the status and review the new publication.

| Actor | Documents to present |
|---|---|
| Client and Guest | `TermsAndConditions` and `PrivacyPolicy` |
| Lawyer | `TermsAndConditions`, `PrivacyPolicy` and `LawyerAgreement` |

Render an independent initially unchecked box for each outstanding agreement. Ideally use “I agree to the Terms and Conditions” and “I agree to the Lawyer Agreement” for the agreements and “I acknowledge that I have read the Privacy Policy” for the policy, using the owner-approved text and translations. Evidence records the affirmative action and exact version. Its scope is distinct from certified electronic signatures and marketing or processing consent.

## Submit the versions reviewed

Each of these routes adds the `agreements` array to its existing body and returns its existing 201 response.

| Method and route | Required agreements | Original fields |
|---|---|---|
| POST `/auth/clients/register` | Two | `fullName`, `userName`, `email`, `phoneNumber`, `password` |
| POST `/auth/lawyers/register` | Three | `fullName`, `userName`, `email`, `phoneNumber`, `password` |
| POST `/public/consultation-requests` | Two for each submission | `lawyerId`, `consultationType`, `legalSpecializationId`, `fullName`, `phoneNumber`, `email`, `description`, `preferredAppointmentOnUtc` |

Each item has a version GUID and the exact displayed language, lowercase `ar` or `en`. A Client's authenticated consultation request uses the account's compliance. Each Guest submission requires its own affirmative actions, including repeat submissions with the same phone or email.

```json
{
  "agreements": [
    { "versionId": "20000000-0000-4000-8000-000000000001", "language": "ar" },
    { "versionId": "20000000-0000-4000-8000-000000000002", "language": "en" }
  ]
}
```

## Personal and administrative endpoints

| Method and route | Access | 200 response |
|---|---|---|
| GET `/me/legal-agreements` | Client or Lawyer | Status |
| GET `/me/legal-agreements/history` | Client or Lawyer | Paginated own evidence |
| POST `/me/legal-agreements/accept` | Client or Lawyer | Updated status |
| GET `/admin/lawyers/{lawyerId}/agreement-acceptances` | `Lawyers.View` and `AgreementAcceptances.View` | Account monitoring |
| GET `/admin/clients/{clientId}/agreement-acceptances` | `Clients.View` and `AgreementAcceptances.View` | Account monitoring |
| GET `/admin/consultation-requests/{requestId}/agreement-acceptances` | `Consultations.View` and `AgreementAcceptances.View` | Guest evidence |

These six endpoints return `Cache-Control: no-store, private`. SuperAdmin follows the existing catalog bypass. Treat the administrative account route identifiers as profile IDs. Guest monitoring returns an empty array for an older Guest request with no evidence and 404 for a Client-origin request. Show administrative tabs only with both effective grants.

**Status.** The response contains `actorType`, `status`, `isAcceptanceComplete`, and `agreements` in document-type order.

| Status | Client behavior |
|---|---|
| `UpToDate` | The account is current. `isAcceptanceComplete` is true. |
| `AcceptanceRequired` | Display each current document whose `isAccepted` is false and submit the pending set in one request. |
| `ConfigurationUnavailable` | Explain that required documents are unavailable. Keep available read-only navigation and authentication. |

Each status item has `documentType`, `actionType` (`Agreement` or `Acknowledgment`), `isAvailable`, `currentVersionId`, `currentVersionNumber`, `title`, `language`, `effectiveFromUtc`, `isAccepted`, and nullable `latestAcceptance`. If a required publication is unavailable, its current metadata is null and both availability and acceptance are false. `latestAcceptance` keeps the last recorded `versionId`, `versionNumber`, `language`, and `acceptedOnUtc` where history exists.

**Re-acceptance.** Use the same `agreements` shape and submit every pending current version in one request. The client can send pending versions alone. Already accepted current IDs are idempotent and preserve the original evidence. An explicit `[]` succeeds only when up to date. A missing or null array fails validation. Changing the display language leaves existing evidence valid for its exact version. After success, let the user explicitly retry any prior business action.

**History.** Page with `pageNumber` (default 1) and `pageSize` (default 20, maximum 100). Responses include `pageNumber`, `pageSize`, `totalItems`, `totalPages`, `items`, `hasPreviousPage` and `hasNextPage`. History items contain `id`, `documentType`, `versionId`, `versionNumber`, `actorType`, `acceptanceSource`, `actionType`, `language`, and `acceptedOnUtc`. `acceptanceSource` is `Registration`, `GuestConsultation` or `ReAcceptance`. History uses newest server acceptance time first with the ID as a stable tie-breaker. It exposes only metadata.

**Account monitoring.** Returns `profileId`, `agreementStatus`, and `history` with the same status and paging shapes. **Guest evidence** returns `requestId`, `actorType: "Guest"`, and `acceptances` using the history item shape.

## Protected business writes

| Actor | Method and route |
|---|---|
| Client | PUT `/client/profile` |
| Client | POST `/client/consultation-requests` |
| Lawyer | PUT `/lawyer/consultation-settings` |
| Lawyer | PUT `/lawyer/profile` |
| Lawyer | PUT `/lawyer/profile/image` |
| Lawyer | PUT `/lawyer/office` |
| Lawyer | PUT `/lawyer/specializations` |
| Lawyer | POST `/lawyer/documents` |
| Lawyer | DELETE `/lawyer/documents/{documentId}` |
| Lawyer | POST `/lawyer/submit-for-approval` |
| Lawyer | PUT `/lawyer/consultation-requests/{requestId}/status` |

The write bodies and success responses are unchanged. Protected writes may return a compliance error even with a valid existing JWT. Login, password changes and recovery, authorized reads, and public browsing and Guest tracking continue through their existing routes.

## Handle ProblemDetails

Use stable codes from `errors[].code`. The existing envelope localizes the presentation and carries trace and correlation extensions.

| HTTP | Code | Client handling |
|---|---|---|
| 403 | `LegalAgreement.AcceptanceRequired` | Refresh status and prompt for pending actions. |
| 422 | `LegalAgreement.AcceptanceSetInvalid` | Review the submitted set, including missing, extra, duplicate or ineligible IDs. |
| 422 | `LegalAgreement.InvalidLanguage` | Use the exact displayed `ar` or `en` from the document response. |
| 409 | `LegalAgreement.VersionOutdated` | Retain unsaved form fields temporarily, refresh affected documents, clear the affected checkboxes, and require fresh confirmation. |
| 503 | `LegalAgreement.RequiredDocumentUnavailable` | Show the unavailable state and retain permitted reads. |
| 403 | `LegalAgreement.InvalidActor` | Return to the account's authorized area. |
| 404 | `LegalAgreement.GuestRequestNotFound` | Hide Guest evidence for this request. |
| 409 | `LegalAgreement.ConcurrencyConflict` | Refresh and show the live state before retrying. |
| 503 | `LegalAgreement.TemporarilyUnavailable` | Show a temporary failure. The user can retry after refreshing status. |

Refresh status after a compliance 403, a known publication, or a language change. Keep the version and language that were reviewed until the user acts. Require explicit confirmation for a replacement version. Keep compliance state in memory for display and refetch when necessary. Never persist it as proof, substitute IDs on a user's behalf, or replay a blocked write automatically.
