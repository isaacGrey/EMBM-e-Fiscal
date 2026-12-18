using System.Text.Json;
using Embm.EFiscal.Api.Modules.CompanyConfiguration;
using Embm.EFiscal.Api.Modules.Identity;
using MimeKit;
using static Embm.EFiscal.Api.Modules.Documents.DocumentRules;

namespace Embm.EFiscal.Api.Modules.Documents;

internal record LocalDeliveryPayload(string ProviderReference, Guid DocumentId, string Sender, string SenderName, string Recipient,
    string? ReplyTo, string[] Cc, string[] Bcc, RenderedEmail Message, string AttachmentFileName, string AttachmentSha256, byte[] Attachment);

internal interface IDocumentDeliveryAdapter
{
    bool Available { get; }
    Task<string> Deliver(FiscalDocument doc, DocumentOutboxMessage job, IssuedDocumentFile file, CancellationToken ct);
}

internal sealed class SmtpDocumentDelivery(CompanySmtp smtp)
{
    internal async Task<string> Deliver(FiscalDocument doc, DocumentOutboxMessage job, IssuedDocumentFile file, CancellationToken ct)
    {
        var delivery = Read<DeliveryStamp>(doc.Snapshot.Delivery);
        if (delivery.Sender is not { Provider: "custom-smtp" } sender || delivery.SenderRevision is not int revision ||
            !smtp.Approved(doc.CompanyId, sender) || await smtp.Find(doc.SubscriberId, doc.CompanyId, revision, ct) is not { VerifiedAt: not null } credential)
            throw new InvalidOperationException("The pinned company SMTP configuration is unavailable.");
        var recipient = job.Recipient ?? throw new InvalidOperationException("The document has no recipient.");
        if (!delivery.AuthorizedRecipients.Contains(recipient, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("The recipient is outside the pinned customer scope.");
        var template = Read<DocumentTemplates>(doc.Snapshot.Templates).Email?.Content ?? throw new InvalidOperationException();
        var rendered = DevelopmentDocumentMailbox.RenderEmail(doc, template, recipient, false);
        using var message = new MimeMessage();
        message.MessageId = $"efiscal-{job.Id:N}@{MailboxAddress.Parse(sender.SenderEmail).Domain}";
        message.From.Add(new MailboxAddress(sender.SenderName, sender.SenderEmail));
        message.To.Add(MailboxAddress.Parse(recipient));
        if (sender.ReplyTo is { } reply) message.ReplyTo.Add(MailboxAddress.Parse(reply));
        if (template.IncludeConfiguredCopies)
        {
            message.Cc.AddRange(sender.Cc.Select(MailboxAddress.Parse));
            message.Bcc.AddRange(sender.Bcc.Select(MailboxAddress.Parse));
        }
        message.Subject = rendered.Subject;
        var body = new BodyBuilder { TextBody = string.Join("\n\n",
            new[] { rendered.Brand, rendered.Body, rendered.Signature, rendered.Footer }.Where(x => !string.IsNullOrWhiteSpace(x))) };
        body.Attachments.Add(doc.Number.Replace('/', '-') + ".pdf", file.Content, new ContentType("application", "pdf"));
        message.Body = body.ToMessageBody();
        await smtp.Submit(doc.CompanyId, sender, smtp.Read(credential), message, ct);
        return message.MessageId;
    }
}

internal sealed class DevelopmentDocumentMailbox(DevelopmentMailPolicy mail, IConfiguration configuration) : IDocumentDeliveryAdapter
{
    public bool Available => mail.Available;

    // The atomic rename and stable job ID make an accepted result recoverable after an interrupted database update.
    public async Task<string> Deliver(FiscalDocument doc, DocumentOutboxMessage job, IssuedDocumentFile file, CancellationToken ct)
    {
        if (!Available || !doc.DevelopmentFixture || job.Recipient is null || !mail.AcceptsAddress(job.Recipient))
            throw new InvalidOperationException("The development delivery adapter is unavailable for this document.");
        var delivery = Read<DeliveryStamp>(doc.Snapshot.Delivery);
        var sender = delivery.Sender;
        if (sender is not { Provider: "platform" } || !mail.AcceptsAddress(sender.SenderEmail))
            throw new InvalidOperationException("An authorized development sender is required.");
        var template = Read<DocumentTemplates>(doc.Snapshot.Templates).Email?.Content ?? throw new InvalidOperationException();
        var reference = "local-" + job.Id.ToString("N");
        var stamped = new LocalDeliveryPayload(reference, doc.Id, sender.SenderEmail, sender.SenderName, job.Recipient,
            mail.AcceptsAddress(sender.ReplyTo) ? sender.ReplyTo : null,
            template.IncludeConfiguredCopies ? sender.Cc.Where(mail.AcceptsAddress).ToArray() : [],
            template.IncludeConfiguredCopies ? sender.Bcc.Where(mail.AcceptsAddress).ToArray() : [],
            RenderEmail(doc, template, job.Recipient, false), doc.Number.Replace('/', '-') + ".pdf", file.Sha256, file.Content);
        var directory = Path.Combine(Path.GetFullPath(configuration["Identity:DevelopmentMailbox"]!), "issued-documents");
        Directory.CreateDirectory(directory);
        var final = Path.Combine(directory, reference + ".json");
        if (File.Exists(final)) return reference;
        var temp = Path.Combine(directory, reference + "-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await File.WriteAllBytesAsync(temp, JsonSerializer.SerializeToUtf8Bytes(stamped, Json), ct);
            try { File.Move(temp, final, overwrite: false); }
            catch (IOException) when (File.Exists(final)) { }
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
        return reference;
    }

    public static RenderedEmail RenderEmail(FiscalDocument doc, EmailTemplate template, string? recipient, bool preview)
    {
        var parties = Read<DocumentParties>(doc.Snapshot.Parties);
        var header = Read<DocumentHeader>(doc.Snapshot.Header);
        return TemplateRules.Render(template, DocumentTemplateValues.Build(doc, parties, header, preview, recipient));
    }
}

internal static class DocumentTemplateValues
{
    public static Dictionary<string, string> Build(FiscalDocument doc, DocumentParties parties, DocumentHeader header,
        bool preview, string? recipient = null)
    {
        var number = preview && string.IsNullOrEmpty(doc.Number) ? "PREVIEW" : doc.Number;
        var credit = doc.Type == "CreditMemo";
        string Amount(decimal value) => PrintMoney(doc, value);
        var items = string.Join("\n", doc.Lines.OrderBy(x => x.Position).Take(20)
            .Select(x => $"{x.ItemCode} · {Money(x.Quantity)} {x.UnitCode} · {Amount(x.Total)}"));
        if (doc.Lines.Count > 20) items += $"\n{doc.Lines.Count - 20} more lines in the attachment.";
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["CompanyName"] = parties.Seller.Name, ["CustomerName"] = parties.Customer.Name, ["CustomerEmail"] = recipient ?? "",
            ["DocumentType"] = Name(doc.Type), ["DocumentNumber"] = number, ["DocumentDate"] = doc.Date.ToString("yyyy-MM-dd"),
            ["DocumentTotal"] = PrintMoney(doc, doc.Total), ["AmountDue"] = PrintMoney(doc, doc.AmountDue),
            ["DueDate"] = doc.DueDate.ToString("yyyy-MM-dd"), ["OriginalInvoiceNumber"] = credit ? header.SourceNumber ?? "" : "",
            ["SalesOrderReference"] = credit ? "" : header.SourceNumber ?? "",
            ["CompanyContactInformation"] = string.Join(" · ", new[] { parties.Seller.Email, parties.Seller.Contact }.Where(x => !string.IsNullOrWhiteSpace(x))),
            ["CreditMemoNumber"] = credit ? number : "", ["CreditMemoDate"] = credit ? doc.Date.ToString("yyyy-MM-dd") : "",
            ["CreditAmount"] = credit ? Amount(doc.Total) : "", ["AdjustmentReason"] = credit ? header.AdjustmentReason ?? "" : "",
            ["CompanyAddress"] = parties.Seller.RegisteredAddress ?? "", ["CompanyTIN"] = parties.Seller.Tin ?? "",
            ["CustomerAddress"] = parties.Customer.RegisteredAddress ?? parties.Customer.BillingAddress ?? "",
            ["BranchName"] = parties.BranchName, ["Currency"] = doc.Currency, ["GrossSales"] = Amount(doc.GrossSales),
            ["DiscountTotal"] = Amount(doc.CommercialDiscount + doc.StatutoryDiscount), ["CommercialDiscount"] = Amount(doc.CommercialDiscount),
            ["StatutoryDiscount"] = Amount(doc.StatutoryDiscount), ["VATAmount"] = Amount(doc.Vat), ["VATableSales"] = Amount(doc.VatableSales),
            ["VATExemptSales"] = Amount(doc.ExemptSales), ["ZeroRatedSales"] = Amount(doc.ZeroRatedSales),
            ["IncomeWithholding"] = Amount(doc.IncomeWithholding), ["VATWithholding"] = Amount(doc.VatWithholding),
            ["WithholdingTotal"] = Amount(doc.IncomeWithholding + doc.VatWithholding), ["PurchaseOrderReference"] = header.PurchaseOrderReference ?? "",
            ["ExternalReference"] = header.ExternalReference ?? "", ["LineItemSummary"] = items
        };
    }
}

