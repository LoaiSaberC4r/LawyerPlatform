# Lawyer Platform Source of Truth

## Approved Decision — Lawyer Onboarding Lifecycle

- Lawyer registration creates an active `UserAccount` with the `Lawyer` role and a `Draft` `LawyerProfile` only.
- Professional profile completion occurs after the Lawyer signs in.
- Primary office, legal specializations, and private documents are managed as separate onboarding sections owned by the `LawyerProfile` aggregate.
- Submission for approval is allowed only from `Draft` and `ChangesRequested`.
- SuperAdmin controls approval, rejection, change requests, suspension, and reactivation.
- Permitted edits to an approved profile do not automatically remove approval or trigger automatic reapproval.
- Exact required document types, allowed extensions and MIME types, and file-size limits remain deployment configuration decisions under `LawyerDocuments`.

## Approved Decision — Office Coordinates and Email Branding

- `LawyerOffice` supports optional `Latitude` and `Longitude`; both values must be supplied together or both omitted.
- Coordinates are visible only to the owning Lawyer and SuperAdmin, and are never exposed through public, Client, or Guest API responses.
- Coordinates are not required for profile completion, submission, approval, or public eligibility.
- When a Consultation Request is approved, the requester email may include a Google Maps URL generated from the active primary office coordinates.
- The Google Maps URL is generated at notification preparation time and is not persisted; missing coordinates omit the map section.
- Client and Guest content does not display raw coordinates.
- The human-facing email brand is `Avokatoo`; technical project identifiers remain unchanged.

---

## Approved Later-Phase Decision — Lawyer Consultation Settings

- A Lawyer owns one independently concurrent Consultation Settings aggregate for the `Online` and `Onsite` consultation types.
- Online has the current positive consultation price and its own zero to seven weekly availability periods; Onsite has an independent zero to seven weekly availability periods and no platform price.
- Availability contains at most one working period per `ConsultationType` and `DayOfWeek`; the same day may be configured once for each type, an omitted day is unavailable for that type, and each period requires `StartTime < EndTime`.
- `PreferredAppointmentOnUtc` remains optional for Guest and Client Consultation Requests.
- Guest and Client creation requires a `ConsultationType`; when an appointment is supplied, the backend converts it from UTC into the configured business timezone and requires its local day and time to match availability for that selected type. Start and end boundaries are inclusive.
- Online requests snapshot the current Online consultation price at creation; Onsite requests always have a `null` consultation price.
- When Consultation Settings do not exist, an Onsite contact request without an appointment remains valid; Online requests and all appointment requests are rejected because their required settings are unavailable.
- Later Lawyer price changes never modify old Consultation Requests. Request details always use the historical snapshot, while public Lawyer APIs use the current price.
- Consultation Settings are operational settings with independent optimistic concurrency and do not modify Lawyer approval or public-eligibility state.
- Slots, slot generation, appointment duration, reserved-time detection, and double-booking prevention are not included in this phase. Multiple requests may use the same preferred time.

---

## Approved Post-Baseline Changes — September 2026

1. Consultation request references use `AV-XXXXXX`, where the six-character uppercase suffix is generated cryptographically from `23456789ABCDEFGHJKLMNPQRSTUVWXYZ`. The database unique index remains authoritative, and confirmed reference collisions are retried at most five times before returning `ConsultationRequest.ReferenceNumberConflict`.
2. Guest and Client consultation confirmation emails include the persisted tracking phone, the consultation reference, and the configuration-driven credential-free `FrontendUrls:ConsultationTrackingUrl`. The existing public POST tracking endpoint accepts reference and phone in its body and verifies Guest requests against `GuestPhoneNumber` and Client requests against the persisted account phone while returning the same generic failure for every invalid pair.
3. The supported Lawyer availability uniqueness object is `UX_LawyerAvailabilities_SettingsId_Type_DayOfWeek`; violations map to `Lawyer.DuplicateAvailabilityDay`.
4. Runtime IDs for Governorates, Cities, Areas, and Legal Specializations come from independent SQL Server sequences. Seed maxima were verified as 27, 27008, 270080001, and 18 respectively, so sequence starts are 10000, 100000, 1000000000, and 10000. Sequence gaps are valid and IDs are not display ordering.
5. Admin, Lawyer, and Client dashboards use no-tracking grouped aggregate reads behind an Application abstraction. Response contracts, ownership rules, missing-profile behavior, and zero-state counts are unchanged.
6. Reference-data duplicate checks use scoped, self-excluding targeted specifications for Arabic or English name candidates. Existing unique indexes remain the final concurrency guarantee and preserve stable duplicate-name errors.
7. `DatabaseInitialization:ApplyMigrationsOnStartup` and `DatabaseInitialization:ApplySeedingOnStartup` are independent and both default to `false`. Enabled migration or seeding failures remain fail-fast; when both are enabled migration completes before seeding. Production startup keeps both switches disabled and schema changes are applied once as a controlled deployment operation.

