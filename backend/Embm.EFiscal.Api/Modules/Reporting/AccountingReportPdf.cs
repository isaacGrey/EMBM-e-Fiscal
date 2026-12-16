using Embm.EFiscal.Api.Modules.Documents;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace Embm.EFiscal.Api.Modules.Reporting;

internal static class AccountingReportPdf
{
    internal static byte[] Render(string title, string company, string period, string[] headers, string[][] rows, bool[] numeric,
        bool accountingNegatives = false)
    {
        DocumentPdf.EnsureFonts();
        using var pdf = new PdfDocument();
        pdf.Info.Title = title;
        pdf.Info.Creator = "EMBM eFiscal";
        var heading = new XFont("Arial", 18, XFontStyleEx.Bold);
        var body = new XFont("Arial", 8);
        var bold = new XFont("Arial", 8, XFontStyleEx.Bold);
        var accent = new XSolidBrush(XColor.FromArgb(28, 65, 108));
        const double margin = 32;
        const double line = 19;
        const int pageSize = 24;
        var sections = rows.Length == 0 ? new[] { Array.Empty<string[]>() } : rows.Chunk(pageSize).ToArray();
        for (var pageIndex = 0; pageIndex < sections.Length; pageIndex++)
        {
            var page = pdf.AddPage();
            page.Size = PageSize.A4;
            page.Orientation = PageOrientation.Landscape;
            using var canvas = XGraphics.FromPdfPage(page);
            var width = page.Width.Point - 2 * margin;
            canvas.DrawString(title, heading, accent, new XPoint(margin, 46));
            canvas.DrawString(Fit(company, width, body, canvas), body, XBrushes.Black, new XPoint(margin, 64));
            canvas.DrawString(period, body, XBrushes.Black, new XPoint(margin, 79));
            canvas.DrawString($"Page {pageIndex + 1} of {sections.Length}", body, XBrushes.Black, new XPoint(margin, page.Height.Point - 24));
            var weights = numeric.Select((number, i) => number ? Math.Max(1d, (canvas.MeasureString(headers[i], bold).Width + 9) / 66)
                : headers[i] is "Customer" or "Item" ? 1.85 : 1.25).ToArray();
            var unit = width / weights.Sum();
            double y = 94;
            DrawRow(headers, bold, header: true);
            foreach (var row in sections[pageIndex]) DrawRow(row, row[0] == "Grand total" ? bold : body);
            if (rows.Length == 0) canvas.DrawString("No transactions match the selected filters.", body, XBrushes.Black, new XPoint(margin, y + 12));

            void DrawRow(string[] values, XFont font, bool header = false)
            {
                if (header) canvas.DrawRectangle(new XSolidBrush(XColor.FromArgb(231, 239, 246)), margin, y, width, line);
                double x = margin;
                for (var column = 0; column < values.Length; column++)
                {
                    var cell = weights[column] * unit;
                    var content = values[column];
                    if (!header && accountingNegatives && numeric[column] && content.StartsWith('-')) content = "(" + content[1..] + ")";
                    var value = Fit(content, cell - 8, font, canvas);
                    canvas.DrawString(value, font, header ? accent : XBrushes.Black, new XRect(x + 4, y, cell - 8, line),
                        numeric[column] ? XStringFormats.CenterRight : XStringFormats.CenterLeft);
                    x += cell;
                }
                y += line;
                canvas.DrawLine(XPens.LightGray, margin, y, margin + width, y);
            }
        }
        using var stream = new MemoryStream();
        pdf.Save(stream, closeStream: false);
        return stream.ToArray();
    }

    private static string Fit(string value, double width, XFont font, XGraphics canvas)
    {
        if (canvas.MeasureString(value, font).Width <= width) return value;
        var length = value.Length;
        while (length > 0 && canvas.MeasureString(value[..length] + "…", font).Width > width) length--;
        return value[..length] + "…";
    }
}
