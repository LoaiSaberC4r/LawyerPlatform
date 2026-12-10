# Avokatoo business data export API

| GET route | Required permissions for an Admin | Data columns |
| --- | --- | ---: |
| `/api/v1/admin/lawyers/export` | `Lawyers.View` and `Lawyers.Export` | 30 |
| `/api/v1/admin/clients/export` | `Clients.View` and `Clients.Export` | 17 |
| `/api/v1/admin/consultation-requests/export` | `Consultations.View` and `Consultations.Export` | 26 |

Send an active bearer token. The API serves these exports over HTTP and HTTPS in Development and Production. An Admin can receive the two permissions through separate active roles. SuperAdmin can download all three reports. Session and mandatory password-change rules apply to both. Configure production transport encryption at the hosting layer.

## Query options

- Send `format=xlsx` or `format=csv`. Omit the option for Excel. The server matches either format case-insensitively and rejects an explicitly empty value.
- Send `Accept-Language: ar` or `Accept-Language: en`. English is the export default when no supported language is negotiated. The API uses its existing language negotiation for region and quality preferences.
- Filters are optional. Different dimensions combine with AND. Repeat a query key for OR values within an array. Each array accepts up to 100 supplied values. Duplicate selections count once when matching.
- Use `yyyy-MM-dd` for dates. Dates describe UTC days, including the whole end day. Either bound may be omitted. Values stored as null only match when the corresponding date or price constraint is absent.
- Text search trims surrounding whitespace, treats whitespace-only input as omitted, and matches literal substrings using database comparison rules. Search is limited to 200 characters and exact references to 32. Use the URL client's query-parameter APIs to encode punctuation such as the plus sign in a phone number.
- Numeric bounds are inclusive. Counts and experience must be nonnegative. Prices range from 0 to 9999999999999999.99 and support hundredths. Location and specialization IDs are positive. Selected locations must form one hierarchy. Inactive reference data can be selected when historical records refer to it.
- Results sort by profile registration or request creation descending, then by internal row ID ascending. The server applies every filter before checking the row limit. The default is 10,000 data rows. Beyond the configured limit, narrow the filters and retry. The routes return all matching rows in one file.
- Send canonical enum names. Account status values are `Active`, `Suspended`, `Inactive`. Lawyer approval values are `Draft`, `PendingApproval`, `ChangesRequested`, `Approved`, `Rejected`, `Suspended`. Request status values are `New`, `UnderReview`, `Approved`, `Rejected`, `Completed`. Consultation types are `Online` and `Onsite`. Request sources are `Client` and `Guest`.

### Lawyers (19 filters)

| Query parameter | Type | Match |
| --- | --- | --- |
| `searchText` | string? | FullName OR Email OR PhoneNumber OR ProfessionalRegistrationNumber |
| `approvalStatuses` | LawyerApprovalStatus[]? | Any selected approval status |
| `accountStatuses` | AccountStatus[]? | Any selected account status |
| `governorateId` | int? | Active primary office governorate |
| `cityId` | int? | Active primary office city |
| `areaId` | int? | Active primary office area |
| `specializationIds` | int[]? | Any assigned selected specialization |
| `registrationDateFrom` | DateOnly? | Profile creation lower bound |
| `registrationDateTo` | DateOnly? | Profile creation upper day |
| `approvalDateFrom` | DateOnly? | ApprovedOnUtc lower bound |
| `approvalDateTo` | DateOnly? | ApprovedOnUtc upper day |
| `minimumExperience` | int? | YearsOfExperience >= value |
| `maximumExperience` | int? | YearsOfExperience <= value |
| `onlineConsultationEnabled` | bool? | Exists Online availability = value |
| `onsiteConsultationEnabled` | bool? | Exists Onsite availability = value |
| `minimumConsultationPrice` | decimal? | Stored settings price lower bound |
| `maximumConsultationPrice` | decimal? | Stored settings price upper bound |
| `profileCompletionStatus` | bool? | Exact existing calculated completeness |
| `hasConsultationRequests` | bool? | All-time total requests > 0 equals value |

