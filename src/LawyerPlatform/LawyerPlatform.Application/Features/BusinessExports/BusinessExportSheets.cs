using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Domain.Lawyers;

namespace LawyerPlatform.Application.Features.BusinessExports;

internal sealed record ExportContext(bool Arabic, DateTime GeneratedOnUtc, IReadOnlyList<string> Dimensions)
{
    public int InvalidDurations { get; set; }
}

internal static class BusinessExportSheets
{
    public static string[] AppliedDimensions(BusinessExportFilters filters)
        => filters.GetType().GetProperties()
            .Where(property => property.Name != nameof(BusinessExportFilters.Format) &&
                property.GetValue(filters) switch
                {
                    null => false,
                    string text => !string.IsNullOrWhiteSpace(text),
                    Array values => values.Length > 0,
                    _ => true
                })
            .Select(property => char.ToLowerInvariant(property.Name[0]) + property.Name[1..])
            .Order(StringComparer.Ordinal)
            .ToArray();

    public static ExportSheet<LawyerExportRow> Lawyers(IReadOnlyList<LawyerExportRow> rows, ExportContext context)
    {
        var ar = context.Arabic;
        var summary = Common(context, rows.Count,
            "Request counts are all-time and include registered clients and guests.",
            "تشمل أعداد الطلبات جميع الفترات والعملاء المسجلين والزوار.");
        AddBreakdown(summary, ar, rows, r => r.ApprovalStatus, "Approval status", "حالة الاعتماد");
        AddBreakdown(summary, ar, rows, r => r.AccountStatus, "Account status", "حالة الحساب");
        AddRequestTotals(summary, ar, rows.Select(r => r.Counts));
        return new(T(ar, "Avokatoo | Lawyers", "أفوكاتو | المحامون"), SummaryName(ar),
            T(ar, "02 - Lawyers Data", "02 - بيانات المحامين"), ar, LawyerColumns(ar), summary, rows);
    }

    public static ExportSheet<ClientExportRow> Clients(IReadOnlyList<ClientExportRow> rows, ExportContext context)
    {
        var ar = context.Arabic;
        var summary = Common(context, rows.Count,
            "Request counts are all-time and use the registered client profile.",
            "تشمل أعداد الطلبات جميع الفترات وتعتمد على ملف العميل المسجل.");
        AddBreakdown(summary, ar, rows, r => r.AccountStatus, "Account status", "حالة الحساب");
        var withRequests = rows.Count(r => r.Counts.Total > 0);
        summary.Add(new(T(ar, "Clients with requests", "العملاء الذين لديهم طلبات"), withRequests));
        summary.Add(new(T(ar, "Clients without requests", "العملاء الذين ليس لديهم طلبات"), rows.Count - withRequests));
        AddRequestTotals(summary, ar, rows.Select(r => r.Counts));
        return new(T(ar, "Avokatoo | Clients", "أفوكاتو | العملاء"), SummaryName(ar),
            T(ar, "02 - Clients Data", "02 - بيانات العملاء"), ar, ClientColumns(ar), summary, rows);
    }