---

## Approved Phase 2.1 Feature 01 — Dynamic Administration and Security

- Persisted account roles are SuperAdmin = 1, Lawyer = 2, Client = 3, and Admin = 4. Guest remains anonymous. Only SuperAdmin provisions administrators from globally unique identities and manages their profile, account lifecycle, credentials, sessions, and roles.
- SuperAdmin may manage administrative roles and their links to the fixed developer catalog. Administrators can have multiple roles. Effective permissions are the distinct supported and active grants from assigned active roles. Permission decisions use committed database state with request-scoped reuse. SuperAdmin requires no role assignment.
- Administrative roles support creation, detail updates, permission replacement, activation, deactivation and assignment reads. Deactivation preserves links. Creation of an administrator requires at least one active role. Existing administrators may have zero roles or retain an inactive assignment.
- Administrators start Active with mandatory first-login password change. Active may transition to Suspended or Inactive, and either may transition back to Active through its corresponding operation. Suspension, deactivation, credential replacement, registered email changes and explicit revocation advance the credential version. Prior sessions remain revoked after activation.
- Admin password change uses authenticated email OTP, including the first-login flow. Anonymous email recovery remains purpose-isolated and can satisfy first login. SuperAdmin resets issue an initial credential and restore mandatory change. Periodic password expiry applies to the existing account roles according to their established behavior.
- The approved Phase 1 administrative business operations can be delegated independently. Private lawyer document content requires the explicit document permission. Administrative account and role management, full catalog and audit reads remain SuperAdmin-only.
- Sensitive mutations persist allowlisted audit records in the same transaction as business writes. SQL Server row versions protect aggregate changes, and role eligibility is checked under transaction locks. Existing OTP challenges are invalidated during migration while their historical records are preserved.

[Technical implementation and deployment](PHASE_2_1_ADMINISTRATION_AND_SECURITY.md) · [API integration guide](PHASE_2_1_ADMIN_RBAC_API_GUIDE.md)

## Approved Phase 2.1 Feature 02 — Business data export

- AVK-P2.1-002 covers independent Lawyers, Clients, and Consultation Requests reports. The fixed schemas have 30, 17, and 26 columns respectively. The three reports support English and Arabic, XLSX and CSV, and 46 optional filter dimensions across the routes.
- Each report requires both its existing View permission and its dedicated Export permission. SuperAdmin uses the existing catalog bypass. Existing Admin role assignments require an explicit export grant.
- The export API supports HTTP and HTTPS in all environments. The request scheme does not select a different export pipeline. Production transport encryption is managed by the hosting layer. Parsed filters reach model binding while downstream request logging and telemetry receive a redacted URL.
- Exports run in the request, with a configurable row limit and bounded generation concurrency. The server persists an administrative audit entry before releasing an authorized file. Historical consultation requests preserve Client or Guest source and omit inaccessible deleted profile details.
- The backend implementation is on the AVK-P2.1-002 working branch. The implementation report records verification and deployment prerequisites. See [API guide](AVK_P2_1_002_API_GUIDE.md) and [implementation report](AVK_P2_1_002_IMPLEMENTATION_REPORT.md).

## Approved Phase 2.2 Feature 03 — Legal Documents Management