### Clients (9 filters)

| Query parameter | Type | Match |
| --- | --- | --- |
| `searchText` | string? | FullName OR Email OR PhoneNumber |
| `accountStatuses` | AccountStatus[]? | Any selected status |
| `registrationDateFrom` | DateOnly? | Profile creation lower bound |
| `registrationDateTo` | DateOnly? | Profile creation upper day |
| `hasConsultationRequests` | bool? | FK-linked total > 0 equals value |
| `minimumRequestsCount` | long? | Total count lower bound |
| `maximumRequestsCount` | long? | Total count upper bound |
| `lastRequestDateFrom` | DateOnly? | Max linked request creation lower bound |
| `lastRequestDateTo` | DateOnly? | Max linked request creation upper day |

Clients with no requests match a count range including zero and `hasConsultationRequests=false`. Any last request date constraint excludes them.

### Consultation requests (18 filters)

| Query parameter | Type | Match |
| --- | --- | --- |
| `referenceNumber` | string? | Exact trimmed reference (existing reference comparison semantics) |
| `requesterSearchText` | string? | Current Client or stored Guest name/email/phone |
| `lawyerId` | Guid? | `LawyerProfileId` |
| `statuses` | ConsultationRequestStatus[]? | Any selected current request status |
| `requestSource` | string? | Client or Guest, derived from FK |
| `consultationType` | ConsultationType? | Online or Onsite |
| `specializationIds` | int[]? | Any selected linked specialization ID |
| `governorateId` | int? | Current active primary lawyer office governorate |
| `cityId` | int? | Current active primary lawyer office city |
| `areaId` | int? | Current active primary lawyer office area |
| `creationDateFrom` | DateOnly? | CreatedOnUtc lower bound |
| `creationDateTo` | DateOnly? | CreatedOnUtc upper day |
| `appointmentDateFrom` | DateOnly? | PreferredAppointmentOnUtc lower bound |
| `appointmentDateTo` | DateOnly? | PreferredAppointmentOnUtc upper day |
| `completionDateFrom` | DateOnly? | CompletedOnUtc lower bound |
| `completionDateTo` | DateOnly? | CompletedOnUtc upper day |
| `minimumConsultationPrice` | decimal? | Stored request price lower bound |
| `maximumConsultationPrice` | decimal? | Stored request price upper bound |

### Examples

```http
GET /api/v1/admin/lawyers/export?format=xlsx&approvalStatuses=Approved&approvalStatuses=Draft&governorateId=1&minimumExperience=5
GET /api/v1/admin/clients/export?format=csv&hasConsultationRequests=true&minimumRequestsCount=2
GET /api/v1/admin/consultation-requests/export?requestSource=Guest&consultationType=Online&creationDateFrom=2026-12-01&creationDateTo=2026-12-07
Authorization: Bearer <access_token>
Accept-Language: ar
```

## Download response

| Response header | Meaning |
| --- | --- |
| `Content-Type` | `application/vnd.openxmlformats-officedocument.spreadsheetml.sheet` or `text/csv; charset=utf-8` |
| `Content-Disposition` | Primary attachment name. The server creates it from the report and generation time in UTC. Example `Avokatoo_Lawyers_20261207_134500Z.xlsx`. |
| `Content-Length` | Binary body length in bytes |
| `X-Excel-File-Name`, `X-Excel-Size` | Excel attachment name and byte count |
| `X-Csv-File-Name`, `X-Csv-Size` | CSV attachment name and byte count |
| `Cache-Control` | `no-store, private` on export responses |

The API exposes the attachment and length headers to configured CORS origins. Save the body of a 200 response as a Blob. Excel has two sheets, Summary and Data. CSV has only the ordered data headers and records, with a UTF-8 BOM, comma delimiters and CRLF record endings. An empty result returns a valid attachment with all headers. Excel includes zero summary counts with blank unavailable averages.

