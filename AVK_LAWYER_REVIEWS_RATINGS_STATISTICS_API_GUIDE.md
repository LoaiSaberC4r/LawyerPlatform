# Lawyer reviews, ratings and statistics API

Use `/api/v1` before every path below. Send JSON, `Accept-Language: ar` or `en`, and an ordinary `Authorization: Bearer <accessToken>` on private routes. Management tokens cannot access private review operations. Do not cache authenticated responses. Display comments and reasons as plain text with HTML escaping.

## Client flow

Only an active registered Client may review their own Completed consultation. Older consultations qualify without a deadline. Each consultation permits one lifetime submission, even after rejection, hiding or deletion. Another completed consultation with the same Lawyer has its own entitlement. A Guest can never claim a consultation by registering with matching contact details.

| Method and route | Behavior |
|---|---|
| GET `/client/consultation-requests` and `/client/consultation-requests/{consultationId}` | Existing responses now include `reviewEligibility` on each item. |
| GET `/client/consultation-requests/{consultationId}/review-eligibility` | Current eligibility, including previously deleted reviews. |
| POST `/client/consultation-requests/{consultationId}/review` | Create from the authenticated Client and the consultation's Lawyer. Returns 201 with the owner object. |
| GET `/client/reviews` | Paginated non-deleted owner objects in all four moderation states. |
| GET `/client/reviews/{reviewId}` | One non-deleted owner object. |
| PUT `/client/reviews/{reviewId}` | Replace rating, text and display mode before the deadline. Returns the updated owner object. |
| DELETE `/client/reviews/{reviewId}` | Send the JSON body `{"rowVersion":"AAAAAAAAB9E="}`. A 204 confirms irreversible soft deletion. |

Start with the embedded eligibility, or refresh it using the dedicated endpoint.

```json
{
  "consultationRequestId": "11111111-1111-4111-8111-111111111111",
  "canCreateReview": true,
  "hasReview": false,
  "reviewId": null,
  "blockingReason": null
}
```

The blocking reason can be `Review.ConsultationNotCompleted` or `Review.AlreadyExists`. When `hasReview` is true, the review ID remains present after deletion. If owner details return 404 after deletion, leave creation disabled.

Example creation body

```json
{"rating": 4, "comment": "Very clear advice.", "identityMode": "MaskedName"}
```

A rating is a required integer from 1 through 5. A comment is optional, trimmed and limited to 1,000 characters. Blank text becomes null. Omit `identityMode` for `Anonymous`. `MaskedName` uses the first name plus the last initial if available. Missing or unsafe names fall back to the localized anonymous label. No caller-supplied reviewer or Lawyer ID is used. Creation and editing require current Client agreements. Creation and editing share a per-user limit of 60 requests per minute per API instance.

Example owner object

```json
{
  "id": "22222222-2222-4222-8222-222222222222",
  "consultationRequestId": "11111111-1111-4111-8111-111111111111",
  "lawyerId": "33333333-3333-4333-8333-333333333333",
  "lawyerDisplayName": "Example Lawyer",
  "rating": 4,
  "comment": "Very clear advice.",
  "identityMode": "MaskedName",
  "status": "PendingApproval",
  "createdOnUtc": "2026-12-31T09:00:00Z",
  "updatedOnUtc": null,
  "canEdit": true,
  "canDelete": true,
  "editWindowExpiresOnUtc": "2026-12-31T12:00:00Z",
  "moderationReason": null,
  "rowVersion": "AAAAAAAAB9E="
}
```

Example edit body

```json
{"rating": 5, "comment": null, "identityMode": "Anonymous", "rowVersion": "AAAAAAAAB9E="}
```

Use the returned version on the next mutation. Re-read the object after a conflict. The three-hour deadline uses original server UTC creation time. The exact deadline is already too late. Edits, moderation and account reactivation never extend it. Owners may delete in any state at any time. Deletion preserves consultation history, booking counts and audit evidence. There is no restore or replacement.

## Moderation and privacy

| Current state or event | Result |
|---|---|
| Rating only | Published immediately unless moderation is still required. |
| New or changed nonblank text | The entire review becomes PendingApproval. Its earlier contribution disappears immediately. |
| Unchanged approved text with a new rating or identity mode | Remains Published. |
| Remove text from an unrestricted review | Published. |
| Edit Hidden or Rejected | PendingApproval. Removing text, even repeatedly, cannot lift the restriction. |
| PendingApproval | Approve to Published or reject to Rejected. |
| Published | Hide to Hidden. |
| Hidden | Restore to Published. |
| Rejected | Reconsider to PendingApproval. Approval is a separate decision. |

