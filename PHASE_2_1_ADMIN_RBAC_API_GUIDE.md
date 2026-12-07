# Phase 2.1 administrator API guide

All paths below use the `/api/v1` prefix. Send `Authorization: Bearer <access-token>` for authenticated requests and `Accept-Language: en` or `ar` for localized ProblemDetails. Use the machine-readable error code for UI decisions. OpenAPI is served at `/swagger/v1/swagger.json`.

## Session and navigation

| Endpoint | Authorization | Request | Success |
| --- | --- | --- | --- |
| `POST /auth/login` | Anonymous | `userNameOrEmail`, `password` | 200 with the bearer token, token expiry, role, and password lifecycle fields |
| `GET /auth/me` | SuperAdmin or Admin with any required password change completed | No body or target account ID | 200 with current identity, roles, and permission codes. The response is marked no-store |
| `POST /auth/change-password` | Authenticated | `currentPassword`, `newPassword` | 200 with the updated auth token for SuperAdmin, Lawyer, and Client. Admin receives 403 with `Auth.OtpVerificationRequired` |
| `POST /auth/change-password/request-otp` | Active Admin, including a restricted token | `currentPassword` | 202 with `requestId`, `expiresInSeconds`, `resendAfterSeconds` |
| `POST /auth/change-password/verify-otp` | Active Admin, including a restricted token | `requestId`, `otp` as a string. The default length is six digits | 200 with `changeToken`, `expiresInSeconds` |
| `POST /auth/change-password/confirm` | Active Admin, including a restricted token | `requestId`, `changeToken`, `newPassword`, `confirmPassword` | 200 with `passwordChanged: true` and `requiresLogin: true` |
| `POST /auth/forgot-password/request-otp` | Anonymous | `email` | 202 with the same metadata shape for eligible, unknown, inactive, or cooldown-limited accounts |
| `POST /auth/forgot-password/verify-otp` | Anonymous | `requestId`, `otp` | 200 with `resetToken`, `expiresInSeconds` |
| `POST /auth/forgot-password/reset` | Anonymous | `requestId`, `resetToken`, `newPassword`, `confirmPassword` | 200 with `passwordReset: true`. Sign in with the new password |

For a first-login Admin, direct the session to the password-change flow when `passwordChangeRequired` is true. Collect the current password, request the OTP, collect the code from the administrator, and confirm the new password with the single-use token. Keep the challenge ID and token in transient UI state. Clear all local authentication state on success and sign in with the new password. For voluntary changes use the same three endpoints with the normal Admin JWT. For recovery start with the registered email and follow the separate forgot-password routes. Successful recovery also completes the first-login requirement.

```json
{
  "accessToken": "<restricted-access-token>",
  "tokenType": "Bearer",
  "expiresOnUtc": "2026-12-07T10:10:00Z",
  "role": "Admin",
  "isFirstLogin": true,
  "passwordChangedOnUtc": "2026-12-07T10:00:00Z",
  "passwordExpiresOnUtc": null,
  "passwordExpired": false,
  "passwordChangeRequired": true,
  "passwordChangeReason": "FirstLogin"
}
```

A normal Admin session has `isFirstLogin: false`, `passwordChangeRequired: false`, and `passwordChangeReason: "None"`. The existing Lawyer, Client, and SuperAdmin password expiry rules still apply. OTP and token lifetimes come from response metadata. The standard defaults are five minutes for the OTP, one minute before resend, and ten minutes for the change or reset token.

```json
{"requestId":"22222222-2222-4222-8222-222222222222","expiresInSeconds":300,"resendAfterSeconds":60}
```

```json
{"requestId":"22222222-2222-4222-8222-222222222222","changeToken":"<single-use-token>","newPassword":"<new-password>","confirmPassword":"<new-password>"}
```

