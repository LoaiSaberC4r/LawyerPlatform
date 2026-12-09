# AVK-P2.2-003 Legal Documents API guide

All routes are under `/api/v1`. Document types are `TermsAndConditions`, `PrivacyPolicy`, `LawyerAgreement`, and `RefundPolicy`. Route type and history status names are case-insensitive. Responses use the canonical names. Numeric names are invalid. All IDs are GUIDs, timestamps are UTC ISO 8601, and concurrency tokens encode eight bytes in Base64.

## Administrative routes

An active administrative session is required. SuperAdmin follows the existing bypass. An Admin needs every permission listed for the action, drawn from the union of their active roles. The catalog sync adds definitions without granting them to existing administrators.

| Method | Path | Permissions | Success |
| --- | --- | --- | --- |
| GET | `/admin/legal-documents` | `LegalDocuments.View` | 200 |
| GET | `/admin/legal-documents/{documentType}/versions` | View | 200 |
| GET | `/admin/legal-documents/{documentType}/versions/{versionId}` | View | 200 |
| POST | `/admin/legal-documents/{documentType}/versions` | View + `LegalDocuments.Create` | 201 and Location |
| PUT | `/admin/legal-documents/{documentType}/versions/{versionId}` | View + `LegalDocuments.Update` | 200 |
| POST | `/admin/legal-documents/{documentType}/versions/{versionId}/publish` | View + `LegalDocuments.Publish` | 200 |
| POST | `/admin/legal-documents/{documentType}/versions/{versionId}/deactivate` | View + `LegalDocuments.Deactivate` | 200 |
| DELETE | `/admin/legal-documents/{documentType}/versions/{versionId}` | View + `LegalDocuments.DeleteDraft` | 204, empty body |

**Type list.** Four rows ordered by type, each with `documentId`, `documentType`, `nameAr`, `nameEn`, `isEssential`, `lastVersionNumber`, nullable `publishedVersion` (`versionId`, `versionNumber`, `publishedOnUtc`), and nullable `draftVersion` (`versionId`, `versionNumber`). A type can have neither current version nor draft and still have prior versions or consumed version numbers.

**History.** Filter with optional `status=Draft|Published|Archived|Deactivated`. Use `pageNumber` (default 1) and `pageSize` (default 20, range 1–100). The resulting offset must fit a 32-bit integer. The paging envelope has `pageNumber`, `pageSize`, `totalItems`, `totalPages`, `items`, `hasPreviousPage`, and `hasNextPage`. Each item includes `versionId`, `documentType`, `versionNumber`, `status`, `titleAr`, `titleEn`, `sourceVersionId`, `createdOnUtc`, `modifiedOnUtc`, `publishedOnUtc`, `effectiveFromUtc`, and `effectiveToUtc`. Results are newest version number first and exclude deleted drafts.

**Detail.** Detail and successful POST/PUT mutations return the history item fields plus `documentId`, `contentAr`, `contentEn`, `changeSummary`, `createdByUserId`, `modifiedByUserId`, `publishedByUserId`, `endedByUserId`, `deactivationReason`, and `rowVersion`. Inapplicable dates, source, actors, and reason are nullable. Titles, HTML and summary can be empty on a draft. Use detail to reload the concurrency token and preview the saved sanitized content.

## Draft and publication workflow

1. POST the versions collection with an empty body, `{}`, or `{"sourceVersionId":"<published-version-guid>"}`. The default source is the current version, then the latest previously published version, then a blank draft. Explicit sources must be previously published versions of the same type. Follow the response Location to retrieve the new draft.
2. PUT a full draft replacement. Missing or null title, HTML, and summary values clear those fields. Use the token returned by the last detail or successful write.

   ```json
   {
     "titleAr": "عنوان للعرض",
     "titleEn": "Illustrative title",
     "contentAr": "<p dir=\"rtl\">محتوى توضيحي.</p>",
     "contentEn": "<p>Illustrative content.</p>",
     "changeSummary": "Illustrative revision",
     "rowVersion": "AAAAAAAAF4E="
   }
   ```