Excel stores dates and numbers as typed cells and phone, reference and registration numbers as text. CSV stores UTC ISO timestamps and invariant numbers. To retain leading zeros when importing CSV into a spreadsheet, set phone, reference and registration columns to text. Formula-like text is prefixed with an apostrophe in CSV, including legitimate phone numbers that start with `+`.

### Angular download pattern

```typescript
this.http.get(exportUrl, {
  headers: { 'Accept-Language': language },
  params,
  responseType: 'blob',
  observe: 'response',
}).subscribe({
  next: response => {
    if (!response.body) return;
    const disposition = response.headers.get('Content-Disposition') ?? '';
    const fileName = /filename="?([^";]+)"?/i.exec(disposition)?.[1]
      ?? response.headers.get('X-Excel-File-Name')
      ?? response.headers.get('X-Csv-File-Name')
      ?? (params.get('format')?.toLowerCase() === 'csv' ? 'Avokatoo.csv' : 'Avokatoo.xlsx');
    const url = URL.createObjectURL(response.body);
    const link = document.createElement('a');
    link.href = url;
    link.download = fileName;
    link.click();
    setTimeout(() => URL.revokeObjectURL(url), 0);
  },
  error: async (response: HttpErrorResponse) => {
    const payload = response.error;
    if (payload instanceof Blob && payload.type.includes('json')) {
      const problem = JSON.parse(await payload.text());
      showError(problem.detail ?? problem.title);
    } else {
      showError(response.message);
    }
  },
});
```

### ProblemDetails errors

| HTTP | Common codes or reason |
| ---: | --- |
| 400 | `BusinessExport.InvalidFormat`, `BusinessExport.InvalidFilter`, `BusinessExport.InvalidReference`, `BusinessExport.InvalidLocationHierarchy`, `BusinessExport.RecordLimitExceeded`, `Validation.BusinessExport.InvalidDateRange`, `Validation.BusinessExport.InvalidFilter`, or model-binding validation |
| 401 | Missing, invalid, expired or revoked session |
| 403 | Both effective permissions are required for Admin, with an eligible administrative session. Mandatory password change also returns 403. |
| 429 | `BusinessExport.Busy`. Use `Retry-After` to schedule a retry. |
| 503 | `BusinessExport.GenerationFailed` or `BusinessExport.AuditFailed` |

## Data interpretation

- Profile reports use the recorded profile creation and modification timestamps. Their counters cover all requests linked by profile ID. A client profile's counters exclude guest requests. Lawyer counters include both guest and registered client requests.
- A lawyer's office information comes from the current active primary office. Availability flags indicate configured schedules. The lawyer report shows the stored settings price.
- Consultation reports show current linked client and lawyer information and current reference data. Guest contacts and online prices come from the request. A historical request remains in the report after the linked profile is soft-deleted, with its original source classification and blank inaccessible identity fields. Onsite and missing historical prices are blank.
- Response, decision and completion times are UTC elapsed hours. Missing or negative intervals are blank. Averages include only valid intervals and include genuine zero-hour intervals.

## Fixed column order

### Lawyers

| # | English | Arabic |
| ---: | --- | --- |
| 1 | Full Name | الاسم بالكامل |
| 2 | Email | البريد الإلكتروني |
| 3 | Phone Number | رقم الهاتف |
| 4 | Professional Title | المسمى المهني |
| 5 | Professional Registration Number | رقم القيد المهني |
| 6 | Years of Experience | سنوات الخبرة |
| 7 | Legal Specializations | التخصصات القانونية |
| 8 | Biography | النبذة التعريفية |
| 9 | Governorate | المحافظة |
| 10 | City | المدينة |
| 11 | Area | المنطقة |
| 12 | Detailed Address | العنوان بالتفصيل |
| 13 | Office Phone Number | رقم هاتف المكتب |
| 14 | Online Consultation Enabled | إتاحة الاستشارات الأونلاين |
| 15 | Onsite Consultation Enabled | إتاحة الاستشارات الحضورية |
| 16 | Online Consultation Price | سعر الاستشارة الأونلاين |
| 17 | Account Status | حالة الحساب |
| 18 | Approval Status | حالة الاعتماد |
| 19 | Registration Date (UTC) | تاريخ التسجيل (UTC) |
| 20 | Approval Date (UTC) | تاريخ الاعتماد (UTC) |
| 21 | Last Modified Date (UTC) | تاريخ آخر تعديل (UTC) |
| 22 | Profile Completion Status | حالة اكتمال الملف الشخصي |
| 23 | Total Requests | إجمالي الطلبات |
| 24 | New Requests | الطلبات الجديدة |
| 25 | Under Review Requests | الطلبات قيد المراجعة |
| 26 | Approved Requests | الطلبات المقبولة |
| 27 | Rejected Requests | الطلبات المرفوضة |
| 28 | Completed Requests | الطلبات المكتملة |
| 29 | Online Requests | طلبات الاستشارات الأونلاين |
| 30 | Onsite Requests | طلبات الاستشارات الحضورية |