Use `GET /auth/me` after sign-in and when navigation needs refreshed access. Show administrative account, role, catalog, and audit screens only to SuperAdmin. Check the exact code for each business action. A grant for an action and a grant to view its page are independent. When a business request returns 403, refresh `/auth/me` to update the UI. When a request returns 401, clear the local session and require sign-in. The API independently authorizes every request.

```json
{
  "userAccountId": "33333333-3333-4333-8333-333333333333",
  "administratorId": "44444444-4444-4444-8444-444444444444",
  "fullName": "Example Administrator",
  "userName": "example.admin",
  "email": "admin@example.test",
  "role": "Admin",
  "accountStatus": "Active",
  "hasFullAccess": false,
  "hasAdministrativeAccess": true,
  "roles": [{"id":"55555555-5555-4555-8555-555555555555","nameAr":"إدارة المحامين","nameEn":"Lawyer management","isActive":true}],
  "permissions": ["Lawyers.View", "Lawyers.Approve"]
}
```

SuperAdmin receives both access flags as true, null profile fields where no administrator profile exists, and all supported business permission codes. An Admin without effective permissions can sign in and read their own access metadata. Their `hasAdministrativeAccess` is false and `permissions` is empty.

## SuperAdmin management endpoints

For lists, `pageNumber` defaults to 1 and `pageSize` defaults to 20 with a maximum of 100. The response has `pageNumber`, `pageSize`, `totalItems`, `totalPages`, `items`, `hasPreviousPage`, and `hasNextPage`. Use ISO 8601 timestamps for audit filters. Status values are `Active`, `Suspended`, and `Inactive`.

| Method and path | Parameters or body | Success |
| --- | --- | --- |
| `POST /admin/administrators` | `fullName`, `userName`, `email`, `phoneNumber`, `initialPassword`, `confirmPassword`, `roleIds` | 201 with details and a Location header |
| `GET /admin/administrators` | `searchText`, `status`, `roleId`, pagination | 200 paged administrator summaries |
| `GET /admin/administrators/{id}` | Profile ID | 200 administrator details |
| `PUT /admin/administrators/{id}` | `fullName`, `userName`, `email`, `phoneNumber`, `rowVersion` | 204 |
| `PUT /admin/administrators/{id}/roles` | `roleIds`, `rowVersion` | 204 |
| `POST /admin/administrators/{id}/activate` | `rowVersion`, optional `reason` | 204 from Inactive |
| `POST /admin/administrators/{id}/deactivate` | `rowVersion`, required `reason` | 204 from Active |
| `POST /admin/administrators/{id}/suspend` | `rowVersion`, required `reason` | 204 from Active |
| `POST /admin/administrators/{id}/reactivate` | `rowVersion`, optional `reason` | 204 from Suspended |
| `POST /admin/administrators/{id}/reset-password` | `initialPassword`, `confirmPassword`, `rowVersion` | 204, next login requires a password change |
| `POST /admin/administrators/{id}/revoke-sessions` | `rowVersion`, optional `reason` | 204 |
| `POST /admin/roles` | `nameAr`, `nameEn`, optional `descriptionAr` and `descriptionEn`, `permissionIds` | 201 with details and a Location header |
| `GET /admin/roles` | `searchText`, `isActive`, pagination | 200 paged role summaries with assigned administrator and permission counts |
| `GET /admin/roles/{id}` | Role ID | 200 role details with current assignments, including inactive permission definitions |
| `PUT /admin/roles/{id}` | `nameAr`, `nameEn`, optional descriptions, `rowVersion` | 204 |
| `PUT /admin/roles/{id}/permissions` | `permissionIds`, `rowVersion` | 204 |
| `POST /admin/roles/{id}/activate` | `rowVersion` | 204 |
| `POST /admin/roles/{id}/deactivate` | `rowVersion` | 204 |
| `GET /admin/roles/{id}/administrators` | `searchText`, `status`, pagination | 200 paged administrator summaries |
| `GET /admin/permissions` | No body | 200 permission groups with module code, Arabic and English names, and ordered definitions |
| `GET /admin/audit-logs` | `actorUserId`, `actorRole`, `action`, `entityType`, `entityId`, `fromUtc`, `toUtc`, pagination | 200 paged audit summaries |
| `GET /admin/audit-logs/{id}` | Audit ID | 200 audit details with safe `oldValues` and `newValues` objects when available |

