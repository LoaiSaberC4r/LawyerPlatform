using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using ClosedXML.Excel;
using LawyerPlatform.Application.Features.BusinessExports;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Infrastructure.BusinessExports;
using Microsoft.VisualBasic.FileIO;
using Xunit;

namespace LawyerPlatform.UnitTests;

public sealed class BusinessExportWriterTests(ITestOutputHelper output)
{
    private static readonly DateTime Utc = new(2026, 12, 7, 13, 45, 0, DateTimeKind.Utc);
    private static readonly ExportRequestCounts Counts = new(2, 1, 0, 0, 0, 1, 1, 1);
    private static readonly string[] ArabicLawyerSheets = ["01 - الملخص", "02 - بيانات المحامين"];
    private static readonly LawyerExportRow Lawyer = new("=1+2", "lawyer@example.test", "00100",
        "'Title", "00044", 0, "قانون; مدني", " \t=1+2,\"سطر\"\nالتالي", "G", "C", "A", "@address", "+20100",
        true, false, 15.25m, AccountStatus.Inactive, LawyerApprovalStatus.Draft, Utc, null, null, true, Counts);
    private static readonly ClientExportRow Client = new("Client", null, "00101", AccountStatus.Active,
        Utc, null, Counts, Utc, Utc, 1);
    private static readonly ConsultationExportRow Consultation = new("00022", ConsultationType.Onsite, null,
        ConsultationRequestStatus.Completed, ExportRequestSource.Guest, "زائر", null, "+20100", "Lawyer", null, null,
        "00044", null, null, null, null, Utc, null, null, Utc, null, Utc.AddHours(3), null, Utc, Utc);

    private const string LawyerEnglish =
        "Full Name|Email|Phone Number|Professional Title|Professional Registration Number|Years of Experience|Legal Specializations|Biography|Governorate|City|Area|Detailed Address|Office Phone Number|Online Consultation Enabled|Onsite Consultation Enabled|Online Consultation Price|Account Status|Approval Status|Registration Date (UTC)|Approval Date (UTC)|Last Modified Date (UTC)|Profile Completion Status|Total Requests|New Requests|Under Review Requests|Approved Requests|Rejected Requests|Completed Requests|Online Requests|Onsite Requests";
    private const string LawyerArabic =
        "الاسم بالكامل|البريد الإلكتروني|رقم الهاتف|المسمى المهني|رقم القيد المهني|سنوات الخبرة|التخصصات القانونية|النبذة التعريفية|المحافظة|المدينة|المنطقة|العنوان بالتفصيل|رقم هاتف المكتب|إتاحة الاستشارات الأونلاين|إتاحة الاستشارات الحضورية|سعر الاستشارة الأونلاين|حالة الحساب|حالة الاعتماد|تاريخ التسجيل (UTC)|تاريخ الاعتماد (UTC)|تاريخ آخر تعديل (UTC)|حالة اكتمال الملف الشخصي|إجمالي الطلبات|الطلبات الجديدة|الطلبات قيد المراجعة|الطلبات المقبولة|الطلبات المرفوضة|الطلبات المكتملة|طلبات الاستشارات الأونلاين|طلبات الاستشارات الحضورية";
    private const string ClientEnglish =
        "Full Name|Email|Phone Number|Account Status|Registration Date (UTC)|Last Modified Date (UTC)|Total Requests|New Requests|Under Review Requests|Approved Requests|Rejected Requests|Completed Requests|Online Requests|Onsite Requests|First Request Date (UTC)|Last Request Date (UTC)|Distinct Lawyers Count";
    private const string ClientArabic =
        "الاسم بالكامل|البريد الإلكتروني|رقم الهاتف|حالة الحساب|تاريخ التسجيل (UTC)|تاريخ آخر تعديل (UTC)|إجمالي الطلبات|الطلبات الجديدة|الطلبات قيد المراجعة|الطلبات المقبولة|الطلبات المرفوضة|الطلبات المكتملة|الاستشارات الأونلاين|الاستشارات الحضورية|تاريخ أول طلب (UTC)|تاريخ آخر طلب (UTC)|عدد المحامين المختلفين";
    private const string ConsultationEnglish =
        "Reference Number|Consultation Type|Legal Specialization|Request Status|Request Source|Requester Full Name|Requester Email|Requester Phone Number|Lawyer Full Name|Lawyer Email|Lawyer Phone Number|Professional Registration Number|Governorate|City|Area|Consultation Price|Request Creation Date (UTC)|Preferred Appointment Date (UTC)|Under Review Date (UTC)|Approval Date (UTC)|Rejection Date (UTC)|Completion Date (UTC)|Last Modified Date (UTC)|First Response Time (Hours)|Decision Time (Hours)|Completion Time (Hours)";
    private const string ConsultationArabic =
        "الرقم المرجعي للطلب|نوع الاستشارة|التخصص القانوني|حالة الطلب|مصدر الطلب|اسم مقدم الطلب|البريد الإلكتروني|رقم الهاتف|اسم المحامي|البريد الإلكتروني للمحامي|رقم هاتف المحامي|رقم القيد المهني|المحافظة|المدينة|المنطقة|سعر الاستشارة|تاريخ إنشاء الطلب (UTC)|تاريخ الموعد المطلوب (UTC)|تاريخ بدء المراجعة (UTC)|تاريخ الموافقة (UTC)|تاريخ الرفض (UTC)|تاريخ اكتمال الاستشارة (UTC)|تاريخ آخر تعديل (UTC)|مدة أول استجابة بالساعات|مدة اتخاذ القرار بالساعات|مدة إكمال الطلب بالساعات";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExactHeadersMatchInBothFormatsAndLocales(bool ar)
    {
        var context = new ExportContext(ar, Utc, []);
        CheckHeaders(BusinessExportSheets.Lawyers([Lawyer], context), ar ? LawyerArabic : LawyerEnglish, 30);
        CheckHeaders(BusinessExportSheets.Clients([Client], context), ar ? ClientArabic : ClientEnglish, 17);
        CheckHeaders(BusinessExportSheets.Consultations([Consultation], context),
            ar ? ConsultationArabic : ConsultationEnglish, 26);
    }

