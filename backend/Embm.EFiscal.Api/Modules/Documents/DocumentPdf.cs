using System.Globalization;
using System.Text.Json;
using Embm.EFiscal.Api.Modules.CompanyConfiguration;
using Embm.EFiscal.Api.Modules.MasterData;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using static Embm.EFiscal.Api.Modules.Documents.DocumentRules;

namespace Embm.EFiscal.Api.Modules.Documents;

internal interface IDocumentPdfRenderer
{
    byte[] Render(FiscalDocument doc, bool preview);
}

internal sealed class DocumentPdf : IDocumentPdfRenderer
{
    static DocumentPdf()
    {
        if (OperatingSystem.IsWindows()) GlobalFontSettings.UseWindowsFontsUnderWindows = true;
        else GlobalFontSettings.FontResolver = new ContainerFonts();
    }

    internal static void EnsureFonts() { }

    public byte[] Render(FiscalDocument doc, bool preview)
    {
        var layout = Read<DocumentTemplates>(doc.Snapshot.Templates).Pdf?.Content ?? throw new InvalidOperationException("No PDF template is pinned.");
        return Render(doc, layout, preview);
    }

    internal byte[] RenderPlatformSample(FiscalDocument document, PdfLayout layout)
    {
        using var artwork = typeof(DocumentPdf).Assembly.GetManifestResourceStream("EfiscalDemoLogo.png")
            ?? throw new InvalidDataException("The platform demo logo is missing.");
        using var image = XImage.FromStream(artwork);
        return Render(document, layout, true, image);
    }

    internal byte[] Render(FiscalDocument document, PdfLayout layout, bool preview) => Render(document, layout, preview, null);

    private static byte[] Render(FiscalDocument document, PdfLayout layout, bool preview, XImage? sampleLogo)
    {
        if (!TemplateRules.ValidLayout(layout)) throw new InvalidDataException("The pinned PDF layout is invalid.");
        using var pdf = new PdfDocument();
        pdf.Info.Title = Name(document.Type) + (preview ? " preview" : " " + document.Number);
        pdf.Info.Creator = "EMBM eFiscal";
        using var canvas = new InvoiceCanvas(pdf, document, layout, preview, sampleLogo);
        canvas.Draw();
        canvas.ClosePage();
        using var result = new MemoryStream();
        pdf.Save(result, closeStream: false);
        return result.ToArray();
    }

    private sealed class ContainerFonts : IFontResolver
    {
        public FontResolverInfo ResolveTypeface(string familyName, bool bold, bool italic)
        {
            var name = familyName switch { "Times New Roman" => "DejaVuSerif", "Courier New" => "DejaVuSansMono", _ => "DejaVuSans" };
            return new FontResolverInfo(name + (bold ? "-Bold" : "") + ".ttf", false, italic);
        }

        public byte[] GetFont(string faceName) => File.ReadAllBytes(Path.Combine("/usr/share/fonts/truetype/dejavu", faceName));
    }

    private sealed class InvoiceCanvas : IDisposable
    {
        private readonly FiscalDocument document;
        private readonly PdfDocument pdf;
        private readonly PdfLayout layout;
        private readonly bool preview;
        private readonly XImage? sampleLogo;
        private readonly DocumentParties parties;
        private readonly DocumentHeader header;
        private readonly XFont body;
        private readonly XFont bold;
        private readonly XFont title;
        private readonly XSolidBrush accent;
        private readonly XBrush accentText;
        private readonly double margin;
        private readonly int[] weights;
        private PdfPage page = null!;
        private XGraphics? pageGraphics;
        private XGraphics Graphics => pageGraphics!;
        private double y;
        private double right;
        private double limit;
        private double annexTop;
        private double Width => right - margin;
        private double Leading => layout.FontSize + 4;
        private PdfLayout Layout => layout;
        private bool AnnexInvoice => layout.StandardFiscalLayout && document.Type == "SalesInvoice";
        private string DisplayNumber => preview && string.IsNullOrEmpty(document.Number) ? "Preview" : document.Number;

        private static string LineQuantity(FiscalDocumentLine line) =>
            line.Quantity.ToString("0.00######", CultureInfo.InvariantCulture) + " " + line.UnitCode;

        private string LineUnitPrice(FiscalDocumentLine line) => preview || header.ExactPdfUnitPrice
            ? document.Currency + " " + line.UnitPrice.ToString("#,0.00######", CultureInfo.InvariantCulture)
            : PrintMoney(document, line.UnitPrice);
        private double FormLeft => margin + 18;
        private double FormWidth => Width - 36;
        private readonly XPen formLine = new(XColors.Black, .5);