An administrator summary contains `id`, `userAccountId`, identity display fields, `status`, `createdOnUtc`, `lastLoginOnUtc`, roles, and `rowVersion`. Details also include the phone number, `isFirstLogin`, `modifiedOnUtc`, and `passwordChangedOnUtc`. A role summary includes both names, `isActive`, the assigned administrator count, total and effective permission counts, timestamps, and `rowVersion`. Role details include optional descriptions and permission objects with `id`, `code`, `module`, bilingual names and descriptions, `isActive`, and `displayOrder`. Audit summaries include actor ID and role, action, affected entity type and ID, timestamp and correlation ID.

Create an administrator with at least one active role. Use an empty `roleIds` array to remove all assignments on an existing administrator. A role replacement may retain an already assigned inactive role. For every role creation or permission replacement, select at least one active permission. Existing retired permission links may be retained alongside active links. Relationship replacement supports up to 100 distinct IDs per request.

```json
{
  "fullName":"Example Administrator",
  "userName":"example.admin",
  "email":"admin@example.test",
  "phoneNumber":"01012345678",
  "initialPassword":"<initial-password>",
  "confirmPassword":"<initial-password>",
  "roleIds":["55555555-5555-4555-8555-555555555555"]
}
```

```json
{"permissionIds":["66666666-6666-4666-8666-666666666666"],"rowVersion":"AAAAAAAAB9E="}
```

Use the exact base64 `rowVersion` from the most recent management read. After a 204, refetch before the next mutation. A 409 concurrency response means the editor should reload the record and reconcile its pending changes. Password, status, contact, and role-assignment updates can all advance an administrator profile's version.

## Delegated Phase 1 endpoints

SuperAdmin may use every operation below. Admin requires its listed permission. Existing paths, filters, and request and response DTOs continue to apply. Private document content requires its own permission. Use the admin document route to download the file.

