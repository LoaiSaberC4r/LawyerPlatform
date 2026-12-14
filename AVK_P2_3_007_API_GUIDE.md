# AVK-P2.3-007 · Social media links API

Use JSON over the existing v1 API. Send `Authorization: Bearer <access-token>` for administration. Send `Accept-Language: en` or `ar` for localized errors. All responses carry `Cache-Control: no-store`. Reads return arrays without pagination or an envelope.

| Operation | Route | Access | Success |
|---|---|---|---|
| GET | `/api/v1/admin/social-media-links` | View | 200, all nine links |
| PUT | `/api/v1/admin/social-media-links/{id}` | View and Update | 204, empty body |
| PUT | `/api/v1/admin/social-media-links/reorder` | View and Update | 204, empty body |
| GET | `/api/v1/public/social-media-links` | Anonymous | 200, visible links or `[]` |

## Authorization

View means `SocialMedia.View` and Update means `SocialMedia.Update`. Administrative access requires an active account, a current credential version and no mandatory password change. An Admin can combine grants from different active roles. The server rechecks access in the write transaction.

| Actor | Public GET | Admin GET | Both PUTs |
|---|---|---|---|
| SuperAdmin | Yes | Yes | Yes |
| Admin with both grants | Yes | Yes | Yes |
| Admin with View only | Yes | Yes | No |
| Admin with Update only or neither | Yes | No | No |
| Client, Lawyer, Guest or restricted account | Yes | No | No |

## Read the configuration

The fixed platform identifiers in initial order are `Facebook`, `Instagram`, `YouTube`, `LinkedIn`, `TikTok`, `X`, `WhatsApp`, `Telegram` and `Snapchat`. Positions are 1–9. Migration assigns stable GUIDs, null URLs and inactive status. Platform names are case-sensitive response strings in both languages. There are no create or delete operations. YouTube has one link and no video features.

The admin GET returns nine objects sorted by `displayOrder`. Each object has a GUID `id`, string `platform`, nullable string `url`, boolean `isActive`, integer `displayOrder` and string `rowVersion`. One example item follows.

```json
{
  "id": "23070000-0000-4000-8000-000000000001",
  "platform": "Facebook",
  "url": null,
  "isActive": false,
  "displayOrder": 1,
  "rowVersion": "AAAAAAAAB9E="
}
```

The public GET returns only active, configured links, in ascending order with original positions. Each object contains exactly `platform` (string), `url` (non-null string) and `displayOrder` (integer). A new configuration returns HTTP 200 with `[]`. After activation it can look like this.

```json
[
  { "platform": "Instagram", "url": "https://example.org/instagram", "displayOrder": 2 },
  { "platform": "WhatsApp", "url": "https://example.org/contact", "displayOrder": 7 }
]
```

Reads use committed database state across API instances. A request that overlaps a reorder may see the prior complete order.

## Update one link

Send a complete replacement to the GUID route. Supply a nonempty GUID, an explicit boolean `isActive` and the current `rowVersion`. The nullable string `url` is the destination. Omitted, null, empty and whitespace-only URLs clear the field when inactive. To hide a link and retain its destination, send the current URL and `false`. To reactivate, send that URL and `true`. The order is unchanged. Extra fields, including `platform` and `displayOrder`, are rejected.

```json
{ "url": "https://example.org/official?lang=en#about", "isActive": true, "rowVersion": "AAAAAAAAB9E=" }
```

URLs must be well-formed absolute HTTP or HTTPS addresses, at most 2048 characters after trimming. An active link requires a URL. The server preserves the path, query and fragment. Administrators are responsible for destinations. There are no domain restrictions, DNS lookups, redirect checks, ownership checks or outbound requests. Active URLs are public, so avoid credentials and private tokens.

## Reorder all nine links

Send one `items` array of exactly nine objects. Include each current GUID once, each integer `displayOrder` from 1 through 9 once, and the current string `rowVersion` of **every** link, including inactive and unmoved ones. The array sequence is immaterial. This example exchanges the first two positions. Substitute versions from the latest admin GET.

