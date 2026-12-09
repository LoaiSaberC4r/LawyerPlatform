using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using LawyerPlatform.Application.Features.BusinessExports;

namespace LawyerPlatform.Infrastructure.BusinessExports;

internal sealed class BusinessExportWriter : IBusinessExportWriter
{
    private const int HeaderRow = 3;
    private static readonly XLColor Navy = XLColor.FromHtml("#17365D");

    public byte[] Write<T>(ExportSheet<T> sheet, BusinessExportFormat format, CancellationToken cancellationToken)
        => format == BusinessExportFormat.Xlsx ? WriteExcel(sheet, cancellationToken) : WriteCsv(sheet, cancellationToken);

    private static byte[] WriteExcel<T>(ExportSheet<T> sheet, CancellationToken cancellationToken)
    {
        using var workbook = new XLWorkbook();
        workbook.Properties.Title = sheet.Title;
        workbook.Properties.Author = "Avokatoo";

        var summary = AddSheet(workbook, sheet.SummarySheetName, sheet.Title, sheet.Arabic);
        summary.Column(1).Width = 60;
        summary.Column(2).Width = 86;
        summary.Column(2).Style.Alignment.WrapText = true;
        for (var i = 0; i < sheet.Summary.Count; i++)
        {
            var metric = sheet.Summary[i];
            var row = HeaderRow + i;
            summary.Cell(row, 1).Value = metric.Label;
            summary.Cell(row, 1).Style.Font.Bold = true;
            WriteCell(summary.Cell(row, 2), metric.Value, metric.Format);
            if (metric.Value is string text && text.Length > 80)
            {
                summary.Row(row).Height = Math.Min(160, 16 * Math.Ceiling(text.Length / 65d));
            }
        }

        var data = AddSheet(workbook, sheet.DataSheetName, sheet.Title, sheet.Arabic);
        data.SheetView.FreezeRows(HeaderRow);
        data.Row(HeaderRow).Height = 34;
        for (var i = 0; i < sheet.Columns.Count; i++)
        {
            var column = sheet.Columns[i];
            data.Cell(HeaderRow, i + 1).Value = column.Header;
            data.Column(i + 1).Width = column.Width;
            data.Column(i + 1).Style.Alignment.WrapText = true;
            var numberFormat = NumberFormat(column.Format);
            if (numberFormat is not null)
            {
                data.Column(i + 1).Style.NumberFormat.Format = numberFormat;
            }
        }

        for (var i = 0; i < sheet.Rows.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var j = 0; j < sheet.Columns.Count; j++)
            {
                var column = sheet.Columns[j];
                WriteCell(data.Cell(HeaderRow + 1 + i, j + 1), column.Read(sheet.Rows[i]), column.Format);
            }
        }

        var range = data.Range(HeaderRow, 1, HeaderRow + sheet.Rows.Count, sheet.Columns.Count);
        if (sheet.Rows.Count > 0)
        {
            var table = range.CreateTable("AvokatooData");
            table.Theme = XLTableTheme.TableStyleMedium2;
            table.ShowAutoFilter = true;
            table.ShowRowStripes = true;
        }
        else
        {
            range.SetAutoFilter();
        }

        StyleHeading(data.Range(HeaderRow, 1, HeaderRow, sheet.Columns.Count));
        using var stream = new MemoryStream();
        cancellationToken.ThrowIfCancellationRequested();
        workbook.SaveAs(stream);
        cancellationToken.ThrowIfCancellationRequested();
        return stream.ToArray();
    }

    private static IXLWorksheet AddSheet(XLWorkbook workbook, string name, string title, bool arabic)
    {
        var sheet = workbook.Worksheets.Add(name);
        sheet.RightToLeft = arabic;
        sheet.Style.Font.FontName = "Arial";
        var heading = sheet.Cell(1, 1);
        heading.Value = title;
        heading.Style.Font.FontSize = 16;
        var titleRange = sheet.Range(1, 1, 1, 2);
        titleRange.Merge();
        StyleHeading(titleRange);
        return sheet;
    }

    private static void StyleHeading(IXLRange range)
    {
        range.Style.Fill.BackgroundColor = Navy;
        range.Style.Font.FontColor = XLColor.White;
        range.Style.Font.Bold = true;
    }

    private static string? NumberFormat(ExportCellFormat format) => format switch
    {
        ExportCellFormat.Text => "@",
        ExportCellFormat.Utc => "yyyy-mm-dd hh:mm:ss",
        ExportCellFormat.TwoDecimals => "0.00",
        ExportCellFormat.Percentage => "0.00%",
        _ => null
    };

    private static void WriteCell(IXLCell cell, object? value, ExportCellFormat format)
    {
        if (value is null)
        {
            return;
        }

        // ClosedXML consumes one initial apostrophe as the Excel quote prefix.
        cell.Value = value switch
        {
            string text => text.StartsWith('\'') ? "'" + text : text,
            DateTime time => time,
            int integer => integer,
            long integer => integer,
            decimal number => number,
            double number => number,
            _ => throw new InvalidOperationException("Unsupported export cell type.")
        };

        if (NumberFormat(format) is { } numberFormat)
        {
            cell.Style.NumberFormat.Format = numberFormat;
        }
    }

    private static byte[] WriteCsv<T>(ExportSheet<T> sheet, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream();
        using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), leaveOpen: true))
        {
            writer.NewLine = "\r\n";
            WriteCsvRow(writer, sheet.Columns.Select(column => column.Header));
            foreach (var row in sheet.Rows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                WriteCsvRow(writer, sheet.Columns.Select(column => CsvValue(column.Read(row), column.Format)));
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return stream.ToArray();
    }

    private static string CsvValue(object? value, ExportCellFormat format) => value switch
    {
        null => string.Empty,
        DateTime time => time.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture),
        string text => ProtectCsvText(text),
        IFormattable number => number.ToString(format == ExportCellFormat.TwoDecimals ? "0.00" : null, CultureInfo.InvariantCulture),
        _ => throw new InvalidOperationException("Unsupported export cell type.")
    };

    private static string ProtectCsvText(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value is '=' or '+' or '-' or '@' or '\t' or '\r' or '\n')
            {
                return "'" + text;
            }

            if (!Rune.IsWhiteSpace(rune) && Rune.GetUnicodeCategory(rune) is not
                (UnicodeCategory.Control or UnicodeCategory.Format))
            {
                break;
            }
        }

        return text;
    }

    private static void WriteCsvRow(StreamWriter writer, IEnumerable<string> columns)
    {
        var first = true;
        foreach (var value in columns)
        {
            if (!first)
            {
                writer.Write(',');
            }

            writer.Write('"');
            writer.Write(value.Replace("\"", "\"\"", StringComparison.Ordinal));
            writer.Write('"');
            first = false;
        }

        writer.WriteLine();
    }
}