        public InvoiceCanvas(PdfDocument pdf, FiscalDocument doc, PdfLayout settings, bool isPreview, XImage? sampleLogo)
        {
            this.sampleLogo = sampleLogo;
            this.pdf = pdf;
            document = doc;
            layout = settings;
            preview = isPreview;
            parties = Read<DocumentParties>(doc.Snapshot.Parties);
            header = Read<DocumentHeader>(doc.Snapshot.Header);
            var family = layout.Font switch { "serif" => "Times New Roman", "mono" => "Courier New", _ => "Arial" };
            var font = new XPdfFontOptions(PdfFontEncoding.Unicode, PdfFontEmbedding.TryComputeSubset);
            body = new XFont(family, layout.FontSize, XFontStyleEx.Regular, font);
            bold = new XFont(family, layout.FontSize, XFontStyleEx.Bold, font);
            title = new XFont(family, 18, XFontStyleEx.Bold, font);
            var rgb = int.Parse(layout.AccentColor[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var red = (rgb >> 16) & 255;
            var green = (rgb >> 8) & 255;
            var blue = rgb & 255;
            accent = new XSolidBrush(XColor.FromArgb(red, green, blue));
            static double Linear(int channel)
            {
                var srgb = channel / 255d;
                return srgb <= .04045 ? srgb / 12.92 : Math.Pow((srgb + .055) / 1.055, 2.4);
            }
            var luminance = .2126 * Linear(red) + .7152 * Linear(green) + .0722 * Linear(blue);
            accentText = AnnexInvoice && 1.05 / (luminance + .05) < 4.5 ? XBrushes.Black : accent;
            margin = layout.MarginMm * 72d / 25.4;
            weights = layout.ColumnWeights ?? [36, 11, 14, 12, 12, 15];
        }

        private double DrawLogo(double x, double top, double maxWidth, double maxHeight)
        {
            if (sampleLogo is not null) return DrawImage(sampleLogo);
            if (layout.Logo is not { Length: > 0 } logo) return 0;
            using var bytes = new MemoryStream(Convert.FromBase64String(logo["data:image/png;base64,".Length..]));
            using var image = XImage.FromStream(bytes);
            return DrawImage(image);

            double DrawImage(XImage artwork)
            {
                var scale = Math.Min(maxWidth / artwork.PixelWidth, maxHeight / artwork.PixelHeight);
                var height = artwork.PixelHeight * scale;
                Graphics.DrawImage(artwork, x, top, artwork.PixelWidth * scale, height);
                return height;
            }
        }

        public void Draw()
        {
            NewPage(false);
            if (AnnexInvoice)
            {
                DrawAnnexInvoice();
                return;
            }
            Block(layout.Header, margin, Width);
            var logoHeight = DrawLogo(margin, y, 112, 48);
            if (logoHeight > 0) y += logoHeight + 8;
            if (layout.StandardFiscalLayout)
            {
                Block(parties.Seller.Name, margin, Width, bold);
                Block(parties.Seller.TradeName, margin, Width);
                Block(parties.Seller.RegisteredAddress, margin, Width);
                var registration = parties.Seller.VatStatus switch { "VAT" => "VAT REG ", "NonVAT" => "NON-VAT REG ", _ => "" };
                Block(registration + "TIN " + parties.Seller.Tin
                    + " · Branch " + parties.BranchCode, margin, Width, bold);
                y += 6;
            }
            else Party("Seller", parties.Seller, layout.BusinessLayout);
            Block("Branch " + parties.BranchCode + " · " + parties.BranchName + " · " + parties.BranchAddress, margin, Width);
            Party(layout.StandardFiscalLayout ? "Sold to" : "Customer", parties.Customer, layout.CustomerLayout);
            Block("Date " + document.Date.ToString("yyyy-MM-dd") + "   Due " + document.DueDate.ToString("yyyy-MM-dd")
                + "   Currency " + document.Currency + "   Rate " + Money(document.ExchangeRate), margin, Width);
            if (header.SourceNumber is not null) Block((document.Type == "CreditMemo" ? "Original invoice " : "Sales Order ") + header.SourceNumber, margin, Width);
            if (header.PurchaseOrderReference is not null) Block("Purchase order " + header.PurchaseOrderReference, margin, Width);
            if (header.ExternalReference is not null) Block("External reference " + header.ExternalReference, margin, Width);
            if (header.AdjustmentReason is not null) Block("Adjustment reason " + header.AdjustmentReason, margin, Width);
            if (header.Remarks is not null) Block("Remarks " + header.Remarks, margin, Width);
            y += 10;
            Ensure(Leading + 20);
            TableHeader();
            foreach (var line in document.Lines.OrderBy(x => x.Position)) Row(line);
            DrawTotals();
            Block(layout.PaymentInstructions, margin, Width);
            Block(layout.Terms, margin, Width);
            if (layout.SignatureField)
            {
                Ensure(38);
                y += 20;
                Graphics.DrawLine(XPens.Gray, margin, y, margin + 180, y);
                y += 4;
                Block("Authorized signature", margin, Width);
            }
            Block(layout.Footer, margin, Width);
        }

        private bool ExemptInvoice => parties.Seller.VatStatus == "VAT" && document.ExemptSales > 0m &&
            document.VatableSales == 0m && document.ZeroRatedSales == 0m;
        private bool ZeroRatedInvoice => document.ZeroRatedSales > 0m && document.VatableSales == 0m && document.ExemptSales == 0m;

        private void DrawAnnexInvoice()
        {
            var width = FormWidth;
            var x = FormLeft;
            var bandTop = y;
            Graphics.DrawRectangle(accent, margin, y, Width, 8);
            y += 20;
            var titleLeft = x + width * .62;
            DrawAt("INVOICE", titleLeft, y, width * .38, title, accentText, true);
            var subtitle = parties.Seller.VatStatus == "VAT"
                ? ExemptInvoice ? "VAT-EXEMPT SALE" : ZeroRatedInvoice ? "ZERO-RATED SALE" : null
                : null;
            if (subtitle is not null) DrawAt(subtitle, titleLeft, y + 24, width * .38, bold, XBrushes.DarkRed, true);
            var sellerLeft = x;
            if (DrawLogo(x, y, 40, 36) > 0) sellerLeft += 48;
            else if (preview && !string.IsNullOrEmpty(document.Number))
            {
                Graphics.DrawRectangle(XBrushes.DarkBlue, x, y, 36, 32);
                var mark = new XPen(XColors.White, 2);
                Graphics.DrawLine(mark, x + 9, y + 9, x + 27, y + 9);
                Graphics.DrawLine(mark, x + 9, y + 16, x + 22, y + 16);
                Graphics.DrawLine(mark, x + 9, y + 23, x + 17, y + 23);
                Graphics.DrawLines(mark, [new XPoint(x + 23, y + 22), new XPoint(x + 26, y + 25), new XPoint(x + 31, y + 19)]);
                sellerLeft += 48;
            }
            var sellerWidth = width * .58 - (sellerLeft - x);
            Block(parties.Seller.TradeName, sellerLeft, sellerWidth);
            Block(parties.Seller.Name, sellerLeft, sellerWidth, bold);
            var registration = parties.Seller.VatStatus switch { "VAT" => "VAT REG ", "NonVAT" => "NON-VAT REG ", _ => "" };
            Block(registration + "TIN " + parties.Seller.Tin + " · Branch " + parties.BranchCode, sellerLeft, sellerWidth);
            Block(parties.Seller.RegisteredAddress, sellerLeft, sellerWidth);
            y = Math.Max(y, bandTop + 72);
            y += 12;
            DrawAt("Invoice No. " + DisplayNumber, x, y, width, bold, XBrushes.DarkRed, true);
            y += Leading + 2;
            var term = header.PaymentTerm is JsonElement { ValueKind: JsonValueKind.Object } terms && terms.TryGetProperty("details", out var details)
                ? details.Str("method") : null;
            var payment = header.SalePayment ?? (term == "Immediate" ? "Cash" : term is not null ? "Charge" : null);
            DrawAt((payment == "Cash" ? "[X]" : "[ ]") + " CASH SALES", x + 4, y, width * .45, body, XBrushes.Black);
            DrawAt((payment == "Charge" ? "[X]" : "[ ]") + " CHARGE SALES",
                x + 4, y + Leading, width * .45, body, XBrushes.Black);
            AnnexRow(x + width * .56, width * .44, [.29, .71], ["Date", document.Date.ToString("yyyy-MM-dd")], minHeight: Leading * 2);
            AnnexRow(x, width, [1], ["SOLD TO"], headerRow: true);
            AnnexRow(x, width, [.30, .70], ["Registered Name", parties.Customer.Name]);
            AnnexRow(x, width, [.30, .70], ["TIN", parties.Customer.Tin ?? ""]);
            AnnexRow(x, width, [.30, .70], ["Business Address", parties.Customer.RegisteredAddress ?? parties.Customer.BillingAddress ?? ""],
                minHeight: Leading * 2);
            if (header.SourceNumber is not null) Block("Sales Order " + header.SourceNumber, x, width);
            var values = DocumentTemplateValues.Build(document, parties, header, preview);
            if (layout.DocumentNotePosition == "before-items") DrawOptionalText(layout.DocumentNote);
            y += 7;
            DrawAnnexItems(x, width);
            if (layout.DocumentNotePosition == "after-items") DrawOptionalText(layout.DocumentNote);
            y += 10;
            DrawAnnexTotals(x, width);
            var identity = header.StatutoryIdentity;
            if (identity is not null)
            {
                var relief = document.Lines.Sum(line => line.Terms.ValueKind == JsonValueKind.Object ? line.Terms.Num("statutoryVatRelief") : 0m);
                Ensure(Leading * (relief > 0m ? 3 : 2) + 48);
                y += 8;
                if (relief > 0m) Block("Statutory VAT relief: " + PrintMoney(document, relief), x, width);
                var identityLabel = identity.Category switch
                    {
                        "SeniorCitizen" => "Senior Citizen", "PWD" => "PWD", "AthleteCoach" => "NAAC",
                        "MedalOfValor" => "Medal of Valor", "SoloParent" => "Solo Parent", _ => "Statutory discount"
                    };
                var identityLeft = x + width * .47;
                var identityWidth = width * .53;
                AnnexRow(identityLeft, identityWidth, [.49, .51], [identityLabel + " ID No.", identity.IdNumber ?? ""]);
                Ensure(42);
                var signatureTop = y;
                AnnexRow(identityLeft, identityWidth, [.49, .51], [identityLabel + " signature", ""], minHeight: 42);
                if (identity.Signature is { } signature)
                {
                    var signatureLeft = identityLeft + identityWidth * .49 + 4;
                    var scale = Math.Min((identityWidth * .51 - 8) / 1000, (y - signatureTop - 8) / 300);
                    foreach (var stroke in signature)
                        for (var i = 1; i < stroke.Length; i++)
                            Graphics.DrawLine(formLine, signatureLeft + stroke[i - 1].X * scale, signatureTop + 4 + stroke[i - 1].Y * scale,
                                signatureLeft + stroke[i].X * scale, signatureTop + 4 + stroke[i].Y * scale);
                }
            }
            if (layout.DocumentFooterPosition == "before-permit") DrawOptionalText(layout.DocumentFooter);
            y += 10;
            var permit = header.InvoicePermit;
            if (permit is not null)
            {
                var first = permit.Prefix + permit.FirstSerial.ToString("D" + permit.Digits, CultureInfo.InvariantCulture);
                var last = permit.Prefix + permit.LastSerial.ToString("D" + permit.Digits, CultureInfo.InvariantCulture);
                var authority = permit.AuthorityToPrint is null ? "" : $"ATP No. {permit.AuthorityToPrint}\nATP issued {permit.AuthorityToPrintIssuedOn:yyyy-MM-dd}\n";
                if (permit.Ocn is not null) authority += $"OCN {permit.Ocn}\n";
                var accreditation = permit.AccreditationNumber is null ? "" : $"\nAccreditation {permit.AccreditationNumber}";
                AnnexRow(margin, Width, [.51, .49],
                    [$"PTI No. {permit.PermitNumber}\nIssued {permit.IssuedOn:yyyy-MM-dd}\nValidity {permit.ValidFrom:yyyy-MM-dd} to {permit.ValidThrough:yyyy-MM-dd}",
                    authority + $"Approved inclusive serials\n{first} to {last}" + accreditation]);
            }
            if (!string.IsNullOrWhiteSpace(layout.Footer))
            {
                y += Leading;
                Block(layout.Footer, margin, Width);
            }
            if (layout.DocumentFooterPosition == "after-permit") DrawOptionalText(layout.DocumentFooter);

            void DrawOptionalText(string? text)
            {
                if (string.IsNullOrWhiteSpace(text)) return;
                y += 5;
                Block(TemplateRules.Resolve(text, values), x, width);
            }
        }

        private void DrawAnnexItems(double x, double width)
        {
            var vatAmounts = parties.Seller.VatStatus == "VAT" && !ExemptInvoice && !ZeroRatedInvoice;
            double[] proportions = [.46, .14, .18, .22];
            string[] headers = ["Item Description /\nNature of Service", "Quantity", "Unit Cost /\nPrice",
                vatAmounts ? "Amount\nIncl. VAT" : "Amount"];
            AnnexRow(x, width, proportions, headers, headerRow: true);
            foreach (var line in document.Lines.OrderBy(x => x.Position))
            {
                var description = line.ItemCode + " · " + line.Description;
                var discount = line.CommercialDiscount + line.StatutoryDiscount;
                if (line.CommercialDiscount != 0) description += "\nDiscount " + PrintMoney(document, line.CommercialDiscount);
                if (line.StatutoryDiscount != 0) description += "\nStatutory discount " + PrintMoney(document, line.StatutoryDiscount);
                if (vatAmounts && line.Vat != 0) description += "\nVAT included in amount: " + PrintMoney(document, line.Vat);
                var price = LineUnitPrice(line);
                if (vatAmounts && line.Vat != 0)
                    price += line.Terms.Flag("inclusive") ? "\nIncl. VAT" : "\nExcl. VAT";
                AnnexRow(x, width, proportions, [description, LineQuantity(line), price, PrintMoney(document, line.Total + discount)],
                    continueHeader: headers);
            }
            var minimumRows = parties.Seller.VatStatus == "NonVAT" ? 5 : 4;
            if (header.StatutoryIdentity is not null && header.InvoicePermit is not null) minimumRows = 2;
            if (layout.DocumentNotePosition == "after-items" && !string.IsNullOrWhiteSpace(layout.DocumentNote)) minimumRows--;
            if (layout.DocumentFooterPosition == "before-permit" && !string.IsNullOrWhiteSpace(layout.DocumentFooter)) minimumRows--;
            for (var blank = document.Lines.Count; blank < minimumRows; blank++)
                AnnexRow(x, width, proportions, ["", "", "", ""], minHeight: 19);
        }

        private void DrawAnnexTotals(double x, double width)
        {
            var vat = parties.Seller.VatStatus == "VAT" && !ExemptInvoice && !ZeroRatedInvoice;
            var mixedNonVat = parties.Seller.VatStatus == "NonVAT" && document.ExemptSales != 0m && document.NonVatSales != 0m;
            var percentageTaxSales = mixedNonVat ? document.Lines.Where(PercentageTaxSale).Sum(line => line.NonVatSales) : 0m;
            var sales = DocumentSalesPresentation.From(document);
            var statutoryBreakdown = vat && document.StatutoryDiscount > 0m;
            var taxableBeforeStatutory = document.VatableSales;
            var exemptBeforeStatutory = document.ExemptSales;
            var zeroRatedBeforeStatutory = document.ZeroRatedSales;
            if (statutoryBreakdown)
            {
                foreach (var line in document.Lines.Where(line => line.StatutoryDiscount > 0m))
                {
                    var classification = line.Terms.Str("classification");
                    if (classification == "VATExempt" || line.Terms.Num("statutoryVatRelief") > 0m || line.ExemptSales > 0m)
                        exemptBeforeStatutory += line.StatutoryDiscount;
                    else if (classification == "VATable")
                        taxableBeforeStatutory += line.StatutoryDiscount;
                    else if (classification == "ZeroRated")
                        zeroRatedBeforeStatutory += line.StatutoryDiscount;
                }
            }
            var showReceipt = vat || parties.Seller.VatStatus == "NonVAT" && percentageTaxSales == 0m;
            var receiptWords = showReceipt ? InvoiceAmountWords.Format(document.AmountDue, document.Currency, document.Precision) : "";
            var totalsHeight = Leading * (vat ? 12 : percentageTaxSales != 0m ? 8 : 7) + 39;
            if (showReceipt)
            {
                var receiptHeight = 8 + Leading * (Wrap("[ ] Received the amount of", body, width * .42).Count +
                    Wrap(receiptWords, body, width * .40).Count);
                var leftHeight = (vat ? 4 : mixedNonVat ? 2 : 0) * (Leading + 5) + receiptHeight;
                if (parties.Seller.VatStatus == "NonVAT" || ExemptInvoice)
                    leftHeight = Math.Max(leftHeight, Leading * 4) +
                        Leading * Wrap("THIS DOCUMENT IS NOT VALID\nFOR CLAIM OF INPUT TAX", bold, width * .43).Count;
                totalsHeight = Math.Max(totalsHeight, leftHeight);
            }
            if (statutoryBreakdown) totalsHeight += Leading + 5;
            Ensure(totalsHeight);
            var top = y;
            var divider = x + width * .47;
            if (vat || statutoryBreakdown)
            {
                foreach (var (taxLabel, amount) in new (string, decimal)[] { ("VATable Sales", taxableBeforeStatutory), ("VAT", document.Vat),
                    ("Zero-Rated Sales", zeroRatedBeforeStatutory), ("VAT-Exempt Sales", exemptBeforeStatutory) })
                    AnnexRow(x, width * .42, [.59, .41], [taxLabel, PrintMoney(document, amount)]);
                if (statutoryBreakdown)
                    AnnexRow(x, width * .42, [.59, .41], ["Less: Statutory Discount", PrintMoney(document, document.StatutoryDiscount)]);
            }
            else if (mixedNonVat)
            {
                AnnexRow(x, width * .42, [.59, .41], ["Exempt Sales", PrintMoney(document, document.ExemptSales)]);
                if (percentageTaxSales != 0m)
                    AnnexRow(x, width * .42, [.59, .41], ["Sales Subject to Percentage Tax", PrintMoney(document, percentageTaxSales)]);
                if (percentageTaxSales != document.NonVatSales)
                    AnnexRow(x, width * .42, [.59, .41], ["Non-VAT Sales", PrintMoney(document, document.NonVatSales - percentageTaxSales)]);
            }
            if (showReceipt)
            {
                y += 8;
                Block("[ ] Received the amount of", x + 4, width * .42);
                Block(receiptWords, x + 14, width * .40);
            }
            if (parties.Seller.VatStatus == "NonVAT" || ExemptInvoice)
            {
                y = Math.Max(y, top + Leading * 4);
                Block("THIS DOCUMENT IS NOT VALID\nFOR CLAIM OF INPUT TAX", x, width * .43, bold, XBrushes.DarkRed);
            }
            var leftBottom = y;
            y = top;
            var label = vat ? "Total Sales (VAT Inclusive)" : ExemptInvoice ? "Total VAT-Exempt Sales" :
                ZeroRatedInvoice ? "Total Zero-Rated Sales" : "Total Sales";
            Total(label, sales.GrossSalesIncludingVat, true);
            Total("Less: Commercial Discount", document.CommercialDiscount);
            if (vat)
            {
                Total("Net Sales (VAT Inclusive)", sales.SalesAfterCommercialDiscount);
                Total("Less: VAT", document.Vat);
                Total("Amount Net of VAT", sales.SalesBeforeStatutoryDiscountExcludingVat);
            }
            if (document.StatutoryDiscount != 0m) Total("Less: Statutory Discount", document.StatutoryDiscount);
            if (vat) Total("Add: VAT", document.Vat);
            Total("Document Total", document.Total, true);
            Total("Less: Withholding Tax", document.IncomeWithholding);
            if (document.VatWithholding != 0m) Total("Less: Withholding VAT", document.VatWithholding);
            Total("TOTAL AMOUNT DUE", document.AmountDue, true);
            y = Math.Max(y, leftBottom);
            void Total(string title, decimal amount, bool emphasis = false) =>
                AnnexRow(divider, width * .53, [.60, .40], [title, PrintMoney(document, amount)], emphasis);
        }

        private static bool PercentageTaxSale(FiscalDocumentLine line) => line.NonVatSales != 0m &&
            line.Terms.ValueKind == JsonValueKind.Object && line.Terms.TryGetProperty("rule", out var rule) &&
            rule.ValueKind == JsonValueKind.Object && rule.TryGetProperty("terms", out var tax) && tax.Flag("subjectToPercentageTax");

        private void AnnexRow(double x, double width, double[] proportions, string[] values, bool headerRow = false,
            double minHeight = 0, string[]? continueHeader = null)
        {
            var font = headerRow ? bold : body;
            var cells = values.Select((value, index) => Wrap(value, font, width * proportions[index] - 8)).ToArray();
            var height = cells.Max(cell => cell.Count);
            var required = Math.Max(minHeight, height * Leading + 5);
            if (y + required > limit)
            {
                NewPage(true);
                if (continueHeader is not null) AnnexRow(x, width, proportions, continueHeader, headerRow: true);
            }
            // Long descriptions can continue across pages without repeating amounts.
            var row = 0;
            while (row < height)
            {
                var available = Math.Max(1, (int)((limit - y - 5) / Leading));
                var count = Math.Min(height - row, available);
                var band = Math.Max(minHeight, count * Leading + 5);
                if (headerRow) Graphics.DrawRectangle(XBrushes.LightGray, x, y, width, band);
                var left = x;
                for (var cell = 0; cell < cells.Length; cell++)
                {
                    var cellWidth = width * proportions[cell];
                    Graphics.DrawRectangle(formLine, left, y, cellWidth, band);
                    for (var line = 0; line < count && row + line < cells[cell].Count; line++)
                        DrawAt(cells[cell][row + line], left + 4, y + 2 + line * Leading, cellWidth - 8, font, XBrushes.Black,
                            proportions.Length == 4 && cell > 0 || proportions.Length == 2 && cell == 1);
                    left += cellWidth;
                }
                y += band;
                row += count;
                if (row < height)
                {
                    NewPage(true);
                    if (continueHeader is not null) AnnexRow(x, width, proportions, continueHeader, headerRow: true);
                }
            }
        }

        private void Party(string heading, PartySnapshot party, string format)
        {
            Ensure(Leading * 2);
            Block(heading + "  ·  " + party.Name, margin, Width, bold);
            var identity = string.Join("   ", new[] { party.TradeName, party.Tin is null ? null : "TIN " + party.Tin,
                party.Rdo is null ? null : "RDO " + party.Rdo, party.VatStatus }.Where(x => !string.IsNullOrWhiteSpace(x)));
            var address = string.Join("   ", new[] { party.RegisteredAddress, party.BillingAddress is null ? null : "Bill to " + party.BillingAddress }
                .Where(x => !string.IsNullOrWhiteSpace(x)));
            if (format == "split") Block(string.Join("\n", new[] { identity, address }.Where(x => x.Length > 0)), margin + 12, Width - 12);
            else { Block(identity, margin, Width); Block(address, margin, Width); }
            y += 6;
        }

        private void DrawTotals()
        {
            y += 13;
            var x = Layout.SummaryPosition == "left" ? margin : margin + Width * .45;
            var size = Width * .55;
            var sales = DocumentSalesPresentation.From(document);
            (string Label, decimal Value)[] rows = [(document.Vat != 0m ? "Gross sales (VAT inclusive)" : "Gross sales before discounts", sales.GrossSalesIncludingVat),
                ("Commercial discounts", document.CommercialDiscount), ("Sales before statutory discounts (excl. VAT)", sales.SalesBeforeStatutoryDiscountExcludingVat),
                ("Statutory discounts", document.StatutoryDiscount), ("VATable sales", document.VatableSales), ("VAT-exempt sales", document.ExemptSales),
                ("Zero-rated sales", document.ZeroRatedSales), ("Non-VAT sales", document.NonVatSales), ("Output VAT", document.Vat),
                (layout.StandardFiscalLayout ? "Total sales (including VAT)" : "Document total", document.Total),
                (layout.StandardFiscalLayout ? "Less: Withholding Tax" : "Less: Creditable withholding tax", document.IncomeWithholding),
                ("Less: Withholding VAT", document.VatWithholding),
                (layout.StandardFiscalLayout ? "Total amount due" : "Net amount due", document.AmountDue)];
            foreach (var (name, value) in rows)
            {
                var emphasis = name is "Net amount due" or "Total amount due";
                var font = emphasis ? bold : body;
                var names = Wrap(name, font, size * .60 - 6);
                var numbers = Wrap(PrintMoney(document, value), font, size * .40 - 6);
                var count = Math.Max(names.Count, numbers.Count);
                Ensure(count * Leading + 4);
                if (emphasis) Graphics.DrawRectangle(XBrushes.LightGray, x, y, size, count * Leading + 4);
                for (var row = 0; row < count; row++)
                {
                    if (row < names.Count) DrawAt(names[row], x + 3, y + 2, size * .60 - 6, font, XBrushes.Black);
                    if (row < numbers.Count) DrawAt(numbers[row], x + size * .60, y + 2, size * .40 - 4, font, XBrushes.Black, true);
                    y += Leading;
                }
                y += 3;
            }
            y += 12;
        }

        private void TableHeader()
        {
            Graphics.DrawRectangle(accent, margin, y, Width, Leading * 1.8);
            var x = margin;
            for (var i = 0; i < layout.Columns.Length; i++)
            {
                var column = layout.Columns[i];
                var width = ColumnWidth(i);
                var label = column switch { "description" => "Item / description", "quantity" => "Qty / UOM", "unitPrice" => "Unit price",
                    "discount" => "Discount", "tax" => "VAT", _ => "Amount" };
                var labels = Wrap(label, bold, width - 8).Take(2);
                var offset = y + 4;
                foreach (var part in labels)
                {
                    DrawAt(part, x + 4, offset, width - 8, bold, XBrushes.White, column != "description");
                    offset += layout.FontSize + 1;
                }
                x += width;
            }
            y += Leading * 1.8;
        }

        private void Row(FiscalDocumentLine line)
        {
            var cells = layout.Columns.Select((column, index) => Wrap(column switch
            {
                "description" => line.ItemCode + " · " + line.Description, "quantity" => LineQuantity(line),
                "unitPrice" => LineUnitPrice(line),
                "discount" => PrintMoney(document, line.CommercialDiscount + line.StatutoryDiscount),
                "tax" => PrintMoney(document, line.Vat), _ => PrintMoney(document, line.Total)
            }, body, ColumnWidth(index) - 8)).ToArray();
            var height = cells.Max(x => x.Count);
            var required = height * Leading + 7;
            var continuationCapacity = limit - margin - Leading * 3.8 - 10;
            if (y + required > limit && required <= continuationCapacity)
            {
                NewPage(true);
                TableHeader();
            }
            // Oversized rows can continue across pages without repeating amounts.
            for (var row = 0; row < height; row++)
            {
                if (y + Leading + 7 > limit) { NewPage(true); TableHeader(); }
                var left = margin;
                for (var cell = 0; cell < cells.Length; cell++)
                {
                    if (row < cells[cell].Count) DrawAt(cells[cell][row], left + 4, y + 3, ColumnWidth(cell) - 8, body,
                        XBrushes.Black, layout.Columns[cell] != "description");
                    left += ColumnWidth(cell);
                }
                y += Leading;
            }
            Graphics.DrawLine(new XPen(XColors.LightGray, .5), margin, y + 3, right, y + 3);
            y += 6;
        }

        private double ColumnWidth(int index) => Width * weights[index] / 100d;

        private void NewPage(bool continuation)
        {
            ClosePage();
            page = pdf.AddPage();
            page.Size = layout.PageSize == "Letter" ? PageSize.Letter : PageSize.A4;
            pageGraphics = XGraphics.FromPdfPage(page);
            right = page.Width.Point - margin;
            limit = page.Height.Point - margin - 28;
            y = margin;
            Block(preview ? "PREVIEW — NOT ISSUED" : "DEVELOPMENT FIXTURE — NOT FOR TAX USE", margin, Width, bold, accentText);
            if (AnnexInvoice)
            {
                Block(continuation ? "INVOICE · " + DisplayNumber : InvoiceTitle(), margin, Width, bold);
                y += 8;
                annexTop = y;
                return;
            }
            if (!continuation) Block(layout.Title, margin, Width, title, accent);
            Block(Name(document.Type) + (layout.StandardFiscalLayout ? " No. " : "  ·  ")
                + (preview && string.IsNullOrEmpty(document.Number) ? "Number assigned on commitment" : DisplayNumber), margin, Width, bold);
            y += 10;
        }

        private string InvoiceTitle()
        {
            if (parties.Seller.VatStatus == "NonVAT") return document.ExemptSales != 0m && document.NonVatSales != 0m
                ? "NON-VAT INVOICE · MIXED SALES" : "NON-VAT INVOICE";
            if (parties.Seller.VatStatus != "VAT") return "SALES INVOICE";
            if (document.ExemptSales > 0m && document.VatableSales == 0m && document.ZeroRatedSales == 0m) return "VAT INVOICE · VAT-EXEMPT SALE";
            if (document.ZeroRatedSales > 0m && document.VatableSales == 0m && document.ExemptSales == 0m) return "VAT INVOICE · ZERO-RATED SALE";
            return "VAT INVOICE";
        }

        public void ClosePage()
        {
            if (pageGraphics is null) return;
            if (AnnexInvoice && y > annexTop) Graphics.DrawRectangle(formLine, margin, annexTop, Width, y - annexTop);
            if (layout.PageNumbers)
                DrawAt("Page " + pdf.PageCount, margin, page.Height.Point - margin - 11, Width, body, XBrushes.Black, true);
            pageGraphics.Dispose();
            pageGraphics = null;
        }

        private void Ensure(double height)
        {
            if (y + height > limit) NewPage(true);
        }

        private void Block(string? text, double x, double width, XFont? font = null, XBrush? brush = null)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            font ??= body;
            var step = font == title ? 25 : Leading;
            foreach (var line in Wrap(text, font, width))
            {
                Ensure(step);
                DrawAt(line, x, y, width, font, brush ?? XBrushes.Black);
                y += step;
            }
        }

        private void DrawAt(string text, double x, double top, double width, XFont font, XBrush brush, bool alignRight = false) =>
            Graphics.DrawString(text, font, brush, new XRect(x, top, width, font.Size + 2),
                alignRight ? XStringFormats.TopRight : XStringFormats.TopLeft);

        private List<string> Wrap(string text, XFont font, double width)
        {
            List<string> lines = [];
            foreach (var paragraph in text.Replace("\r", "").Replace("\t", " ").Split('\n'))
            {
                var line = "";
                foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    var candidate = line.Length == 0 ? word : line + " " + word;
                    if (Graphics.MeasureString(candidate, font).Width <= width) { line = candidate; continue; }
                    if (line.Length > 0) { lines.Add(line); line = ""; }
                    foreach (var character in word.EnumerateRunes())
                    {
                        var chunk = line + character;
                        if (line.Length > 0 && Graphics.MeasureString(chunk, font).Width > width)
                        { lines.Add(line); line = character.ToString(); }
                        else line = chunk;
                    }
                }
                lines.Add(line);
            }
            return lines;
        }

        public void Dispose() => ClosePage();
    }
}