    public static ExportSheet<ConsultationExportRow> Consultations(
        IReadOnlyList<ConsultationExportRow> rows, ExportContext context)
    {
        var ar = context.Arabic;
        var summary = Common(context, rows.Count,
            "Linked contact details, office and specialization names are current. Guest contact details and online prices are stored with the request. Deleted profile details are blank.",
            "بيانات الاتصال المرتبطة والمكتب وأسماء التخصصات هي البيانات الحالية. تُحفظ بيانات اتصال الزائر وأسعار الاستشارات الأونلاين مع الطلب. تُترك تفاصيل الملفات المحذوفة فارغة.");
        AddBreakdown(summary, ar, rows, r => r.Source, "Request source", "مصدر الطلب");
        AddBreakdown(summary, ar, rows, r => r.Type, "Consultation type", "نوع الاستشارة");
        foreach (var status in Enum.GetValues<ConsultationRequestStatus>())
        {
            var count = rows.Count(r => r.Status == status);
            summary.Add(new(T(ar, "Request status", "حالة الطلب") + " — " + Label(ar, status), count));
            summary.Add(new(T(ar, "Percentage", "النسبة") + " — " + Label(ar, status),
                rows.Count == 0 ? 0m : (decimal)count / rows.Count, ExportCellFormat.Percentage));
        }

        AddAverage(summary, context, rows, r => r.RespondedOnUtc,
            "Average first response (hours, applicable rows)", "متوسط أول استجابة (بالساعات، للصفوف ذات القيمة)");
        AddAverage(summary, context, rows, r => r.DecidedOnUtc,
            "Average decision (hours, applicable rows)", "متوسط اتخاذ القرار (بالساعات، للصفوف ذات القيمة)");
        AddAverage(summary, context, rows, r => r.CompletedOnUtc,
            "Average completion (hours, applicable rows)", "متوسط الإكمال (بالساعات، للصفوف ذات القيمة)");
        return new(T(ar, "Avokatoo | Consultation Requests", "أفوكاتو | طلبات الاستشارات"), SummaryName(ar),
            T(ar, "02 - Consultation Requests Data", "02 - بيانات طلبات الاستشارات"), ar, ConsultationColumns(ar), summary, rows);
    }

    private static List<ExportMetric> Common(ExportContext context, int count, string noteEn, string noteAr)
    {
        var ar = context.Arabic;
        return
        [
            new(T(ar, "Generated on (UTC)", "وقت الإنشاء (UTC)"), context.GeneratedOnUtc, ExportCellFormat.Utc),
            new(T(ar, "Exported rows", "عدد الصفوف المصدّرة"), count),
            new(T(ar, "Language", "اللغة"), T(ar, "English", "العربية")),
            new(T(ar, "Applied filters", "الفلاتر المطبقة"), context.Dimensions.Count == 0
                ? T(ar, "None", "لا توجد") : string.Join(", ", context.Dimensions.Select(dimension => FilterName(ar, dimension)))),
            new(T(ar, "Time zone", "المنطقة الزمنية"), T(ar, "All dates and times use UTC.", "جميع التواريخ والأوقات بالتوقيت العالمي المنسق (UTC).")),
            new(T(ar, "Data notes", "ملاحظات البيانات"), T(ar, noteEn, noteAr))
        ];
    }

    private static string FilterName(bool ar, string dimension) => ar ? dimension switch
    {
        "searchText" or "requesterSearchText" => "البحث",
        "approvalStatuses" => "حالات الاعتماد",
        "accountStatuses" => "حالات الحساب",
        "governorateId" => "المحافظة",
        "cityId" => "المدينة",
        "areaId" => "المنطقة",
        "specializationIds" => "التخصصات",
        "registrationDateFrom" => "تاريخ التسجيل من",
        "registrationDateTo" => "تاريخ التسجيل إلى",
        "approvalDateFrom" => "تاريخ الاعتماد من",
        "approvalDateTo" => "تاريخ الاعتماد إلى",
        "minimumExperience" => "الحد الأدنى للخبرة",
        "maximumExperience" => "الحد الأقصى للخبرة",
        "onlineConsultationEnabled" => "إتاحة الاستشارات الأونلاين",
        "onsiteConsultationEnabled" => "إتاحة الاستشارات الحضورية",
        "minimumConsultationPrice" => "الحد الأدنى لسعر الاستشارة",
        "maximumConsultationPrice" => "الحد الأقصى لسعر الاستشارة",
        "profileCompletionStatus" => "اكتمال الملف الشخصي",
        "hasConsultationRequests" => "وجود طلبات استشارة",
        "minimumRequestsCount" => "الحد الأدنى لعدد الطلبات",
        "maximumRequestsCount" => "الحد الأقصى لعدد الطلبات",
        "lastRequestDateFrom" => "تاريخ آخر طلب من",
        "lastRequestDateTo" => "تاريخ آخر طلب إلى",
        "referenceNumber" => "الرقم المرجعي",
        "lawyerId" => "المحامي",
        "statuses" => "حالات الطلب",
        "requestSource" => "مصدر الطلب",
        "consultationType" => "نوع الاستشارة",
        "creationDateFrom" => "تاريخ إنشاء الطلب من",
        "creationDateTo" => "تاريخ إنشاء الطلب إلى",
        "appointmentDateFrom" => "تاريخ الموعد من",
        "appointmentDateTo" => "تاريخ الموعد إلى",
        "completionDateFrom" => "تاريخ الإكمال من",
        "completionDateTo" => "تاريخ الإكمال إلى",
        _ => dimension
    } : dimension;

