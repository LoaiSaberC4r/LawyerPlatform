# Lawyer and Client account lifecycle

All paths below start with `/api/v1`. Use HTTPS, `Authorization: Bearer <token>` and `Accept-Language: en` or `ar`. Avoid caching responses. Never log bearer values, OTPs or credentials.

## Sign in and choose a session

`POST /auth/login` still accepts `{"userNameOrEmail":"owner@example.test","password":"<password>"}`. Active login and mandatory password change remain unchanged. A valid inactive owner receives HTTP 200 with these fields alongside the existing password metadata.

```json
{
  "sessionType": "AccountManagement",
  "accountStatus": "Inactive",
  "role": "Lawyer",
  "tokenType": "Bearer",
  "managementToken": "<short-lived JWT>",
  "expiresOnUtc": "2027-01-01T12:15:00Z"
}
```

Branch on `sessionType` before reading `accessToken`. The limited response omits the access token. Keep the management token separate and send it only to the permitted routes below. It has no application role. The API has no refresh grant. Sign in again after expiry or a successful transition. A suspended owner gets no session. An inactive owner who receives `Account.PasswordChangeRequired` must complete existing forgot-password recovery and log in again. Resetting credentials preserves restrictions and invalidates pending challenges.

| Method and path | Required session | Success |
|---|---|---|
| GET /account/lifecycle | Active owner or AccountManagement | 200 with the current actions |
| POST /account/deactivate | Active owner | 204, clear all local session data |
| POST /account/reactivate | AccountManagement, Self origin | 204, sign in again |
| POST /account/hard-delete/request-otp | AccountManagement, no history | 200 with challenge metadata |
| POST /account/hard-delete/confirm | AccountManagement, eligible account and valid email code | 204, clear all local data |

Only confirmation takes a body. Never send an account ID, profile ID or destination email. The server resolves ownership from the session. Send no body on the other requests.

Example lifecycle response after self-deactivation with a completed consultation

```json
{
  "accountStatus": "Inactive",
  "deactivationSource": "Self",
  "canDeactivate": false,
  "canReactivate": true,
  "canHardDelete": false,
  "hasOpenConsultations": false,
  "hasConsultationHistory": true,
  "blockingReasons": ["Lawyer.HasConsultationRequests"]
}
```

Use the flags to present actions. `blockingReasons` explains deletion. Origin is `Self`, `Administration` or null. Only Self permits owner reactivation. New, UnderReview and Approved block deactivation. Lawyers resolve open requests through the existing workflow. Clients wait for a terminal status. Even a Rejected or Completed consultation blocks deletion permanently. All checks run again on submission.

## Permanent deletion

1. After deactivation, log in again and check the lifecycle. Administration origin does allow deletion if eligible.
2. Request a code. An example response is `{"challengeId":"11111111-1111-4111-8111-111111111111","expiresInSeconds":300,"resendAfterSeconds":60}`. Allow resend after the cooldown. Only the latest code for that purpose can be used. Delivery uses the registered email directly after commit. Receipt of metadata does not guarantee SMTP delivery.
3. Explain the irreversible outcome, ask for explicit user intent, then send `{"challengeId":"11111111-1111-4111-8111-111111111111","otp":"012345"}`. Keep the OTP as a string. A 204 confirms database deletion and durable file cleanup scheduling. No new session is issued. Reconcile a timeout before retrying. There is no restore operation.
4. Registration may immediately reuse available identifiers. New accounts require fresh agreements and onboarding. A Lawyer starts in Draft.

## Administration

Use the current `account.rowVersion` from the Client or Lawyer administrative details response (added for Lawyers) in `{"rowVersion":"AAAAAAAAB9E="}`.

- SuperAdmin can `POST /admin/clients/{clientId}/deactivate` or `POST /admin/lawyers/{lawyerId}/deactivate`. Both return 204. There is no delegated deactivation grant.
- `POST /admin/clients/{clientId}/reactivate` now handles suspended or inactive Clients and keeps its 200 response. `POST /admin/lawyers/{lawyerId}/reactivate-account` returns 204 for inactive accounts or a standalone account suspension without changing approval. It cannot lift a professional suspension. These require SuperAdmin or the respective existing Reactivate grant.
- The existing Lawyer `/suspend` and `/reactivate` operations use the **profile** row version and still control professional suspension. A suspension also revokes sessions. Lift suspension before deactivation. Approval completeness rules still apply.
- [SuperAdmin deletion](AVK_P2_3_HARD_DELETE_API_GUIDE.md) keeps both preview versions, explicit confirmation and a non-sensitive reason. It has the same Inactive and no-history requirements, without an owner OTP. No routes were removed.

## Errors and deployment

Read ProblemDetails `errors[].code`. Localized text may vary. Validation errors can carry the `Validation.` prefix.

| HTTP | Codes or action |
|---|---|
| 401 | Invalid credentials, missing, wrong-purpose, expired or revoked bearer, or `AccountLifecycle.InvalidSession`. Sign in again. |
| 403 | `Account.Suspended`, `Account.PasswordChangeRequired`, `AccountLifecycle.SelfReactivationNotAllowed` or missing administrative access. |
| 409 | `AccountLifecycle.OpenConsultationsExist`, `Client.` or `Lawyer.` followed by `HasConsultationRequests` or `HardDeleteRequiresInactiveAccount`, `Account.ConcurrencyConflict` or `HardDelete.ConcurrencyConflict`. Refresh eligibility. |
| 400 / 422 | Bad request, `Account.InvalidStatusTransition`, `AccountDeletion.ChallengeInvalid`, `AccountDeletion.OtpInvalid`, `AccountDeletion.OtpExpired` or `AccountDeletion.OtpAttemptsExceeded`. |
| 429 | `AccountDeletion.OtpResendTooSoon` or `AccountDeletion.RateLimitExceeded`. Respect the retry delay. |

Apply `20261231114203_AccountLifecycle` before deployment with old writers drained. It adds nullable UTC `DeactivatedOnUtc` and integer `DeactivationSource` on `UserAccounts`. No backfill, index or FK changes. Unknown origin remains ineligible for self-reactivation. Existing purposes keep their values. Deletion uses purpose 3 in `PasswordResetChallenges`. Use deployment secrets for JWT signing, password-reset HMAC and SMTP. Keep the existing cleanup worker enabled and monitor failed jobs.

`Authentication:Jwt:ManagementTokenExpirationMinutes` defaults to 15 and is capped by password expiry. Existing `PasswordReset` settings supply six digits, five minutes, five attempts and a 60-second resend delay. `PasswordReset:DeletionRateWindowMinutes` defaults to 15 for the separate per-IP request and confirmation limits of five and 30. Failed verification persists under the account lock. SQL Server holds shared profile/account locks during submission and exclusive locks through lifecycle commits. File deletion follows commit and checks ownership and references. Audit events and agreement evidence survive.

The combined release also requires the [reviews and statistics migration](AVK_LAWYER_REVIEWS_RATINGS_STATISTICS_API_GUIDE.md#deployment-and-reconciliation). Deactivation preserves reviews and statistics. Permanent deletion of an eligible Lawyer includes its statistics row. The management bearer cannot manage reviews.