- Platform legal documents have four fixed identities. Terms and Conditions, Privacy Policy, and Lawyer Agreement are essential. Refund Policy is optional for this phase. Migration initializes the identities with zero versions.
- Each version has one stable GUID, one sequential per-type number, and Arabic and English titles and sanitized HTML. A blank or incomplete draft is valid. Publication requires both languages with meaningful titles and content, plus a change summary for version numbers above 1.
- A type can have one live draft and one current publication. A new draft copies the current or latest previously published version by default, or a selected previously published version of the same type. With no published source the new draft starts blank. Copies get fresh identity and creation metadata.
- Published content is immutable. Publication replaces the previous current version in the same transaction and uses the same UTC instant to close and open the effective intervals. Only current Refund Policy may be deactivated, with a reason. Restoring historical text requires a new draft and version.
- Soft deletion is limited to live, never-published drafts and keeps the version number consumed. Version rowversion and root revision guard each mutation. Published history and actor IDs are retained.
- Existing Admin RBAC protects all administrative reads and writes. Writes require View and the matching action grant. Every successful mutation writes allowlisted metadata to the administrative audit log in the business transaction.
- Public reads show only current published versions in the requested Arabic or English language, with Arabic fallback, using fresh current-pointer selection. Public metadata lists omit HTML.
- The immutable version IDs and effective intervals are the publication authority for AVK-P2.2-004.

## Approved Phase 2.2 Feature 04 — Digital Agreement Acceptance

- Client registration and each Guest consultation require the current Terms and Conditions and Privacy Policy versions. Lawyer registration also requires the current Lawyer Agreement. Privacy Policy is an acknowledgment of reading. Terms and Conditions and Lawyer Agreement require explicit agreement. Admin and SuperAdmin are exempt. Refund Policy is optional.
- Each affirmative action creates immutable evidence for the exact version and displayed language with actor, source, server UTC time and server correlation identifier. Registration evidence uses the original account identifier as a permanent historical subject. Guest evidence belongs to the server-created request. The API collects no IP address or User-Agent for evidence.
- Registration commits account, profile, evidence and outbox together. Guest creation commits the winning consultation request, its evidence and outbox together. Evidence is retained without automatic deletion or backfilling acceptance events. Phase 2.3 separates historical identity from sign-in. Retention remains subject to legal and privacy review.
- Client and Lawyer compliance is derived from current publications and existing evidence. A changed or previously unaccepted current version requires new action. A retry for already-accepted current versions preserves the original records. Missing required publications block applicable submissions and protected business writes.
- Publication and deactivation synchronize with compliance checks through transaction commit. Protected writes check live compliance, including when an existing token predates a publication. Login, password lifecycle, permitted reads, public browsing and Guest tracking remain available. Lawyer approval, public eligibility and receipt of consultations follow the existing lifecycle.
- Clients and Lawyers can read their own status and paginated metadata history. Administrative reads for selected Lawyer, Client and Guest consultation evidence require both the module View permission and `AgreementAcceptances.View`. No administrative action can accept on behalf of a user.
- Release requires approved bilingual essential publications, controlled migration and permission synchronization, followed by coordinated backend and frontend activation. The checkout records the implementation and its verification.

[API integration guide](AVK_P2_2_004_API_GUIDE.md) · [Implementation report](AVK_P2_2_004_IMPLEMENTATION_REPORT.md)

## Approved Phase 2.2 Feature 05 — Lawyer Document Verification

- Each private Lawyer upload has a distinct ID and starts PendingReview. The required types and upload rules come from `LawyerDocuments` configuration. Multiple files per type remain valid.
- Authorized administrators may verify or reject active files that are PendingReview or LegacyUnreviewed when the profile is PendingApproval, Approved or Suspended. Verification requires available storage. Rejection requires a trimmed plain-text reason of 1–1000 UTF-16 code units. Each decision is final for the file and generates immutable review evidence and one metadata-only administrative audit event in the same transaction.
- Initial approval requires a complete PendingApproval profile, an available verified file for each configured required type and verification and availability of every active file. Submission from Draft or ChangesRequested and reactivation retain their existing completion requirements. Public eligibility and consultation access follow the established lifecycle.
- A rejected file can be corrected in an editable profile by soft-deleting it and uploading a new file. PendingApproval requires a separate request-changes action before owner edits. Approved profiles must retain another active file of a required type. Removing a Verified file of a required type additionally requires an available Verified replacement of the same type. Removing LegacyUnreviewed evidence requires an available Verified or LegacyUnreviewed file of the same type.
- Migration classifies existing Approved and Suspended documents as LegacyUnreviewed and all other existing documents as PendingReview, including soft-deleted rows. File identities, storage keys, approval status and prior status history are preserved. New review evidence begins with an actual review.
- `POST /api/v1/admin/lawyers/{lawyerId}/documents/{documentId}/verify` and `POST /api/v1/admin/lawyers/{lawyerId}/documents/{documentId}/reject` require `Lawyers.View`, `Lawyers.ViewDocuments` and `Lawyers.VerifyDocuments` or `Lawyers.RejectDocuments`, respectively. `GET /api/v1/admin/lawyers/{lawyerId}/documents/verification-history` requires the two View grants and retains evidence for soft-deleted files. The Phase 2.2 catalog contained 46 supported permissions, with role grants assigned explicitly.
- Owner document listing and upload include current decision metadata. The owner profile and Admin Lawyer Details include a derived verification summary. Administrative per-file review details require private-document permission. Reasons and evidence are private, and the relevant responses use `Cache-Control: no-store, private`. Existing agreement enforcement covers owner upload, delete and submission.