    private static void AddBreakdown<TRow, TEnum>(List<ExportMetric> summary, bool ar, IReadOnlyList<TRow> rows,
        Func<TRow, TEnum> select, string en, string arabic) where TEnum : struct, Enum
    {
        foreach (var value in Enum.GetValues<TEnum>())
        {
            summary.Add(new(T(ar, en, arabic) + " — " + Label(ar, value), rows.Count(row => select(row).Equals(value))));
        }
    }

    private static void AddRequestTotals(List<ExportMetric> summary, bool ar, IEnumerable<ExportRequestCounts> counts)
    {
        summary.Add(new(T(ar, "Total linked requests", "إجمالي الطلبات المرتبطة"), counts.Sum(c => c.Total)));
        summary.Add(new(T(ar, "Completed linked requests", "الطلبات المرتبطة المكتملة"), counts.Sum(c => c.Completed)));
    }

    private static void AddAverage(List<ExportMetric> summary, ExportContext context, IReadOnlyList<ConsultationExportRow> rows,
        Func<ConsultationExportRow, DateTime?> select, string en, string ar)
    {
        var average = rows.Select(row =>
        {
            var end = select(row);
            if (end < row.CreatedOnUtc)
            {
                context.InvalidDurations++;
            }

            return ElapsedHours(row.CreatedOnUtc, end);
        }).Average();
        summary.Add(new(T(context.Arabic, en, ar), average, ExportCellFormat.TwoDecimals));
    }

    internal static double? ElapsedHours(DateTime created, DateTime? end)
        => end is { } time && time >= created ? (time - created).TotalHours : null;

    private static string SummaryName(bool ar) => T(ar, "01 - Summary", "01 - الملخص");
    private static string T(bool ar, string en, string arabic) => ar ? arabic : en;
    private static string YesNo(bool ar, bool yes) => yes ? T(ar, "Yes", "نعم") : T(ar, "No", "لا");

    private static string Label(bool ar, object value) => value switch
    {
        AccountStatus.Active => T(ar, "Active", "نشط"),
        AccountStatus.Suspended => T(ar, "Suspended", "معلق"),
        AccountStatus.Inactive => T(ar, "Inactive", "غير نشط"),
        LawyerApprovalStatus.Draft => T(ar, "Draft", "مسودة"),
        LawyerApprovalStatus.PendingApproval => T(ar, "Pending Approval", "بانتظار الاعتماد"),
        LawyerApprovalStatus.ChangesRequested => T(ar, "Changes Requested", "مطلوب تعديلات"),
        LawyerApprovalStatus.Approved => T(ar, "Approved", "معتمد"),
        LawyerApprovalStatus.Rejected => T(ar, "Rejected", "مرفوض"),
        LawyerApprovalStatus.Suspended => T(ar, "Suspended", "معلق"),
        ConsultationRequestStatus.New => T(ar, "New", "جديد"),
        ConsultationRequestStatus.UnderReview => T(ar, "Under Review", "قيد المراجعة"),
        ConsultationRequestStatus.Approved => T(ar, "Approved", "مقبول"),
        ConsultationRequestStatus.Rejected => T(ar, "Rejected", "مرفوض"),
        ConsultationRequestStatus.Completed => T(ar, "Completed", "مكتمل"),
        ConsultationType.Online => T(ar, "Online", "أونلاين"),
        ConsultationType.Onsite => T(ar, "Onsite", "حضوري"),
        ExportRequestSource.Client => T(ar, "Client", "عميل"),
        ExportRequestSource.Guest => T(ar, "Guest", "زائر"),
        _ => string.Empty
    };