| Module path | Method and relative path | Permission |
| --- | --- | --- |
| `/admin/dashboard` | `GET /` | `Dashboard.View` |
| `/admin/lawyers` | `GET /` | `Lawyers.View` |
| `/admin/lawyers` | `GET /{lawyerId}` | `Lawyers.View` |
| `/admin/lawyers` | `GET /{lawyerId}/profile-image` | `Lawyers.View` |
| `/admin/lawyers` | `GET /{lawyerId}/documents/{documentId}/content` | `Lawyers.ViewDocuments` |
| `/admin/lawyers` | `POST /{lawyerId}/approve` | `Lawyers.Approve` |
| `/admin/lawyers` | `POST /{lawyerId}/reject` | `Lawyers.Reject` |
| `/admin/lawyers` | `POST /{lawyerId}/request-changes` | `Lawyers.RequestChanges` |
| `/admin/lawyers` | `POST /{lawyerId}/suspend` | `Lawyers.Suspend` |
| `/admin/lawyers` | `POST /{lawyerId}/reactivate` | `Lawyers.Reactivate` |
| `/admin/clients` | `GET /` | `Clients.View` |
| `/admin/clients` | `GET /{clientId}` | `Clients.View` |
| `/admin/clients` | `POST /{clientId}/suspend` | `Clients.Suspend` |
| `/admin/clients` | `POST /{clientId}/reactivate` | `Clients.Reactivate` |
| `/admin/consultation-requests` | `GET /` | `Consultations.View` |
| `/admin/consultation-requests` | `GET /{requestId}` | `Consultations.View` |
| `/admin/consultation-requests` | `PUT /{requestId}/status` | `Consultations.UpdateStatus` |
| `/admin/governorates` | `GET /` | `Governorates.View` |
| `/admin/governorates` | `GET /{id}` | `Governorates.View` |
| `/admin/governorates` | `POST /` | `Governorates.Create` |
| `/admin/governorates` | `PUT /{id}` | `Governorates.Update` |
| `/admin/governorates` | `POST /{id}/activate` | `Governorates.Activate` |
| `/admin/governorates` | `POST /{id}/deactivate` | `Governorates.Deactivate` |
| `/admin/cities` | `GET /` | `Cities.View` |
| `/admin/cities` | `GET /{id}` | `Cities.View` |
| `/admin/cities` | `POST /` | `Cities.Create` |
| `/admin/cities` | `PUT /{id}` | `Cities.Update` |
| `/admin/cities` | `POST /{id}/activate` | `Cities.Activate` |
| `/admin/cities` | `POST /{id}/deactivate` | `Cities.Deactivate` |
| `/admin/areas` | `GET /` | `Areas.View` |
| `/admin/areas` | `GET /{id}` | `Areas.View` |
| `/admin/areas` | `POST /` | `Areas.Create` |
| `/admin/areas` | `PUT /{id}` | `Areas.Update` |
| `/admin/areas` | `POST /{id}/activate` | `Areas.Activate` |
| `/admin/areas` | `POST /{id}/deactivate` | `Areas.Deactivate` |
| `/admin/legal-specializations` | `GET /` | `LegalSpecializations.View` |
| `/admin/legal-specializations` | `GET /{id}` | `LegalSpecializations.View` |
| `/admin/legal-specializations` | `POST /` | `LegalSpecializations.Create` |
| `/admin/legal-specializations` | `PUT /{id}` | `LegalSpecializations.Update` |
| `/admin/legal-specializations` | `POST /{id}/activate` | `LegalSpecializations.Activate` |
| `/admin/legal-specializations` | `POST /{id}/deactivate` | `LegalSpecializations.Deactivate` |
| `/admin/contact-inquiries` | `GET /` | `ContactInquiries.View` |
| `/admin/contact-inquiries` | `GET /{id}` | `ContactInquiries.View` |

## Error handling

| Status | Example codes and expected handling |
| --- | --- |
| 401 | `Common.Unauthorized`, `Account.CurrentPasswordInvalid`. Distinguish rejected current-password input from an invalid session by code |
| 403 | `Common.Forbidden`, `Permission.AccessDenied`, `Account.PasswordChangeRequired`, `Auth.OtpVerificationRequired`, `Account.Suspended`, `Account.Inactive` |
| 404 | `Administrator.NotFound`, `AdministrativeRole.NotFound`, `Permission.NotFound`, `AdministrativeAuditLog.NotFound` |
| 409 | `Administration.ConcurrencyConflict`, `Account.ConcurrencyConflict`, `PasswordReset.ConcurrencyConflict`, `AdministrativeRole.DuplicateNameAr`, `AdministrativeRole.DuplicateNameEn`, `Account.UserNameAlreadyExists`, `Account.EmailAlreadyExists`, `Account.PhoneNumberAlreadyExists` |
| 422 | `Validation.*`, `Administrator.ActiveRoleRequired`, `AdministrativeRole.Inactive`, `AdministrativeRole.PermissionRequired`, `Permission.Inactive`, `Account.InvalidStatusTransition`, `AdministrativeRole.InvalidStatusTransition`, `PasswordReset.OtpInvalidOrExpired`, `PasswordReset.ResetTokenInvalidOrExpired`, `PasswordReset.PasswordMustBeDifferent` |
| 429 | `PasswordReset.RateLimitExceeded` or the endpoint's existing rate-limit code. Honor `Retry-After` when present |

For a consumed, expired, or replaced challenge, request a new OTP after its cooldown. Handle invalid OTPs with a generic message. The API intentionally uses the same error for an inaccessible challenge.