[API integration guide](AVK_P2_2_005_API_GUIDE.md) · [Implementation report](AVK_P2_2_005_IMPLEMENTATION_REPORT.md)

## Account lifecycle and permanent deletion (supersedes Phase 2.3 Feature 01 for Lawyers and Clients)

- Active Lawyers and Clients can deactivate only their own accounts. An unrestricted SuperAdmin can deactivate either type. The current permission catalog has no delegated deactivation grant. New, UnderReview and Approved consultations block both routes. Lawyers can reject New or UnderReview and complete Approved using the existing workflow. Clients wait for a terminal state. Rejected and Completed do not block deactivation. Nothing is automatically changed or cancelled.
- A Lawyer owns all requests by lawyer profile ID, including Guest requests. A Client owns only requests with the registered client profile ID. Email and phone matches are irrelevant. Submission locks the Lawyer and optional Client through commit and requires active accounts and the existing public eligibility checks. Lifecycle writes lock the same profile and account keys exclusively before reading consultation history.
- Migration `20261231114203_AccountLifecycle` adds nullable `DeactivationSource` and `DeactivatedOnUtc` to `UserAccounts`. Deactivation records Self or Administration and UTC time. Earlier rows retain null origin and time, which never permits self-reactivation. Disabling or reactivating an owner account advances its credential version. The API uses access JWTs and has no refresh-token endpoint or store. A permanently removed subject fails validation.
- Suspensions remain separate and may proceed with open requests. Existing Clients.Suspend and Lawyers.Suspend grants still govern suspension. Professional suspension of an active Lawyer also suspends the account. An existing suspended approval status remains a restriction even on older rows. The professional reactivation workflow still requires completeness and never activates an inactive account. Clients.Reactivate and Lawyers.Reactivate allow administrative reactivation in their respective modules. Suspended accounts must have the restriction lifted by an authorized administrator before ordinary deactivation.
- After credential verification an inactive owner gets a short-lived AccountManagement JWT with a dedicated audience, scheme and purpose, no application role and no refresh token. It only allows status, self-reactivation and deletion OTP operations. Mandatory password change requires the existing recovery flow first. Recovery never changes account status or origin. Active login remains unchanged.
- Only Self origin permits owner reactivation. Reauthentication is required after any state change. Profiles, personal data, documents, offices, specializations, approval, consultations, reviews and statistics survive both deactivation and reactivation. Inactive Lawyers disappear from public discovery and cannot receive requests. Reactivation restores visibility only through the existing public eligibility specification. It grants no approval. Inactive Clients lose normal access. Anonymous Guest behavior is unchanged.
- Permanent deletion requires **Inactive and zero consultation history**, including terminal and historical records. There is no waiting period or approval request. Previous approvals, rejections, suspensions, administrative actions, uploaded or reviewed documents, profile completeness and audits do not block deletion. A suspended account cannot be deleted. An administratively deactivated owner may delete with the same safeguards as a self-deactivated owner.
- Self deletion requires the management session and a single-use emailed OTP. The challenge hash binds account, challenge, purpose and credential version. Only the registered address receives the code, directly after persistence. Expiry, attempts, cooldown and throttling apply. Wrong attempts commit even on a failed response. Confirmation checks eligibility again inside its transaction. SuperAdmin alone can preview or execute administrative account deletion with explicit confirmation, a non-sensitive reason and current profile and account versions. No OTP is required on that path.
- Account cleanup deletes owned approval and verification details, all document metadata including soft-deleted files, offices, specialization links, availability, settings, profile, challenges and credentials. The separate append-only administrative audit events for decisions and lifecycle changes retain safe actor and target identifiers. Legal subjects, acceptances, consultations, shared lookups and grants survive. Pending account notifications are cancelled. Owner-scoped cleanup jobs commit with deletion. Workers verify references and storage ownership, tolerate missing files and retry transient failures. Files are never removed before commit.
- Immediately after commit the applicable username, email, phone and professional registration number may be reused subject to normal uniqueness. A new registration creates independent account and profile IDs, credentials and agreement evidence. Lawyers start in Draft and must complete onboarding, upload documents and obtain approval again. The current model has no separate national ID or bar-number columns.
- Deactivating a Client leaves their published contributions intact. An eligible Lawyer hard delete explicitly removes its statistics in the same transaction. A legitimate review implies consultation history and therefore blocks account deletion through the history rule.