### Clients

| # | English | Arabic |
| ---: | --- | --- |
| 1 | Full Name | الاسم بالكامل |
| 2 | Email | البريد الإلكتروني |
| 3 | Phone Number | رقم الهاتف |
| 4 | Account Status | حالة الحساب |
| 5 | Registration Date (UTC) | تاريخ التسجيل (UTC) |
| 6 | Last Modified Date (UTC) | تاريخ آخر تعديل (UTC) |
| 7 | Total Requests | إجمالي الطلبات |
| 8 | New Requests | الطلبات الجديدة |
| 9 | Under Review Requests | الطلبات قيد المراجعة |
| 10 | Approved Requests | الطلبات المقبولة |
| 11 | Rejected Requests | الطلبات المرفوضة |
| 12 | Completed Requests | الطلبات المكتملة |
| 13 | Online Requests | الاستشارات الأونلاين |
| 14 | Onsite Requests | الاستشارات الحضورية |
| 15 | First Request Date (UTC) | تاريخ أول طلب (UTC) |
| 16 | Last Request Date (UTC) | تاريخ آخر طلب (UTC) |
| 17 | Distinct Lawyers Count | عدد المحامين المختلفين |

### Consultation requests

| # | English | Arabic |
| ---: | --- | --- |
| 1 | Reference Number | الرقم المرجعي للطلب |
| 2 | Consultation Type | نوع الاستشارة |
| 3 | Legal Specialization | التخصص القانوني |
| 4 | Request Status | حالة الطلب |
| 5 | Request Source | مصدر الطلب |
| 6 | Requester Full Name | اسم مقدم الطلب |
| 7 | Requester Email | البريد الإلكتروني |
| 8 | Requester Phone Number | رقم الهاتف |
| 9 | Lawyer Full Name | اسم المحامي |
| 10 | Lawyer Email | البريد الإلكتروني للمحامي |
| 11 | Lawyer Phone Number | رقم هاتف المحامي |
| 12 | Professional Registration Number | رقم القيد المهني |
| 13 | Governorate | المحافظة |
| 14 | City | المدينة |
| 15 | Area | المنطقة |
| 16 | Consultation Price | سعر الاستشارة |
| 17 | Request Creation Date (UTC) | تاريخ إنشاء الطلب (UTC) |
| 18 | Preferred Appointment Date (UTC) | تاريخ الموعد المطلوب (UTC) |
| 19 | Under Review Date (UTC) | تاريخ بدء المراجعة (UTC) |
| 20 | Approval Date (UTC) | تاريخ الموافقة (UTC) |
| 21 | Rejection Date (UTC) | تاريخ الرفض (UTC) |
| 22 | Completion Date (UTC) | تاريخ اكتمال الاستشارة (UTC) |
| 23 | Last Modified Date (UTC) | تاريخ آخر تعديل (UTC) |
| 24 | First Response Time (Hours) | مدة أول استجابة بالساعات |
| 25 | Decision Time (Hours) | مدة اتخاذ القرار بالساعات |
| 26 | Completion Time (Hours) | مدة إكمال الطلب بالساعات |