Only a Published, non-deleted review is public. The Client sees a reason only while Hidden or Rejected. Public and Lawyer views omit account, consultation and private profile identifiers. Even a masked review never supplies a surname. Plain text may contain personal information, so moderators should check for disclosures before approval.

## Public and Lawyer reads

| Method and route | Access and return value |
|---|---|
| GET `/public/lawyers` | Anonymous. Existing search fields plus `averageRating`, `reviewsCount`, `confirmedBookingsCount` and `completedConsultationsCount`. |
| GET `/public/lawyers/{lawyerId}` | Anonymous. Existing details plus the same four fields and `ratingDistribution`. |
| GET `/public/lawyers/{lawyerId}/reviews` | Anonymous. Published page only for a publicly eligible Lawyer. Ineligible profiles return 404. |
| GET `/lawyer/reviews` | Active Lawyer. Same safe published page for the signed-in Lawyer only. |
| GET `/lawyer/reviews/statistics` | Active Lawyer. Own statistics object below. |
| GET `/lawyer/dashboard` | Existing counters plus `reviewStatistics` containing the same object. |

All review pages use `pageNumber=1` and `pageSize=20` by default, maximum 100 per page. Optional filters are `rating` (1–5) and `withCommentOnly=true`. Use `sort=Newest` (default), `Oldest`, `HighestRating` or `LowestRating`. Ordering includes a stable ID tie-breaker. Example `GET /api/v1/public/lawyers/{lawyerId}/reviews?rating=4&withCommentOnly=true&sort=Newest&pageSize=10`.

```json
{
  "items": [{
    "id": "22222222-2222-4222-8222-222222222222",
    "reviewerDisplayName": "Anonymous Client",
    "rating": 4,
    "comment": "Very clear advice.",
    "createdOnUtc": "2026-12-31T09:00:00Z",
    "isVerifiedConsultation": true
  }],
  "pageNumber": 1, "pageSize": 10, "totalItems": 1, "totalPages": 1,
  "hasPreviousPage": false, "hasNextPage": false
}
```

The Arabic anonymous label is عميل مجهول. A masked name can appear as Mohamed A. or محمد أ.

```json
{
  "averageRating": 4.3, "reviewsCount": 3,
  "confirmedBookingsCount": 8, "completedConsultationsCount": 6,
  "ratingDistribution": {"fiveStarCount": 1, "fourStarCount": 2, "threeStarCount": 0, "twoStarCount": 0, "oneStarCount": 0}
}
```

Only published, non-deleted reviews contribute. The display mean rounds to one decimal and is null when unrated. Confirmed bookings count Approved plus Completed. Completed counts only Completed. Both include registered and Guest history. Review actions never change booking totals.

Search retains `searchText`, `governorateId`, `cityId`, `areaId`, `specializationId` and pagination. Optional `minimumRating` is an integer from 1 through 5. It excludes unrated Lawyers and compares exact inputs before rounding. Example `GET /api/v1/public/lawyers?minimumRating=4&sort=HighestRated&pageNumber=1&pageSize=20`. `Default` keeps name order. `HighestRated` uses the high precision mean descending, then review count descending with unrated profiles last. `MostReviewed`, `MostBooked` and `MostCompletedConsultations` each use the corresponding descending counter. All end with profile ID.

## Administration

Use SuperAdmin or an Admin with `Reviews.View`. Additional grants are shown below. No ordinary role gets the new permissions automatically.

| Method and route | Result |
|---|---|
| GET `/admin/reviews` | Paginated administrative rows. Includes deleted rows by default. Use `isDeleted=false` for the active queue. |
| GET `/admin/reviews/statistics` | `totalReviewsCount` for all non-deleted rows, `pendingApprovalCount`, `publishedCount`, `rejectedCount`, `hiddenCount` and separate `deletedCount`. |
| GET `/admin/reviews/{reviewId}` | Administrative row with current version and moderation metadata. |
| GET `/admin/reviews/{reviewId}/history` | Paginated revisions, newest first. Send only page number and size. |
| GET `/admin/reviews/{reviewId}/reviewer` | Requires `Reviews.ViewReviewerIdentity` as well. Returns `clientProfileId` and `fullName`. Keep these fields out of public display and analytics. |
| POST `/admin/reviews/{reviewId}/{action}` | Requires `Reviews.Moderate` as well. Use `approve`, `reject`, `hide`, `restore` or `reconsider`. Returns an updated administrative row. |