    [Fact]
    public void ExcelPreservesLiteralTextAndTypesAndHasOnlyTheApprovedSheets()
    {
        var sheet = BusinessExportSheets.Lawyers([Lawyer], new(true, Utc, ["searchText"]));
        var bytes = new BusinessExportWriter().Write(sheet, BusinessExportFormat.Xlsx, Ct);
        using var file = new MemoryStream(bytes);
        using var workbook = new XLWorkbook(file);
        Assert.Equal(ArabicLawyerSheets, workbook.Worksheets.Select(s => s.Name));
        Assert.All(workbook.Worksheets, s => Assert.True(s.RightToLeft));
        var data = workbook.Worksheet(2);
        Assert.Equal(3, data.SheetView.SplitRow);
        Assert.Single(data.Tables);
        Assert.Equal("=1+2", data.Cell("A4").GetString());
        Assert.Equal("'Title", data.Cell("D4").GetString());
        Assert.Equal("00100", data.Cell("C4").GetString());
        Assert.Equal("@", data.Cell("C4").Style.NumberFormat.Format);
        Assert.Equal("قانون; مدني", data.Cell("G4").GetString());
        Assert.Equal(" \t=1+2,\"سطر\"\nالتالي", data.Cell("H4").GetString());
        Assert.Equal("@address", data.Cell("L4").GetString());
        Assert.Equal("+20100", data.Cell("M4").GetString());
        Assert.Equal(XLDataType.Number, data.Cell("P4").DataType);
        Assert.Equal(Utc, data.Cell("S4").GetDateTime());
        Assert.True(data.Cell("T4").IsEmpty());
        Assert.All(data.CellsUsed(), cell => Assert.False(cell.HasFormula));
        using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.DoesNotContain(zip.Entries, entry => entry.FullName.Contains("externalLink", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CsvQuotesFieldsAndNeutralizesSpreadsheetInput()
    {
        var sheet = BusinessExportSheets.Lawyers([Lawyer, Lawyer with { FullName = "\u200e \u0001-1" }], new(false, Utc, []));
        var bytes = new BusinessExportWriter().Write(sheet, BusinessExportFormat.Csv, Ct);
        Assert.True(bytes.AsSpan().StartsWith(Encoding.UTF8.GetPreamble()));
        Assert.EndsWith("\r\n", Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
        using var parser = CsvParser(bytes);
        Assert.Equal(30, parser.ReadFields()!.Length);
        var row = parser.ReadFields()!;
        Assert.Equal(30, row.Length);
        Assert.Equal("'=1+2", row[0]);
        Assert.Equal("00100", row[2]);
        Assert.Equal("00044", row[4]);
        Assert.Equal("قانون; مدني", row[6]);
        Assert.Equal("' \t=1+2,\"سطر\"\nالتالي", row[7]);
        Assert.Equal("'@address", row[11]);
        Assert.Equal("'+20100", row[12]);
        Assert.Equal("15.25", row[15]);
        Assert.Equal("2026-12-07T13:45:00.0000000Z", row[18]);
        Assert.Empty(row[19]);
        Assert.Equal("'\u200e \u0001-1", parser.ReadFields()![0]);
        Assert.True(parser.EndOfData);
    }

    [Fact]
    public void EmptyFilesHaveHeadersAndBlankUnavailableAverages()
    {
        var sheet = BusinessExportSheets.Consultations([], new(false, Utc, []));
        Assert.All(sheet.Summary.Where(metric => metric.Label.StartsWith("Average", StringComparison.Ordinal)),
            metric => Assert.Null(metric.Value));
        Assert.All(sheet.Summary.Where(metric => metric.Format == ExportCellFormat.Percentage),
            metric => Assert.Equal(0m, metric.Value));
        var writer = new BusinessExportWriter();
        using var workbook = new XLWorkbook(new MemoryStream(writer.Write(sheet, BusinessExportFormat.Xlsx, Ct)));
        var data = workbook.Worksheet(2);
        Assert.False(data.RightToLeft);
        Assert.Equal(26, data.Row(3).CellsUsed().Count());
        Assert.Empty(data.Row(4).CellsUsed());
        Assert.True(data.AutoFilter.IsEnabled);
        using var parser = CsvParser(writer.Write(sheet, BusinessExportFormat.Csv, Ct));
        Assert.Equal(26, parser.ReadFields()!.Length);
        Assert.True(parser.EndOfData);
    }

    [Fact]
    public void AveragesUseOnlyValidIntervalsAndIncludeZero()
    {
        var invalid = Consultation with { RespondedOnUtc = Utc.AddSeconds(-1), CompletedOnUtc = null, DecidedOnUtc = null };
        var valid = Consultation with { RespondedOnUtc = Utc.AddMinutes(1) };
        var context = new ExportContext(false, Utc, []);
        var sheet = BusinessExportSheets.Consultations([invalid, valid, Consultation], context);
        Assert.Equal(1, context.InvalidDurations);
        Assert.Equal(1d / 120, sheet.Summary.Single(m => m.Label.StartsWith("Average first", StringComparison.Ordinal)).Value);
        Assert.Null(sheet.Columns[23].Read(invalid));
        Assert.Equal(0d, sheet.Columns[23].Read(Consultation));
        Assert.Null(BusinessExportSheets.ElapsedHours(Utc, null));
    }

    [Fact]
    [Trait("Category", "ExportPerformance")]
    public void MaximumArabicLawyerWorkbookUsesBoundedGeneration()
    {
        var rows = Enumerable.Range(1, 10_000).Select(i => Lawyer with
        {
            FullName = $"المحامي {i}", PhoneNumber = i.ToString("00000000000", CultureInfo.InvariantCulture),
            Biography = string.Concat(Enumerable.Repeat($"نبذة تعريفية عن المحامي ومجالات الخبرة القانونية {i}. ", 90))[..4000],
            Address = "عنوان مكتب المحامي، القاهرة"
        }).ToArray();
        var sheet = BusinessExportSheets.Lawyers(rows, new(true, Utc, []));
        var writer = new BusinessExportWriter();
        using var process = Process.GetCurrentProcess();
        var peakBefore = process.PeakWorkingSet64;
        var stopwatch = Stopwatch.StartNew();
        var bytes = writer.Write(sheet, BusinessExportFormat.Xlsx, Ct);
        stopwatch.Stop();
        process.Refresh();
        output.WriteLine($"XLSX: {stopwatch.Elapsed.TotalSeconds:F2}s, {bytes.Length:N0} bytes, " +
            $"process peak working set {process.PeakWorkingSet64:N0} bytes (before {peakBefore:N0}).");
        Assert.NotEmpty(bytes);
        stopwatch.Restart();
        var csv = writer.Write(sheet, BusinessExportFormat.Csv, Ct);
        stopwatch.Stop();
        process.Refresh();
        output.WriteLine($"CSV: {stopwatch.Elapsed.TotalSeconds:F2}s, {csv.Length:N0} bytes, " +
            $"cumulative process peak working set {process.PeakWorkingSet64:N0} bytes.");
        Assert.True(csv.Length > bytes.Length);
    }

    private static void CheckHeaders<T>(ExportSheet<T> sheet, string headers, int count)
    {
        var expected = headers.Split('|');
        Assert.Equal(count, expected.Length);
        var writer = new BusinessExportWriter();
        using var workbook = new XLWorkbook(new MemoryStream(writer.Write(sheet, BusinessExportFormat.Xlsx, Ct)));
        Assert.Equal(expected, workbook.Worksheet(2).Row(3).CellsUsed().Select(cell => cell.GetString()));
        using var parser = CsvParser(writer.Write(sheet, BusinessExportFormat.Csv, Ct));
        Assert.Equal(expected, parser.ReadFields());
    }

    private static TextFieldParser CsvParser(byte[] bytes)
    {
        var parser = new TextFieldParser(new MemoryStream(bytes), Encoding.UTF8)
        {
            HasFieldsEnclosedInQuotes = true,
            TrimWhiteSpace = false
        };
        parser.SetDelimiters(",");
        return parser;
    }
}