    private static ExportColumn<LawyerExportRow>[] LawyerColumns(bool ar) =>
    [
        new(T(ar, "Full Name", "الاسم بالكامل"), ExportCellFormat.General, r => r.FullName),
        new(T(ar, "Email", "البريد الإلكتروني"), ExportCellFormat.General, r => r.Email),
        new(T(ar, "Phone Number", "رقم الهاتف"), ExportCellFormat.Text, r => r.PhoneNumber),
        new(T(ar, "Professional Title", "المسمى المهني"), ExportCellFormat.General, r => r.ProfessionalTitle),
        new(T(ar, "Professional Registration Number", "رقم القيد المهني"), ExportCellFormat.Text, r => r.RegistrationNumber),
        new(T(ar, "Years of Experience", "سنوات الخبرة"), ExportCellFormat.General, r => r.Experience),
        new(T(ar, "Legal Specializations", "التخصصات القانونية"), ExportCellFormat.General, r => r.Specializations, 48),
        new(T(ar, "Biography", "النبذة التعريفية"), ExportCellFormat.General, r => r.Biography, 48),
        new(T(ar, "Governorate", "المحافظة"), ExportCellFormat.General, r => r.Governorate),
        new(T(ar, "City", "المدينة"), ExportCellFormat.General, r => r.City),
        new(T(ar, "Area", "المنطقة"), ExportCellFormat.General, r => r.Area),
        new(T(ar, "Detailed Address", "العنوان بالتفصيل"), ExportCellFormat.General, r => r.Address, 48),
        new(T(ar, "Office Phone Number", "رقم هاتف المكتب"), ExportCellFormat.Text, r => r.OfficePhone),
        new(T(ar, "Online Consultation Enabled", "إتاحة الاستشارات الأونلاين"), ExportCellFormat.General, r => YesNo(ar, r.OnlineEnabled)),
        new(T(ar, "Onsite Consultation Enabled", "إتاحة الاستشارات الحضورية"), ExportCellFormat.General, r => YesNo(ar, r.OnsiteEnabled)),
        new(T(ar, "Online Consultation Price", "سعر الاستشارة الأونلاين"), ExportCellFormat.TwoDecimals, r => r.Price),
        new(T(ar, "Account Status", "حالة الحساب"), ExportCellFormat.General, r => Label(ar, r.AccountStatus)),
        new(T(ar, "Approval Status", "حالة الاعتماد"), ExportCellFormat.General, r => Label(ar, r.ApprovalStatus)),
        new(T(ar, "Registration Date (UTC)", "تاريخ التسجيل (UTC)"), ExportCellFormat.Utc, r => r.CreatedOnUtc, 27),
        new(T(ar, "Approval Date (UTC)", "تاريخ الاعتماد (UTC)"), ExportCellFormat.Utc, r => r.ApprovedOnUtc, 27),
        new(T(ar, "Last Modified Date (UTC)", "تاريخ آخر تعديل (UTC)"), ExportCellFormat.Utc, r => r.ModifiedOnUtc, 27),
        new(T(ar, "Profile Completion Status", "حالة اكتمال الملف الشخصي"), ExportCellFormat.General, r => YesNo(ar, r.ProfileComplete)),
        new(T(ar, "Total Requests", "إجمالي الطلبات"), ExportCellFormat.General, r => r.Counts.Total),
        new(T(ar, "New Requests", "الطلبات الجديدة"), ExportCellFormat.General, r => r.Counts.New),
        new(T(ar, "Under Review Requests", "الطلبات قيد المراجعة"), ExportCellFormat.General, r => r.Counts.UnderReview),
        new(T(ar, "Approved Requests", "الطلبات المقبولة"), ExportCellFormat.General, r => r.Counts.Approved),
        new(T(ar, "Rejected Requests", "الطلبات المرفوضة"), ExportCellFormat.General, r => r.Counts.Rejected),
        new(T(ar, "Completed Requests", "الطلبات المكتملة"), ExportCellFormat.General, r => r.Counts.Completed),
        new(T(ar, "Online Requests", "طلبات الاستشارات الأونلاين"), ExportCellFormat.General, r => r.Counts.Online),
        new(T(ar, "Onsite Requests", "طلبات الاستشارات الحضورية"), ExportCellFormat.General, r => r.Counts.Onsite),
    ];