### Administrator and role deletion

- Existing SuperAdmin-only administrator and role deletion is unchanged. A different inactive or suspended Admin may be removed unless protected business decisions or unclassified actions exist. An inactive administrative role must have no assignments. The existing permission catalog and separate module grants remain in effect.

[Implementation report](AVK_P2_ACCOUNT_LIFECYCLE_IMPLEMENTATION_REPORT.md) · [Backend integration guide](AVK_P2_ACCOUNT_LIFECYCLE_API_GUIDE.md) · [Administrative deletion API](AVK_P2_3_HARD_DELETE_API_GUIDE.md)

## Verified Lawyer reviews, ratings and public statistics

- Only the active registered Client who owns a Completed consultation may review it. All completion dates qualify. A Guest request never becomes eligible by matching contact data, even after registration. One review consumes the consultation for life, including after soft deletion. The same Client can review another completed consultation with the same Lawyer.
- A rating is an integer from 1 to 5. Plain Arabic or English comments are trimmed, limited to 1,000 characters and treated as absent when blank. Stars alone publish immediately. A comment makes the entire review PendingApproval. Only Published, non-deleted reviews contribute to public results and rating statistics.
- Owners may change rating, text and display mode before the original creation time plus three hours. The boundary is exclusive. Changing approved text returns the entire review to PendingApproval immediately. Removing text publishes a rating unless an administrative restriction remains. Editing a Hidden or Rejected review requires approval even if subsequent edits remove all text. An unchanged approved comment keeps its approval when only the rating or display mode changes. The owner may soft-delete at any time. Nobody may restore a deleted review or submit a replacement.
- Anonymous is the default. MaskedName exposes only the first name and the last initial when available. Public and Lawyer lists contain the same six safe fields. The Lawyer can read their own published list, statistics and dashboard. Private routes reject management sessions. Inactive or suspended Lawyers are excluded from public views. Reactivation restores only the usual eligibility and does not reset publication, the editing window or statistics.
- SuperAdmin or an Admin with Reviews.View can read the moderation queue, counters, details, deleted records and revision history. Reviews.Moderate additionally permits approval or rejection of PendingApproval, hiding Published, restoring Hidden, and returning Rejected to PendingApproval. Reject and hide require a reason. A negative rating alone is never a moderation reason. Only Reviews.View plus Reviews.ViewReviewerIdentity unlocks the separate identity view. No moderator can edit content. Append-only revisions contain the reason, timestamp, actor and correlation ID. General audit events reference the revision without copying its text.
- The public review endpoint uses current public profile eligibility, pagination, rating and comment filters, and stable date or rating ordering. Lawyer search and details project one precomputed row. The mean uses RatingSum divided by ReviewsCount, displayed to one decimal or null if unrated. MinimumRating uses the exact inputs. HighestRated orders by the high precision average then count. Other sorts are Default, MostReviewed, MostBooked and MostCompletedConsultations. Details include star distribution.
- Confirmed bookings count Approved and Completed requests. Completions count Completed only. Both include Guest and registered consultations. Profile creation initializes one row. Review and consultation changes apply the difference between old and new contributions under a SQL Server update lock in the originating transaction. Row versions protect writes. The migration backfills all Lawyers with no synthetic reviews or invitations. The internal reconciliation procedure verifies or repairs one Lawyer or all Lawyers under the same locks.
- Registered completion email includes one invitation. The Lawyer gets a single first-publication message. Approval, rejection and hiding notify the Client through the existing bilingual outbox. There are no Guest invitations, mass campaigns or moderator emails. Review content is plain text and private fields stay out of logs.