```json
{
  "items": [
    { "id": "23070000-0000-4000-8000-000000000001", "displayOrder": 2, "rowVersion": "AAAAAAAAB9E=" },
    { "id": "23070000-0000-4000-8000-000000000002", "displayOrder": 1, "rowVersion": "AAAAAAAAB9I=" },
    { "id": "23070000-0000-4000-8000-000000000003", "displayOrder": 3, "rowVersion": "AAAAAAAAB9M=" },
    { "id": "23070000-0000-4000-8000-000000000004", "displayOrder": 4, "rowVersion": "AAAAAAAAB9Q=" },
    { "id": "23070000-0000-4000-8000-000000000005", "displayOrder": 5, "rowVersion": "AAAAAAAAB9U=" },
    { "id": "23070000-0000-4000-8000-000000000006", "displayOrder": 6, "rowVersion": "AAAAAAAAB9Y=" },
    { "id": "23070000-0000-4000-8000-000000000007", "displayOrder": 7, "rowVersion": "AAAAAAAAB9c=" },
    { "id": "23070000-0000-4000-8000-000000000008", "displayOrder": 8, "rowVersion": "AAAAAAAAB9g=" },
    { "id": "23070000-0000-4000-8000-000000000009", "displayOrder": 9, "rowVersion": "AAAAAAAAB9k=" }
  ]
}
```

## Concurrency and audit

Treat each `rowVersion` as an opaque canonical Base64 encoding of eight bytes. A stale token rejects the whole operation with 409, even for an otherwise identical request. Reload the admin list after 204 and before reconciling a 409. Avoid blindly retrying a stale order. A valid no-op returns 204 without updating timestamps or tokens and without an audit entry.

A URL change, including a simultaneous visibility change, records `SocialMedia.Updated`. Visibility alone records `SocialMedia.Activated` or `SocialMedia.Deactivated`. Individual entries identify `SocialMediaLink` by GUID and contain platform, URL presence/change flags and activation state. Raw URLs are excluded. A changed order records one `SocialMedia.Reordered` for `SocialMediaLinks` with group ID `23070000-0000-4000-8000-000000000000` and complete old and new positions. The audit commits with the change. Reads and rejected writes create no entries.

## Errors

Use the standard ProblemDetails `status`, `detail`, `traceId` and `errors[].code` / `errors[].message` fields. Branch on codes, since messages are localized. FluentValidation adds the `Validation.` prefix to feature codes.

| HTTP | Meaning or code |
|---|---|
| 400 | Malformed JSON, binding failure, prohibited update fields or omitted required update fields |
| 401 / 403 | Authentication missing, invalid or revoked / insufficient grants or restricted account |
| 404 | `SocialMedia.NotFound` for an unknown update GUID. Non-GUID paths do not match the update route. |
| 409 | `SocialMedia.ConcurrencyConflict` |
| 422 | `SocialMedia.InvalidUrl`, `UrlTooLong`, `UrlRequiredForActivation`, `InvalidRowVersion`, `InvalidDisplayOrder`, `InvalidReorderItemsCount`, `DuplicatePlatformIds`, `DuplicateDisplayOrders` or `InvalidPlatformSelection`, all under `SocialMedia.` |
| 429 / 500 | Rate limit / unexpected failure |

For example, `Validation.SocialMedia.UrlRequiredForActivation` gives “A URL is required to activate this platform.” in English and “يجب إضافة رابط قبل تفعيل هذه المنصة.” in Arabic.

## Deployment prerequisites

Apply `20261214122943_AddSocialMediaManagement` under the controlled deployment process before routing requests to the new backend. Run the existing `--sync-permission-catalog` command and grant access selectively. Synchronization does not grant roles or reset settings. Follow the [deployment checklist](AVK_P2_3_007_IMPLEMENTATION_REPORT.md#controlled-deployment).