    private static ExportColumn<ClientExportRow>[] ClientColumns(bool ar) =>
    [
        new(T(ar, "Full Name", "الاسم بالكامل"), ExportCellFormat.General, r => r.FullName),
        new(T(ar, "Email", "البريد الإلكتروني"), ExportCellFormat.General, r => r.Email),
        new(T(ar, "Phone Number", "رقم الهاتف"), ExportCellFormat.Text, r => r.PhoneNumber),
        new(T(ar, "Account Status", "حالة الحساب"), ExportCellFormat.General, r => Label(ar, r.AccountStatus)),
        new(T(ar, "Registration Date (UTC)", "تاريخ التسجيل (UTC)"), ExportCellFormat.Utc, r => r.CreatedOnUtc, 27),
        new(T(ar, "Last Modified Date (UTC)", "تاريخ آخر تعديل (UTC)"), ExportCellFormat.Utc, r => r.ModifiedOnUtc, 27),
        new(T(ar, "Total Requests", "إجمالي الطلبات"), ExportCellFormat.General, r => r.Counts.Total),
        new(T(ar, "New Requests", "الطلبات الجديدة"), ExportCellFormat.General, r => r.Counts.New),
        new(T(ar, "Under Review Requests", "الطلبات قيد المراجعة"), ExportCellFormat.General, r => r.Counts.UnderReview),
        new(T(ar, "Approved Requests", "الطلبات المقبولة"), ExportCellFormat.General, r => r.Counts.Approved),
        new(T(ar, "Rejected Requests", "الطلبات المرفوضة"), ExportCellFormat.General, r => r.Counts.Rejected),
        new(T(ar, "Completed Requests", "الطلبات المكتملة"), ExportCellFormat.General, r => r.Counts.Completed),
        new(T(ar, "Online Requests", "الاستشارات الأونلاين"), ExportCellFormat.General, r => r.Counts.Online),
        new(T(ar, "Onsite Requests", "الاستشارات الحضورية"), ExportCellFormat.General, r => r.Counts.Onsite),
        new(T(ar, "First Request Date (UTC)", "تاريخ أول طلب (UTC)"), ExportCellFormat.Utc, r => r.FirstRequestOnUtc, 27),
        new(T(ar, "Last Request Date (UTC)", "تاريخ آخر طلب (UTC)"), ExportCellFormat.Utc, r => r.LastRequestOnUtc, 27),
        new(T(ar, "Distinct Lawyers Count", "عدد المحامين المختلفين"), ExportCellFormat.General, r => r.DistinctLawyers),
    ];