[Review API and deployment guide](AVK_LAWYER_REVIEWS_RATINGS_STATISTICS_API_GUIDE.md) · [Implementation and verification](AVK_LAWYER_REVIEWS_RATINGS_STATISTICS_IMPLEMENTATION_REPORT.md)

## Approved Phase 2.3 Feature 02 — Remaining modules and technical retention

- Individual lawyer document previews, deleted listings and permanent deletions remain SuperAdmin-only. Match the lawyer and document IDs together. Only soft-deleted PendingReview documents without verification or protected decision evidence qualify. Queue file cleanup with the separate lawyer storage owner. Referenced files remain protected.
- SuperAdmin or an active, unrestricted Admin with both module View and HardDelete permissions may preview and delete eligible governorates, cities, areas, legal specializations and contact inquiries. Legal draft listing, preview and deletion require SuperAdmin or both LegalDocuments.View and LegalDocuments.HardDeleteDraft. The six existing destructive permissions require explicit assignment.
- Locations must be inactive without offices or children of any status. Specializations must be inactive with no lawyer links or consultations. Never cascade into business records. Drafts require prior soft deletion, no publication and no references. Preserve publication pointers, evidence and monotonic version numbers.
- Inquiries support direct deletion with rowversion and scoped notification cancellation. Operators must review external holds before deletion. There is no persisted hold mechanism. Already dispatched email cannot be recalled.
- Each command requires current authorization, a fresh row version, explicit confirmation and a non-sensitive reason. Physical deletion, one append-only audit and any cancellation or cleanup job commit atomically. A successful response may precede physical file cleanup.
- Technical retention is globally off with dry run selected. Defaults are seven days for unusable challenges and 30 days for sent mail and completed cleanup jobs. Reviewed failed mail (90 days), terminal cancelled mail (30 days) and temporary uploads (minimum 24 hours) require separate opt-in. Preserve message replay hashes, unresolved cleanup jobs, protected business evidence and all administrative audits. The independent file cleanup worker processes committed jobs while hosted.

[Implementation and deployment](AVK_P2_3_002_IMPLEMENTATION_REPORT.md) · [All 24 API operations](AVK_P2_3_HARD_DELETE_API_GUIDE.md)

## Approved Phase 2.3 Feature 07 — Social media and YouTube management

- The fixed platforms in initial order are Facebook, Instagram, YouTube, LinkedIn, TikTok, X, WhatsApp, Telegram and Snapchat. Each has a permanent ID and starts inactive with a null URL. YouTube is a link only. There is no creation, deletion or identity change.
- A configured URL must be absolute HTTP or HTTPS, up to 2048 characters after trimming. Blank input clears an inactive link. Any domain is allowed and no external verification occurs. Activation requires a URL. Deactivation can retain the URL and always preserves position.
- `GET /api/v1/admin/social-media-links` returns all nine records and their row versions. `PUT /api/v1/admin/social-media-links/{id}` replaces the URL and activation state. `PUT /api/v1/admin/social-media-links/reorder` atomically assigns all nine unique positions 1–9, including inactive records. Updates require the current version and reordering requires every version.
- SuperAdmin has catalog access. Delegated administrative reads require `SocialMedia.View` and writes also require `SocialMedia.Update`. No grants are automatic. Each actual change commits with one administrative audit entry excluding raw URLs. No-ops and rejected requests leave data and audit unchanged.
- Anonymous `GET /api/v1/public/social-media-links` returns only active links in stored order, preserving gaps, or an empty array. Both lists use one uncached, no-tracking database projection and responses prohibit storage.

[API guide](AVK_P2_3_007_API_GUIDE.md) · [Implementation and deployment](AVK_P2_3_007_IMPLEMENTATION_REPORT.md)