3. POST `/publish` with `{"rowVersion":"AAAAAAAAF4E="}`. Meaningful titles and sanitized text in both languages are required. Every version above 1 also requires a non-blank summary. This includes version 2 when the first draft was deleted. Publication starts immediately. Any prior current version is archived at the same instant and retains its original ID and content.
4. POST `/deactivate` for the current Refund Policy with `{"reason":"Administrative reason","rowVersion":"AAAAAAAAF4E="}`. The reason is trimmed. The draft, if one exists, is still available. The three essential types can be replaced by publication.
5. DELETE a draft with a single strong header `If-Match: "AAAAAAAAF4E="`. Wildcard, weak, multiple, absent, and unquoted tokens are invalid. A stale header returns **409**, the project-specific convention for this endpoint. Standard HTTP If-Match precondition failures typically use 412. A stale body token also returns 409. Reload detail before resubmitting. A deleted draft returns 404, and its version number stays consumed.

Titles support 250 characters each, HTML 100,000 characters per language both before and after sanitization, and summary and reason 1,000 characters each. Character counts use .NET UTF-16 code units. Body-writing routes allow 1,250,000 bytes to accommodate escaped bilingual JSON. Transport size rejection can return 413.

HTML supports paragraphs, line breaks, headings, basic emphasis, lists, block quotes, tables, links, divs, spans, and horizontal rules. Links support absolute HTTP/HTTPS URLs without credentials, up to 2,048 characters. Link titles, direction (`ltr`, `rtl`, `auto`), alignment (`left`, `right`, `center`, `justify`), and cell spans of 1–100 are supported. Unsupported elements and attributes are stripped. The parser caps nesting at 80. Inline CSS, images, media, embedded resources, script, and event attributes are stripped.

For Angular, render the saved HTML using normal sanitized `[innerHTML]` binding. Avoid `bypassSecurityTrustHtml` for this content. Use the saved draft detail as preview. Confirm publication and draft deletion in the UI. After a 409 reload the record and let the administrator review the saved version before retrying.

## Public routes

`GET /public/legal-documents` returns metadata for current publications in fixed type order. Each item contains `documentType`, `versionId`, `versionNumber`, `title`, `language`, `publishedOnUtc`, and `effectiveFromUtc`. The list omits HTML.

`GET /public/legal-documents/{documentType}` adds `content` for the selected language. A supported type without a current version returns 404. Both endpoints allow anonymous access, negotiate `Accept-Language` through the existing localization provider, and fall back to Arabic for missing or unsupported language. The API sends `Cache-Control: no-store` and `Vary: Accept-Language`. Metadata is selected afresh. Server-side cached HTML is keyed by the current immutable version ID and language.

```json
{
  "documentType": "PrivacyPolicy",
  "versionId": "b1000000-0000-4000-8000-000000000002",
  "versionNumber": 2,
  "title": "Illustrative title",
  "content": "<p>Illustrative content.</p>",
  "language": "en",
  "publishedOnUtc": "2026-12-09T12:00:00Z",
  "effectiveFromUtc": "2026-12-09T12:00:00Z"
}
```

## ProblemDetails

Inspect `errors[].code` for program logic and `errors[].message` for localized messages. The envelope also carries the HTTP status, instance and tracing fields. Administrative authorization uses existing 401 and 403 responses. Model binding and standard field validation use the project's common codes.

| HTTP | Codes with the `LegalDocument.` prefix |
| --- | --- |
| 400 | `InvalidType`, `InvalidStatus`, `InvalidSourceVersion`, `IncompleteContent`, `ChangeSummaryRequired`, `DeactivationReasonRequired`, `InvalidRowVersion`, `InvalidHtmlContent`, `ContentTooLarge` |
| 404 | `NotFound`, `VersionNotFound`, `NotPublished` |
| 409 | `DraftAlreadyExists`, `EditNotAllowed`, `DeleteNotAllowed`, `PublishNotAllowed`, `DeactivationNotAllowed`, `ConcurrencyConflict`, `VersionLimitReached` |

Apply `AddLegalDocumentsManagement` and run `dotnet LawyerPlatform.Api.dll --sync-permission-catalog` with the target environment's configuration. Assign the intended grants and publish only content approved by the owner's legal specialist. Agreement acceptance is a separate feature.