    private static ExportColumn<ConsultationExportRow>[] ConsultationColumns(bool ar) =>
    [
        new(T(ar, "Reference Number", "الرقم المرجعي للطلب"), ExportCellFormat.Text, r => r.ReferenceNumber),
        new(T(ar, "Consultation Type", "نوع الاستشارة"), ExportCellFormat.General, r => Label(ar, r.Type)),
        new(T(ar, "Legal Specialization", "التخصص القانوني"), ExportCellFormat.General, r => r.Specialization),
        new(T(ar, "Request Status", "حالة الطلب"), ExportCellFormat.General, r => Label(ar, r.Status)),
        new(T(ar, "Request Source", "مصدر الطلب"), ExportCellFormat.General, r => Label(ar, r.Source)),
        new(T(ar, "Requester Full Name", "اسم مقدم الطلب"), ExportCellFormat.General, r => r.RequesterName),
        new(T(ar, "Requester Email", "البريد الإلكتروني"), ExportCellFormat.General, r => r.RequesterEmail),
        new(T(ar, "Requester Phone Number", "رقم الهاتف"), ExportCellFormat.Text, r => r.RequesterPhone),
        new(T(ar, "Lawyer Full Name", "اسم المحامي"), ExportCellFormat.General, r => r.LawyerName),
        new(T(ar, "Lawyer Email", "البريد الإلكتروني للمحامي"), ExportCellFormat.General, r => r.LawyerEmail),
        new(T(ar, "Lawyer Phone Number", "رقم هاتف المحامي"), ExportCellFormat.Text, r => r.LawyerPhone),
        new(T(ar, "Professional Registration Number", "رقم القيد المهني"), ExportCellFormat.Text, r => r.LawyerRegistrationNumber),
        new(T(ar, "Governorate", "المحافظة"), ExportCellFormat.General, r => r.Governorate),
        new(T(ar, "City", "المدينة"), ExportCellFormat.General, r => r.City),
        new(T(ar, "Area", "المنطقة"), ExportCellFormat.General, r => r.Area),
        new(T(ar, "Consultation Price", "سعر الاستشارة"), ExportCellFormat.TwoDecimals, r => r.Price),
        new(T(ar, "Request Creation Date (UTC)", "تاريخ إنشاء الطلب (UTC)"), ExportCellFormat.Utc, r => r.CreatedOnUtc, 27),
        new(T(ar, "Preferred Appointment Date (UTC)", "تاريخ الموعد المطلوب (UTC)"), ExportCellFormat.Utc, r => r.AppointmentOnUtc, 27),
        new(T(ar, "Under Review Date (UTC)", "تاريخ بدء المراجعة (UTC)"), ExportCellFormat.Utc, r => r.UnderReviewOnUtc, 27),
        new(T(ar, "Approval Date (UTC)", "تاريخ الموافقة (UTC)"), ExportCellFormat.Utc, r => r.ApprovedOnUtc, 27),
        new(T(ar, "Rejection Date (UTC)", "تاريخ الرفض (UTC)"), ExportCellFormat.Utc, r => r.RejectedOnUtc, 27),
        new(T(ar, "Completion Date (UTC)", "تاريخ اكتمال الاستشارة (UTC)"), ExportCellFormat.Utc, r => r.CompletedOnUtc, 27),
        new(T(ar, "Last Modified Date (UTC)", "تاريخ آخر تعديل (UTC)"), ExportCellFormat.Utc, r => r.ModifiedOnUtc, 27),
        new(T(ar, "First Response Time (Hours)", "مدة أول استجابة بالساعات"), ExportCellFormat.TwoDecimals, r => ElapsedHours(r.CreatedOnUtc, r.RespondedOnUtc)),
        new(T(ar, "Decision Time (Hours)", "مدة اتخاذ القرار بالساعات"), ExportCellFormat.TwoDecimals, r => ElapsedHours(r.CreatedOnUtc, r.DecidedOnUtc)),
        new(T(ar, "Completion Time (Hours)", "مدة إكمال الطلب بالساعات"), ExportCellFormat.TwoDecimals, r => ElapsedHours(r.CreatedOnUtc, r.CompletedOnUtc)),
    ];
}