The queue supports the review page parameters plus `lawyerId`, `lawyerName`, `status`, `fromUtc`, `toUtc`, `hasComment` and `isDeleted`. Dates bound creation inclusively. Send UTC timestamps. Use either `hasComment` or `withCommentOnly` to avoid contradictory filters.

Administrative rows include `id`, `lawyerId`, `lawyerDisplayName`, `reviewerDisplayName`, `rating`, `comment`, `identityMode`, `status`, `createdOnUtc`, `updatedOnUtc`, `firstPublishedOnUtc`, `publishedOnUtc`, `moderatedOnUtc`, `moderatedByUserId`, `moderationReason`, `isDeleted`, `deletedOnUtc` and `rowVersion`. History contains `action`, `previousStatus`, `status`, `rating`, `comment`, `identityMode`, `moderatorId`, `reason`, `changedOnUtc` and `correlationId`.

Example `POST /api/v1/admin/reviews/{reviewId}/hide`

```json
{"rowVersion":"AAAAAAAAB9E=", "reason":"The comment includes private contact details."}
```

A plain text reason of at most 1,000 characters is required for rejection and hiding. Other actions may omit it. Never moderate solely for a low rating or negative opinion. Moderators cannot change review content or restore Client-deleted records.

## Failures, notifications and accounts

Use the existing ProblemDetails `errors[].code`. Validation codes may have a `Validation.` prefix.

| HTTP | Handling |
|---|---|
| 400 or 422 | Check binding, `Review.InvalidRating`, `Review.InvalidIdentityMode`, `Review.CommentTooLong`, `Review.InvalidRowVersion`, `Review.ModerationReasonRequired` and `Review.ReasonTooLong`. |
| 401 or 403 | Sign in with the eligible role, check grants and follow the existing agreement flow if required. |
| 404 | `Review.NotFound` or `Review.ConsultationNotFound` also protects resources owned by another Client. |
| 409 | `Review.AlreadyExists`, `Review.ConsultationNotCompleted`, `Review.AlreadyDeleted`, `Review.EditWindowExpired`, `Review.InvalidStatusTransition` or `Review.ConcurrentModification`. Refresh on a persistence concurrency conflict. Escalate `LawyerStatistics.InconsistentState` for reconciliation. |
| 429 | `Review.RateLimitExceeded`. Wait for the server retry interval. |

The registered Client completion email includes a review invitation. Guest completion mail has no invitation. Approval, rejection and hiding notify the Client, with the reason on rejection or hiding. The Lawyer receives one notification on first publication. Edits, restoration and republication do not repeat it. No historical or reminder campaign runs.

Client deactivation leaves published contributions intact. Lawyer deactivation or suspension hides public access. Reactivation still requires public eligibility. The [account lifecycle guide](AVK_P2_ACCOUNT_LIFECYCLE_API_GUIDE.md) explains the isolated management bearer and deletion policy.

## Deployment and reconciliation

Drain old writers and apply `20261231114203_AccountLifecycle` then `20261231154647_LawyerReviewsAndStatistics`. Run the existing permission catalog seeder before granting access. Backfill covers all profiles and historical requests. No production migration is performed by this change. Keep the existing outbox worker enabled.

An authorized SQL operator can run the following commands. Replace the example UUID with the target profile. Omission of `Apply` checks only. The returned count describes detected differences before any requested repair.

```sql
EXEC dbo.ReconcileLawyerStatistics @LawyerProfileId='33333333-3333-4333-8333-333333333333';
EXEC dbo.ReconcileLawyerStatistics @LawyerProfileId='33333333-3333-4333-8333-333333333333', @Apply=1;
EXEC dbo.ReconcileLawyerStatistics @All=1;
EXEC dbo.ReconcileLawyerStatistics @All=1, @Apply=1;
```

The procedure locks affected statistics keys before reading source rows. A full run can block writers, so schedule it outside peak traffic. Verify a second check reports zero differences. Do not grant maintenance rights to API consumers. Downgrading drops review and history data. Back up before migration.
