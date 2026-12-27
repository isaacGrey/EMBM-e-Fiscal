using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Embm.EFiscal.Api.Modules.Billing;
using Embm.EFiscal.Api.Modules.CompanyConfiguration;
using Embm.EFiscal.Api.Modules.Documents;
using Embm.EFiscal.Api.Modules.MasterData;
using Embm.EFiscal.Api.Modules.Reporting;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using PdfSharp.Pdf.IO;
using Xunit;

namespace Embm.EFiscal.Api.Tests;

public sealed partial class IdentityTenantTests
{
    private sealed record DocumentFixture(Guid Subscriber, Guid Company, Guid Branch, Guid Customer, Guid Item, Guid Unit, string Path);

    [PostgresFact]
    public async Task SalesReportUsesCommittedCustomFieldsAndKeepsLineMemoSeparateFromDescription()
    {
        using var owner = await BillingBuyer();
        var fixture = await PaidCompany(owner, "REPORT-FIELDS");
        var master = MasterPath(fixture.Subscriber, fixture.Company);
        foreach (var (code, kind) in new[] { ("REGION", "customers"), ("FAMILY", "items"), ("REQUEST", "sales-order-header"), ("NOTE", "sales-order-line") })
            await MasterCreate(owner, master, "custom-fields", code, code, new { recordTypes = new[] { kind }, valueType = "Text", displayOrder = "0" });
        var customer = await Add(owner, master, "customers", "FIELD-BUYER", new { classification = "Corporate",
            custom = new Dictionary<string, string> { ["REGION"] = "North" } });
        var item = await Add(owner, master, "items", "FIELD-SERVICE", new { itemType = "Services", unit = fixture.Unit, price = "100",
            custom = new Dictionary<string, string> { ["FAMILY"] = "Consulting" } });
        var project = await Add(owner, master, "dimensions", "FIELD-PROJECT", new { dimensionType = "Project" });
        const string type = "SalesOrder";
        var order = Input(fixture, type) with { CustomerId = customer,
            Custom = DocumentRules.Freeze(new Dictionary<string, string> { ["REQUEST"] = "REQ-1" }),
            Lines = [new(item, fixture.Unit, "1", null, null, null, null, Description: "Service description",
                ProjectId: project, Custom: DocumentRules.Freeze(new Dictionary<string, string> { ["NOTE"] = "Line field" }), Memo: "Internal memo")] };
        var saved = await CommitDocument(owner, fixture, type, order, await DocPreview(owner, fixture, type, order));
        var view = await Json(owner, fixture.Path + "/SalesOrder/" + saved.GetProperty("id").GetGuid());
        var line = view.GetProperty("lines")[0];
        Assert.Equal("Service description", line.GetProperty("description").GetString());
        Assert.Equal("Internal memo", line.GetProperty("terms").GetProperty("memo").GetString());
        Assert.Equal(project, line.GetProperty("terms").GetProperty("extra").GetProperty("dimensions")[0].GetProperty("id").GetGuid());
        Assert.False(view.GetProperty("header").TryGetProperty("customerReportFields", out _));
        var reports = fixture.Path.Replace("/documents", "/reports");
        var available = await Json(owner, reports + "/builder/columns");
        Assert.Contains(available.EnumerateArray(), field => field.GetProperty("key").GetString() == "custom.sales-order-line.NOTE");
        var date = order.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var path = $"{reports}/builder?from={date}&through={date}&type=SalesOrder&columns=custom.customers.REGION,custom.items.FAMILY,custom.sales-order-header.REQUEST,custom.sales-order-line.NOTE";
        var expected = new[] { "North", "Consulting", "REQ-1", "Line field" };
        var result = await Json(owner, path);
        Assert.Equal(expected, result.GetProperty("items")[0].GetProperty("values").EnumerateArray().Select(value => value.GetString()));
        Assert.Equal(expected, MasterSpreadsheet.Read(await owner.GetByteArrayAsync(path + "&export=true"), "xlsx")[1]);
        await Expect(owner.GetAsync(path.Replace("custom.items.FAMILY", "custom.items.UNKNOWN")), HttpStatusCode.BadRequest);
    }

    [PostgresFact]
    public async Task TransactionRegisterSortsFilteredRecordsAndExcelInTheSameOrder()
    {
        using var owner = await BillingBuyer();
        var fixture = await PaidCompany(owner, "REGISTER-SORT");
        const string type = "SalesOrder";
        var smaller = Input(fixture, type, "2");
        var larger = Input(fixture, type, "10");
        var first = await CommitDocument(owner, fixture, type, smaller, await DocPreview(owner, fixture, type, smaller));
        var second = await CommitDocument(owner, fixture, type, larger, await DocPreview(owner, fixture, type, larger));
        var numbers = new[] { first.GetProperty("number").GetString(), second.GetProperty("number").GetString() };
        var path = fixture.Path + "/SalesOrder/register";
        var filter = $"?branch={fixture.Branch}&q={Uri.EscapeDataString(numbers[0]!.Split('-')[0])}&sort=total";

        var ascending = await Json(owner, path + filter + "&direction=asc");
        Assert.Equal(numbers, DocumentNumbers(ascending));
        var descending = await Json(owner, path + filter + "&direction=desc");
        Assert.Equal(numbers.Reverse(), DocumentNumbers(descending));
        var workbook = MasterSpreadsheet.Read(await owner.GetByteArrayAsync(path + filter + "&direction=desc&export=true&format=xlsx"), "xlsx");
        Assert.Equal(numbers.Reverse(), workbook.Skip(1).Select(row => row[0]));
        Assert.Equal(numbers, DocumentNumbers(await Json(owner, path + "?sort=number&direction=asc")));
        await Expect(owner.GetAsync(path + "?sort=unknown"), HttpStatusCode.BadRequest);

        static IEnumerable<string?> DocumentNumbers(JsonElement result) => result.GetProperty("items")
            .EnumerateArray().Select(row => row.GetProperty("document").GetProperty("number").GetString());
    }

    [PostgresFact]
    public async Task EntryUsesScopedCustomerDefaultsAndCreditsTheOriginalInvoiceCurrency()
    {
        using var owner = await BillingBuyer();
        var fixture = await PaidCompany(owner, "ENTRY-DEFAULTS");
        var master = MasterPath(fixture.Subscriber, fixture.Company);
        var usd = await Add(owner, master, "currencies", "USD", new { precision = "2" });
        await Add(owner, master, "exchange-rates", "USD-NOV", new { currency = usd, rate = "58.50", date = "2026-11-01", source = "Synthetic rate" });
        var term = await Add(owner, master, "payment-terms", "NET15", new { days = "15", method = "CalendarDays" });
        var tax = await Add(owner, master, "tax-groups", "ENTRYVAT", Vat("Exclusive", "2026-01-01"));
        var customer = await Add(owner, master, "customers", "ENTRYBUYER", new { classification = "Corporate", currency = usd,
            paymentTerm = term, taxGroup = tax, email = "entry-buyer@example.test", shippingAddress = "Synthetic shipping address" });
        var item = await Add(owner, master, "items", "ENTRYSERVICE", new { itemType = "Services", unit = fixture.Unit, price = "80", currency = usd });
        var options = await Json(owner, fixture.Path + "/SalesInvoice/options");
        Assert.Equal(usd, Assert.Single(options.GetProperty("currencies").EnumerateArray()).GetProperty("id").GetGuid());
        using var otherOwner = await BillingBuyer();
        var other = await PaidCompany(otherOwner, "ENTRY-OTHER");
        Assert.Empty((await Json(otherOwner, other.Path + "/SalesInvoice/options")).GetProperty("currencies").EnumerateArray());

        var order = Input(fixture, "SalesOrder") with { CustomerId = customer, Lines = [new(item, null, "2", null, null, null, null)] };
        var orderPreview = await DocPreview(owner, fixture, "SalesOrder", order);
        Assert.Equal("USD", orderPreview.GetProperty("currency").GetString());
        Assert.Equal("2026-11-16", orderPreview.GetProperty("dueDate").GetString());
        var savedOrder = await CommitDocument(owner, fixture, "SalesOrder", order, orderPreview);
        var orderId = savedOrder.GetProperty("id").GetGuid();
        var savedDetail = await Json(owner, fixture.Path + "/SalesOrder/" + orderId);
        Assert.Equal("Synthetic shipping address", savedDetail.GetProperty("header").GetProperty("shippingAddress").GetString());
        var orderLines = await Json(owner, fixture.Path + "/SalesOrder/" + orderId + "/source-lines");
        var quoteLine = orderLines.GetProperty("lines")[0].GetProperty("id").GetGuid();
        var invoice = order with { Action = "CommitAndSend", SourceDocumentId = orderId, Lines = [order.Lines![0] with { SourceLineId = quoteLine }] };
        var invoicePreview = await DocPreview(owner, fixture, "SalesInvoice", invoice);
        Assert.Equal("USD", invoicePreview.GetProperty("currency").GetString());
        Assert.Equal("entry-buyer@example.test", invoicePreview.GetProperty("recipient").GetString());
        Assert.Equal("Charge", invoicePreview.GetProperty("salePayment").GetString());
        var savedInvoice = await CommitDocument(owner, fixture, "SalesInvoice", invoice, invoicePreview);
        var invoiceId = savedInvoice.GetProperty("id").GetGuid();
        var invoiceLines = await Json(owner, fixture.Path + "/SalesInvoice/" + invoiceId + "/source-lines");
        var original = invoiceLines.GetProperty("lines")[0].GetProperty("id").GetGuid();
        var memo = invoice with { SourceDocumentId = invoiceId, AdjustmentReason = "One service credited", AdjustmentKind = "Return",
            Lines = [new(item, null, "1", null, null, null, null, SourceLineId: original)] };
        var memoPreview = await DocPreview(owner, fixture, "CreditMemo", memo);
        Assert.Equal("USD", memoPreview.GetProperty("currency").GetString());
        Assert.Equal("entry-buyer@example.test", memoPreview.GetProperty("recipient").GetString());
    }

    [PostgresFact]
    public async Task VerifiedCompanySmtpSubmitsTheCommittedPdfToTheCustomer()
    {
        using var owner = await BillingBuyer();
        var fixture = await PaidCompany(owner, "SMTP-PDF");
        var configuration = _app.Services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>();
        const string settings = "CompanySmtp:ApprovedRelays:0:";
        const string host = "smtp.example.test";
        const string sender = "sender@example.test";
        configuration[settings + "Company"] = fixture.Company.ToString();
        configuration[settings + "Host"] = host;
        configuration[settings + "Port"] = "465";
        configuration[settings + "Sender"] = sender;
        var secret = Guid.NewGuid().ToString("N");
        var messages = new System.Collections.Concurrent.ConcurrentQueue<(string Recipient, byte[]? Attachment)>();
        var connections = 0;
        _smtpSubmission = (profile, credentials, message, _) =>
        {
            Assert.Equal(host, profile.SmtpHost);
            Assert.Equal("implicit-tls", profile.TlsMode);
            Assert.Equal(sender, credentials.Username);
            Assert.Equal(secret, credentials.Password);
            if (message is null) Interlocked.Increment(ref connections);
            else
            {
                using var bytes = new MemoryStream();
                var attachment = message.Attachments.OfType<MimeKit.MimePart>().SingleOrDefault();
                attachment?.Content?.DecodeTo(bytes);
                messages.Enqueue((message.To.Mailboxes.Single().Address, attachment is null ? null : bytes.ToArray()));
            }
            return Task.CompletedTask;
        };
        var senderPath = fixture.Path.Replace("/documents", "/configuration/sender");
        var profile = new SenderProfile("Fictional SMTP sender", sender, null, "custom-smtp", host, 465, "implicit-tls", "password", [], []);
        await Expect(Mutate(owner, senderPath, new SenderUpdate(1, profile, sender, secret), HttpMethod.Put), HttpStatusCode.OK);
        var invoice = Input(fixture, "SalesInvoice");
        Assert.False((await DocPreview(owner, fixture, "SalesInvoice", invoice)).GetProperty("senderConfigured").GetBoolean());
        await Expect(Mutate(owner, senderPath + "/smtp/connect"), HttpStatusCode.OK);
        Assert.Equal(1, connections);
        Assert.False((await Json(owner, senderPath)).GetProperty("senderVerified").GetBoolean());
        await Expect(Mutate(owner, senderPath + "/smtp/send"), HttpStatusCode.OK);
        var testMessage = Assert.Single(messages);
        Assert.Equal(sender, testMessage.Recipient);
        Assert.Null(testMessage.Attachment);
        var before = await Balance(owner, fixture.Subscriber);
        var reviewed = await DocPreview(owner, fixture, "SalesInvoice", invoice);
        Assert.True(reviewed.GetProperty("senderConfigured").GetBoolean());
        var posted = await CommitDocument(owner, fixture, "SalesInvoice", invoice, reviewed);
        var path = fixture.Path + "/SalesInvoice/" + posted.GetProperty("id").GetGuid();
        await WaitForDocument(owner, path, detail => detail.GetProperty("electronicDelivery").GetString() == "AcceptedByProvider");
        var submission = messages.ToArray()[1];
        Assert.Equal("buyer@example.test", submission.Recipient);
        Assert.Equal(await owner.GetByteArrayAsync(path + "/pdf"), submission.Attachment);
        Assert.Equal(before - 1, await Balance(owner, fixture.Subscriber));

        var practiceLine = (await Json(owner, path + "/source-lines")).GetProperty("lines")[0].GetProperty("id").GetGuid();
        DocumentInput Credit(Guid source, Guid line) => Input(fixture, "CreditMemo") with
        {
            Date = ManilaToday(), SourceDocumentId = source, AdjustmentKind = "Return", AdjustmentReason = "Practice return",
            Lines = [new(fixture.Item, fixture.Unit, "1", null, null, null, null, SourceLineId: line)]
        };
        async Task AssertDelivery(HttpClient client, string type, System.Text.Json.JsonElement receipt, int messageIndex)
        {
            var detail = fixture.Path + "/" + type + "/" + receipt.GetProperty("id").GetGuid();
            await WaitForDocument(client, detail, result => result.GetProperty("electronicDelivery").GetString() == "AcceptedByProvider");
            var submitted = messages.ToArray()[messageIndex];
            Assert.Equal("buyer@example.test", submitted.Recipient);
            Assert.Equal(await client.GetByteArrayAsync(detail + "/pdf"), submitted.Attachment);
        }
        var practiceCredit = Credit(posted.GetProperty("id").GetGuid(), practiceLine);
        await AssertDelivery(owner, "CreditMemo", await CommitDocument(owner, fixture, "CreditMemo", practiceCredit,
            await DocPreview(owner, fixture, "CreditMemo", practiceCredit)), 2);

        var today = ManilaToday();
        using var admin = await ConnectorVendor(TenantEndpoints.OnboardClients);
        var permit = new InvoicePermitInput(0, "SYNTHETIC-LIVE-PTI", today, today, today.AddDays(30),
            "SI-", 6, 1, 99, null, null, null);
        var identity = await Json(owner, "/api/auth/me");
        var ownerId = identity.GetProperty("id").GetGuid();
        var ownerEmail = identity.GetProperty("email").GetString()!;
        await Db(async db => await db.Subscribers.Where(x => x.Id == fixture.Subscriber)
            .ExecuteUpdateAsync(x => x.SetProperty(s => s.DevelopmentFixture, false)));
        var preview = await DocPreview(owner, fixture, "SalesInvoice", invoice);
        Assert.True(preview.GetProperty("senderConfigured").GetBoolean());
        var options = await Json(owner, fixture.Path + "/SalesInvoice/options");
        Assert.False(options.GetProperty("canCommit").GetBoolean());

        await Db(async db => await db.Users.Where(x => x.Id == ownerId)
            .ExecuteUpdateAsync(x => x.SetProperty(u => u.DevelopmentFixture, false)));
        using var production = Host("Production");
        var liveSettings = production.Services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>();
        foreach (var field in new[] { "Company", "Host", "Port", "Sender" })
            liveSettings[settings + field] = configuration[settings + field];
        using var live = production.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
        });
        await Login(live, ownerEmail, _password);
        var liveInvoice = invoice with { Date = today };
        var liveBalance = await Balance(live, fixture.Subscriber);
        Assert.True((await Json(live, fixture.Path + "/SalesInvoice/options")).GetProperty("canCommit").GetBoolean());
        var pendingPermit = await DocPreview(live, fixture, "SalesInvoice", liveInvoice);
        Assert.True(pendingPermit.GetProperty("issuanceAllowed").GetBoolean());
        var platformInvoice = await CommitDocument(live, fixture, "SalesInvoice", liveInvoice, pendingPermit);
        var platformInvoiceId = platformInvoice.GetProperty("id").GetGuid();
        Assert.False(platformInvoice.GetProperty("developmentFixture").GetBoolean());
        await AssertDelivery(live, "SalesInvoice", platformInvoice, 3);
        var platformInvoiceLine = (await Json(live, fixture.Path + "/SalesInvoice/" + platformInvoiceId + "/source-lines"))
            .GetProperty("lines")[0].GetProperty("id").GetGuid();
        var platformCredit = Credit(platformInvoiceId, platformInvoiceLine);
        var platformMemo = await CommitDocument(live, fixture, "CreditMemo", platformCredit,
            await DocPreview(live, fixture, "CreditMemo", platformCredit));
        await AssertDelivery(live, "CreditMemo", platformMemo, 4);
        Assert.Equal(liveBalance - 2, await Balance(live, fixture.Subscriber));

        liveSettings[RegulatoryEligibility.RequireIssuanceApproval] = "true";
        liveSettings[RegulatoryEligibility.IssuanceApproval] = "SYNTHETIC-DEPLOYMENT-APPROVAL";
        var blocked = await DocPreview(live, fixture, "SalesInvoice", liveInvoice);
        Assert.False(blocked.GetProperty("issuanceAllowed").GetBoolean());
        await Expect(Mutate(live, fixture.Path + "/SalesInvoice/commit", Operation(liveInvoice, blocked)), HttpStatusCode.Conflict);
        await Db(async db => await db.Subscribers.Where(x => x.Id == fixture.Subscriber)
            .ExecuteUpdateAsync(x => x.SetProperty(s => s.DevelopmentFixture, true)));
        await Expect(Mutate(admin, $"/api/vendor/onboarding/{fixture.Subscriber}/companies/{fixture.Company}/invoice-permit",
            permit, HttpMethod.Put), HttpStatusCode.OK);
        await Db(async db =>
        {
            await db.Subscribers.Where(x => x.Id == fixture.Subscriber)
                .ExecuteUpdateAsync(x => x.SetProperty(s => s.DevelopmentFixture, false));
            foreach (var type in new[] { "SalesInvoice", "CreditMemo" })
            {
                var approval = new RegulatoryAuthorization { SubscriberId = fixture.Subscriber, CompanyId = fixture.Company,
                    BranchId = fixture.Branch, Kind = "PermitToIssue", DocumentType = type };
                db.Add(approval);
                db.Add(new RegulatoryAuthorizationVersion { SubscriberId = fixture.Subscriber, CompanyId = fixture.Company, Number = 1,
                    AuthorizationId = approval.Id, Reference = permit.PermitNumber!, Authority = "Synthetic authority", Solution = "eFiscal",
                    SolutionVersion = "test", Scope = "Synthetic production test", Filename = "synthetic.pdf", ContentType = "application/pdf",
                    Sha256 = new string('0', 64), Size = 1, EffectiveFrom = today, ExpiresOn = today.AddDays(30), SubmittedBy = ownerId });
                db.Add(new RegulatoryAuthorizationReview { SubscriberId = fixture.Subscriber, CompanyId = fixture.Company,
                    AuthorizationId = approval.Id, Number = 1, Sequence = 1, Reviewer = ownerId,
                    Decision = "ExternalAuthorizationDocumented", Reason = "Synthetic approved record" });
            }
            await db.SaveChangesAsync();
        });
        var approved = await DocPreview(live, fixture, "SalesInvoice", liveInvoice);
        Assert.True(approved.GetProperty("issuanceAllowed").GetBoolean());
        var livePosted = await CommitDocument(live, fixture, "SalesInvoice", liveInvoice, approved);
        var liveId = livePosted.GetProperty("id").GetGuid();
        Assert.False(livePosted.GetProperty("developmentFixture").GetBoolean());
        await AssertDelivery(live, "SalesInvoice", livePosted, 5);
        var liveLine = (await Json(live, fixture.Path + "/SalesInvoice/" + liveId + "/source-lines")).GetProperty("lines")[0].GetProperty("id").GetGuid();
        var liveCredit = Credit(liveId, liveLine);
        var liveMemo = await CommitDocument(live, fixture, "CreditMemo", liveCredit, await DocPreview(live, fixture, "CreditMemo", liveCredit));
        await AssertDelivery(live, "CreditMemo", liveMemo, 6);
        Assert.Equal(liveBalance - 4, await Balance(live, fixture.Subscriber));
    }

    [PostgresFact]
    public async Task VatExclusiveDiscountPresentationMatchesLinkedCreditMemo()
    {
        using var owner = await BillingBuyer();
        var fixture = await PaidCompany(owner, "VAT-PRESENTATION");
        var invoice = Input(fixture, "SalesInvoice", "1");
        var line = invoice.Lines![0] with { UnitPrice = "34995.00", VatCode = "VAT", VatPricing = "Exclusive", WhtRate = 1m,
            DiscountGroupIds = [], ManualDiscount = new("Percentage", "20") };
        invoice = invoice with { Lines = [line] };
        var preview = await DocPreview(owner, fixture, "SalesInvoice", invoice);
        AssertAmounts(preview, 38354.52m, 31355.52m, 27996m, 3359.52m, 31075.56m, 279.96m);
        var inclusive = await DocPreview(owner, fixture, "SalesInvoice", invoice with { Lines = [line with { VatPricing = "Inclusive" }] });
        AssertAmounts(inclusive, 34995m, 27996m, 24996.43m, 2999.57m, 27746.04m, 249.96m);
        var zeroRatedLine = line with { VatCode = "ZRT", VatBasis = "Synthetic zero-rated example" };
        var zeroRated = await DocPreview(owner, fixture, "SalesInvoice", invoice with { Lines = [zeroRatedLine] });
        AssertAmounts(zeroRated, 34995m, 27996m, 27996m, 0m, 27716.04m, 279.96m);
        await Expect(Mutate(owner, fixture.Path + "/SalesInvoice/preview",
            invoice with { Lines = [zeroRatedLine with { VatPricing = "Inclusive" }] }), HttpStatusCode.BadRequest);
        var posted = await CommitDocument(owner, fixture, "SalesInvoice", invoice, preview);
        var invoiceId = posted.GetProperty("id").GetGuid();
        var path = fixture.Path + "/SalesInvoice/" + invoiceId;
        var source = (await Json(owner, path + "/source-lines")).GetProperty("lines")[0].GetProperty("id").GetGuid();
        var memo = Input(fixture, "CreditMemo", "1") with { SourceDocumentId = invoiceId,
            AdjustmentKind = "Return", AdjustmentReason = "Test reversal", Lines = [new(fixture.Item, fixture.Unit, "1", null, null, null, null, SourceLineId: source)] };
        var credit = await DocPreview(owner, fixture, "CreditMemo", memo);
        AssertAmounts(credit, 38354.52m, 31355.52m, 27996m, 3359.52m, 31075.56m, 279.96m);
        var originalDetail = await Json(owner, path);
        AssertAmounts(originalDetail, 38354.52m, 31355.52m, 27996m, 3359.52m, 31075.56m, 279.96m);
        Assert.True(originalDetail.GetProperty("creditMemo").GetProperty("canCreate").GetBoolean());
        var postedCredit = await CommitDocument(owner, fixture, "CreditMemo", memo, credit);
        var creditedDetail = await Json(owner, path);
        Assert.False(creditedDetail.GetProperty("creditMemo").GetProperty("canCreate").GetBoolean());
        Assert.True(creditedDetail.GetProperty("creditMemo").GetProperty("fullyCredited").GetBoolean());
        Assert.Contains(creditedDetail.GetProperty("related").EnumerateArray(), row =>
            row.GetProperty("id").GetGuid() == postedCredit.GetProperty("id").GetGuid());
        await Expect(Mutate(owner, fixture.Path + "/CreditMemo/commit", Operation(memo, credit)), HttpStatusCode.BadRequest);

        static void AssertAmounts(JsonElement document, decimal gross, decimal total, decimal baseExVat, decimal vat, decimal due, decimal withholding)
        {
            var presentation = document.GetProperty("salesPresentation");
            var totals = document.GetProperty("totals");
            Assert.Equal(gross, Amount(presentation, "grossSalesIncludingVat"));
            Assert.Equal(total, Amount(presentation, "salesAfterCommercialDiscount"));
            Assert.Equal(baseExVat, Amount(presentation, "salesBeforeStatutoryDiscountExcludingVat"));
            Assert.Equal(vat, Amount(totals, "vat"));
            Assert.Equal(withholding, Amount(totals, "incomeWithholding"));
            Assert.Equal(total, Amount(totals, "total"));
            Assert.Equal(due, Amount(totals, "amountDue"));
        }

        static decimal Amount(JsonElement value, string key) => decimal.Parse(value.GetProperty(key).GetString()!, System.Globalization.CultureInfo.InvariantCulture);
    }

    [PostgresFact]
    public async Task ExcelLineImportFillsOnlyAuthorizedDirectEntryAndLeavesPostingToTheForm()
    {
        using var owner = await BillingBuyer();
        var fixture = await PaidCompany(owner, "LINE-EXCEL");
        var master = MasterPath(fixture.Subscriber, fixture.Company);
        var discount = await Add(owner, master, "discount-groups", "FIVE", new
        {
            category = "Commercial", method = "Percentage", amount = "5", scope = "Line", priority = "10",
            combination = "Exclusive", taxTreatment = "ReduceBase", effectiveFrom = "2026-01-01"
        });
        var account = await Add(owner, master, "accounts", "4000", new { accountType = "Revenue" });
        var balance = await Balance(owner, fixture.Subscriber);
        var invoice = fixture.Path + "/SalesInvoice";
        var order = fixture.Path + "/SalesOrder";
        var header = Assert.Single(MasterSpreadsheet.Read(await owner.GetByteArrayAsync(invoice + "/line-template"), "xlsx"));
        string[] row = ["SERVICE", "2.00", "EA", "100.000001", "VAT", "FIVE", "4000", "Workbook line"];
        var file = MasterSpreadsheet.Write([header, row], "xlsx");
        using var otherOwner = await BillingBuyer();
        var other = await PaidCompany(otherOwner, "LINE-EXCEL-OTHER");
        using var denied = await UploadResponse(otherOwner, invoice + "/line-import", "lines.xlsx", file);
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        var unrelated = await Upload(otherOwner, other.Path + "/SalesInvoice/line-import", "lines.xlsx", file);
        Assert.Empty(unrelated.GetProperty("lines").EnumerateArray());
        Assert.Equal("discountCodes", unrelated.GetProperty("errors")[0].GetProperty("field").GetString());
        await Expect(owner.GetAsync(fixture.Path + "/CreditMemo/line-template"), HttpStatusCode.NotFound);
        using var memoDenied = await UploadResponse(owner, fixture.Path + "/CreditMemo/line-import", "lines.xlsx", file);
        Assert.Equal(HttpStatusCode.NotFound, memoDenied.StatusCode);

        foreach (var path in new[] { order, invoice })
        {
            var loaded = await Upload(owner, path + "/line-import", "lines.xlsx", file);
            Assert.Empty(loaded.GetProperty("errors").EnumerateArray());
            var line = Assert.Single(loaded.GetProperty("lines").EnumerateArray());
            Assert.Equal(fixture.Item, line.GetProperty("itemId").GetGuid());
            Assert.Equal(fixture.Unit, line.GetProperty("unitId").GetGuid());
            Assert.Equal(discount, line.GetProperty("discountGroupIds")[0].GetGuid());
            Assert.Equal(account, line.GetProperty("accountId").GetGuid());
            Assert.Equal("100.000001", line.GetProperty("unitPrice").GetString());
            Assert.Empty((await Json(owner, path + "/register")).GetProperty("items").EnumerateArray());
        }
        Assert.Equal(balance, await Balance(owner, fixture.Subscriber));
    }

    [PostgresFact]
    public async Task EachCompanyHasIndependentOrderInvoiceAndCreditMemoNumbering()
    {
        using var firstOwner = await BillingBuyer();
        using var secondOwner = await BillingBuyer();
        var first = await PaidCompany(firstOwner, "SERIES-A");
        var second = await PaidCompany(secondOwner, "SERIES-B");
        foreach (var (owner, company) in new[] { (firstOwner, first), (secondOwner, second) })
        {
            var order = Input(company, "SalesOrder");
            var saved = await CommitDocument(owner, company, "SalesOrder", order, await DocPreview(owner, company, "SalesOrder", order));
            Assert.Equal("SO-000001", saved.GetProperty("number").GetString());
            var invoice = Input(company, "SalesInvoice");
            var issued = await CommitDocument(owner, company, "SalesInvoice", invoice, await DocPreview(owner, company, "SalesInvoice", invoice));
            Assert.Equal("SI-000001", issued.GetProperty("number").GetString());
            var invoiceId = issued.GetProperty("id").GetGuid();
            var original = await Json(owner, company.Path + "/SalesInvoice/" + invoiceId + "/source-lines");
            var line = original.GetProperty("lines")[0].GetProperty("id").GetGuid();
            var memo = Input(company, "CreditMemo") with { SourceDocumentId = invoiceId, AdjustmentKind = "Return",
                AdjustmentReason = "Synthetic return", Lines = [new(company.Item, company.Unit, "1", null, null, null, null, SourceLineId: line)] };
            var credited = await CommitDocument(owner, company, "CreditMemo", memo, await DocPreview(owner, company, "CreditMemo", memo));
            Assert.Equal("CM-000001", credited.GetProperty("number").GetString());
            var outsider = owner == firstOwner ? secondOwner : firstOwner;
            await Expect(outsider.GetAsync(company.Path + "/SalesInvoice/" + invoiceId), HttpStatusCode.NotFound);
            var report = $"/api/workspace/{company.Subscriber}/companies/{company.Company}/reports/builder?" +
                $"from={order.Date:yyyy-MM-dd}&through={order.Date:yyyy-MM-dd}&layout=summary&groupBy=month&branch={company.Branch}";
            await Expect(outsider.GetAsync(report + "&export=true"), HttpStatusCode.NotFound);
            var summary = await Json(owner, report);
            var totals = Assert.Single(summary.GetProperty("totals").EnumerateArray());
            Assert.Equal(3, totals.GetProperty("count").GetInt64());
            Assert.Equal(2, totals.GetProperty("credits").GetInt64());
            var spreadsheet = MasterSpreadsheet.Read(await owner.GetByteArrayAsync(report + "&export=true"), "xlsx");
            Assert.Contains("Credits used", spreadsheet[0]);
            Assert.Equal("2", spreadsheet[^1][Array.IndexOf(spreadsheet[0], "Credits used")]);
        }
    }

    [PostgresFact]
    public async Task VendorFiscalDefaultsAreScopedAndNewInvoicesPinThePublishedLayout()
    {
        const string path = "/api/vendor/fiscal-defaults";
        using var vendor = await ConnectorVendor(FiscalDefaults.Manage);
        using var ungranted = await ConnectorVendor();
        using var owner = await BillingBuyer();
        var f = await PaidCompany(owner, "FISCAL");
        var master = MasterPath(f.Subscriber, f.Company);
        await Expect(owner.GetAsync(path), HttpStatusCode.Forbidden);
        await Expect(ungranted.GetAsync(path), HttpStatusCode.Forbidden);
        await Expect(Mutate(owner, path, new { }, HttpMethod.Put), HttpStatusCode.Forbidden);
        await Expect(Mutate(ungranted, path + "/invoice-preview", new { paper = "A4" }), HttpStatusCode.Forbidden);
        var initial = await Json(vendor, path);
        var revision = initial.GetProperty("revision").GetInt32();
        var priorPaper = initial.GetProperty("invoicePaper").GetString();
        var paper = priorPaper == "A4" ? "Letter" : "A4";
        var initialChoices = initial.GetProperty("choiceIds").EnumerateArray().Select(x => x.GetString()!).ToArray();
        var changedChoices = initialChoices.Except(["wht-goods"]).ToArray();
        var config = $"/api/workspace/{f.Subscriber}/companies/{f.Company}/configuration/templates/pdf/invoice";
        var input = Input(f, "SalesInvoice", "1");
        async Task<(string Path, byte[] Pdf, int Version)> Commit()
        {
            var preview = await DocPreview(owner, f, "SalesInvoice", input);
            var row = await CommitDocument(owner, f, "SalesInvoice", input, preview, Guid.NewGuid().ToString("N"));
            var record = f.Path + "/SalesInvoice/" + row.GetProperty("id").GetGuid();
            var detail = await WaitForDocument(owner, record, x => x.GetProperty("electronicDelivery").GetString() == "AcceptedByProvider");
            return (record, await owner.GetByteArrayAsync(record + "/pdf"), detail.GetProperty("templates").GetProperty("pdf").GetProperty("version").GetInt32());
        }
        var before = await Commit();
        try
        {
            var style = new InvoiceTemplateStyle("serif", 11, "#215880", 15, "Synthetic footer",
                "Invoice date {{DocumentDate}}", "Questions? Contact {{CompanyName}}.",
                DocumentNotePosition: "after-items", DocumentFooterPosition: "before-permit");
            FiscalChoice[] classifications =
            [
                new("custom-vat", "VAT", "Shared VAT preset", Rate: 12m, Classification: "VATable", Treatment: "Exclusive"),
                new("custom-cwt", "WHT", "Shared CWT preset", Rate: 2m, Classification: "CreditableWithholding", Treatment: "NetSales"),
                new("custom-promo", "Discount", "Shared promotion preset", Rate: 3.5m, Classification: "Commercial", Treatment: "Line")
            ];
            var published = changedChoices.Concat(classifications.Select(x => x.Id)).ToArray();
            await Expect(Mutate(vendor, path, new { expectedRevision = revision, choiceIds = new[] { "invented" }, invoicePaper = paper },
                HttpMethod.Put), HttpStatusCode.BadRequest);
            await Expect(Mutate(vendor, path + "/invoice-preview", new { paper, style = style with { DocumentNote = "{{CustomerEmail}}" } }),
                HttpStatusCode.BadRequest);
            await Expect(Mutate(vendor, path + "/invoice-preview", new { paper, style = style with { DocumentNotePosition = "over-issuer" } }),
                HttpStatusCode.BadRequest);
            await Expect(Mutate(vendor, path, new { expectedRevision = revision, choiceIds = published, invoicePaper = paper,
                invoiceStyle = style, customChoices = classifications,
                referenceEdits = new[] { new FiscalReferenceEdit("exclusive", "Synthetic VAT preset", null, 40m) } },
                HttpMethod.Put), HttpStatusCode.BadRequest);
            var referenceEdits = new[] { new FiscalReferenceEdit("exclusive", "Synthetic VAT preset", "Vendor guidance"),
                new FiscalReferenceEdit("wht-services", "Synthetic CWT services", "Vendor guidance") };
            await Expect(Mutate(vendor, path, new { expectedRevision = revision, choiceIds = published, invoicePaper = paper,
                invoiceStyle = style, customChoices = classifications, referenceEdits },
                HttpMethod.Put), HttpStatusCode.OK);
            var catalog = (await Json(vendor, path)).GetProperty("choices").EnumerateArray().ToArray();
            Assert.Equal("Synthetic VAT preset", Assert.Single(catalog, choice => choice.GetProperty("id").GetString() == "exclusive").GetProperty("label").GetString());
            Assert.DoesNotContain(catalog, choice => choice.GetProperty("id").GetString() == "commercial-5");
            Assert.Equal(new[] { "SC", "PWD", "NAAC", "MOV", "SP" }, catalog.Where(choice => choice.GetProperty("group").GetString() == "Discount" && !choice.GetProperty("id").GetString()!.StartsWith("custom-")).Select(choice => choice.GetProperty("code").GetString()));
            await Expect(Mutate(vendor, path, new { expectedRevision = revision, choiceIds = initialChoices, invoicePaper = priorPaper },
                HttpMethod.Put), HttpStatusCode.Conflict);
            using var otherOwner = await BillingBuyer();
            var other = await PaidCompany(otherOwner, "FISCAL-OTHER");
            foreach (var (client, company) in new[] { (owner, f), (otherOwner, other) })
            {
                var choices = (await Json(client, MasterPath(company.Subscriber, company.Company))).GetProperty("fiscalChoices");
                Assert.Equal(published, choices.EnumerateArray().Select(x => x.GetProperty("id").GetString()));
                var presets = (await Json(client, MasterPath(company.Subscriber, company.Company))).GetProperty("lineDiscountPresets");
                var promo = Assert.Single(presets.EnumerateArray(), x => x.GetProperty("id").GetString() == "custom-promo");
                Assert.Equal(3.5m, promo.GetProperty("rate").GetDecimal());
                Assert.All(presets.EnumerateArray(), x => Assert.Equal(JsonValueKind.String, x.GetProperty("transactionId").ValueKind));
                foreach (var type in new[] { "SalesOrder", "SalesInvoice" })
                {
                    var draft = Input(company, type);
                    var discounted = draft with { Lines = [draft.Lines![0] with { DiscountGroupIds = [promo.GetProperty("transactionId").GetGuid()] }] };
                    var quote = await DocPreview(client, company, type, discounted);
                    Assert.Equal("3.5", quote.GetProperty("totals").GetProperty("commercialDiscount").GetString());
                    Assert.Equal("108.08", quote.GetProperty("totals").GetProperty("total").GetString());
                }
                var options = await Json(client, company.Path + "/SalesInvoice/options");
                Assert.Contains(options.GetProperty("cwtChoices").EnumerateArray(), x => x.GetProperty("id").GetString() == "custom-cwt");
                Assert.Contains(options.GetProperty("cwtChoices").EnumerateArray(), x => x.GetProperty("id").GetString() == "wht-services" &&
                    x.GetProperty("label").GetString() == "Synthetic CWT services" && x.GetProperty("rate").GetDecimal() == 2m);
            }
            var defaultContent = (await Json(owner, config)).GetProperty("defaultContent");
            Assert.Equal(paper, defaultContent.GetProperty("pageSize").GetString());
            Assert.Equal(style.Footer, defaultContent.GetProperty("footer").GetString());
            Assert.Equal(style.DocumentNote, defaultContent.GetProperty("documentNote").GetString());
            Assert.Equal("after-items", defaultContent.GetProperty("documentNotePosition").GetString());
            Assert.Equal("before-permit", defaultContent.GetProperty("documentFooterPosition").GetString());
            Assert.True(defaultContent.GetProperty("standardFiscalLayout").GetBoolean());
            await Expect(Mutate(owner, config, new { }), HttpStatusCode.Forbidden);
            var after = await Commit();
            Assert.Equal(before.Version + 1, after.Version);
            Assert.Equal(before.Pdf, await owner.GetByteArrayAsync(before.Path + "/pdf"));
            using var issued = PdfReader.Open(new MemoryStream(after.Pdf));
            using var previewResponse = await Mutate(vendor, path + "/invoice-preview", new { paper, style });
            Assert.Equal(HttpStatusCode.OK, previewResponse.StatusCode);
            using var sample = PdfReader.Open(new MemoryStream(await previewResponse.Content.ReadAsByteArrayAsync()));
            static bool ContainsDemoLogo(PdfSharp.Pdf.PdfPage page)
            {
                var images = page.Elements.GetDictionary("/Resources")?.Elements.GetDictionary("/XObject");
                return images is not null && images.Elements.Keys.Any(key =>
                    images.Elements.GetDictionary(key)?.Elements.GetInteger("/Width") == 1024);
            }
            Assert.True(ContainsDemoLogo(sample.Pages[0]));
            Assert.False(ContainsDemoLogo(issued.Pages[0]));
            Assert.Equal(paper == "A4" ? 595 : 612, (int)Math.Round(issued.Pages[0].Width.Point));
            Assert.Equal(issued.Pages[0].Width, sample.Pages[0].Width);
            using var standardSample = await Mutate(vendor, path + "/invoice-preview", new { paper = "A4",
                style = new InvoiceTemplateStyle(DocumentNote: "Sample note", DocumentFooter: "Sample footer",
                    DocumentNotePosition: "after-items", DocumentFooterPosition: "before-permit") });
            Assert.Equal(HttpStatusCode.OK, standardSample.StatusCode);
            using var standardPdf = PdfReader.Open(await standardSample.Content.ReadAsStreamAsync(), PdfDocumentOpenMode.Import);
            Assert.Equal(1, standardPdf.PageCount);
            foreach (var variant in new[] { "B1", "B2", "B3", "B4", "B5" })
            {
                using var platformSample = await Mutate(vendor, path + "/invoice-preview", new { paper, style, variant });
                using var companySample = await Mutate(owner, f.Path + "/template-preview/SalesInvoice?variant=" + variant);
                Assert.Equal(HttpStatusCode.OK, platformSample.StatusCode);
                Assert.Equal(HttpStatusCode.OK, companySample.StatusCode);
                Assert.Equal("application/pdf", platformSample.Content.Headers.ContentType?.MediaType);
                Assert.Equal("application/pdf", companySample.Content.Headers.ContentType?.MediaType);
                using var platformPdf = PdfReader.Open(await platformSample.Content.ReadAsStreamAsync(), PdfDocumentOpenMode.Import);
                Assert.True(ContainsDemoLogo(platformPdf.Pages[0]));
            }
            await Expect(Mutate(vendor, path + "/invoice-preview", new { paper, style, variant = "B6" }), HttpStatusCode.BadRequest);
            FiscalChoice[] revised = [classifications[0], classifications[1] with { Label = "Revised CWT preset", Rate = 3m }];
            var remaining = published.Where(id => id != "custom-promo").ToArray();
            await Expect(Mutate(vendor, path, new { expectedRevision = revision + 1, choiceIds = remaining,
                invoicePaper = paper, invoiceStyle = style, customChoices = revised }, HttpMethod.Put), HttpStatusCode.OK);
            var current = (await Json(owner, master)).GetProperty("fiscalChoices").EnumerateArray().ToArray();
            Assert.DoesNotContain(current, choice => choice.GetProperty("id").GetString() == "custom-promo");
            var edited = Assert.Single(current, choice => choice.GetProperty("id").GetString() == "custom-cwt");
            Assert.Equal("Revised CWT preset", edited.GetProperty("label").GetString());
            Assert.Equal(3m, edited.GetProperty("rate").GetDecimal());
            Assert.Equal(after.Pdf, await owner.GetByteArrayAsync(after.Path + "/pdf"));
        }
        finally
        {
            // Integration tests share an isolated loopback database and start from its original catalog.
            await Db(async db => await db.Set<FiscalDefaultsVersion>().Where(x => x.Revision > revision).ExecuteDeleteAsync());
        }
    }

    [PostgresFact]
    public async Task InvoiceCommitIsIdempotentScopedAndImmutableWithOriginalPdfAndEmail()
    {
        using var owner = await BillingBuyer();
        var f = await PaidCompany(owner, "INVOICE");
        var terms = await Add(owner, MasterPath(f.Subscriber, f.Company), "payment-terms", "NET15", new { days = "15", method = "CalendarDays" });
        var invoice = Input(f, "SalesInvoice", "2");
        var message = await Json(owner, f.Path + "/SalesInvoice/email-message");
        Assert.Contains("Dear {{CustomerName}}", message.GetProperty("body").GetString());
        Assert.Contains(message.GetProperty("variables").EnumerateArray(), field => field.GetString() == "VATAmount");
        var doc = invoice with { PaymentTermId = terms, Lines = [invoice.Lines![0] with { UnitPrice = "100.000001" }],
            EmailBody = "Invoice {{DocumentNumber}} totals {{DocumentTotal}}. VAT {{VATAmount}}." };
        await Expect(Mutate(owner, f.Path + "/SalesInvoice/email-preview", doc with { EmailBody = "{{PrivateKey}}" }), HttpStatusCode.BadRequest);
        var balanceBefore = await Balance(owner, f.Subscriber);
        var preview = await DocPreview(owner, f, "SalesInvoice", doc);
        Assert.Equal(JsonValueKind.Null, preview.GetProperty("documentNumber").ValueKind);
        Assert.Equal("224", preview.GetProperty("totals").GetProperty("total").GetString());
        var quoted = Assert.Single(preview.GetProperty("lines").EnumerateArray());
        Assert.Equal("100.000001", quoted.GetProperty("unitPrice").GetString());
        Assert.Equal("200", quoted.GetProperty("vatableSales").GetString());
        Assert.Equal("24", quoted.GetProperty("vat").GetString());
        Assert.Equal("2026-11-16", preview.GetProperty("dueDate").GetString());
        using (var pdf = await Mutate(owner, f.Path + "/SalesInvoice/pdf-preview", doc))
        {
            Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
            Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(await pdf.Content.ReadAsByteArrayAsync()));
        }
        var email = await RequestJson(owner, f.Path + "/SalesInvoice/email-preview", doc);
        Assert.Contains("PREVIEW", email.GetProperty("subject").GetString());
        Assert.Equal("Invoice PREVIEW totals ₱224.00. VAT ₱24.00.", email.GetProperty("body").GetString());
        Assert.Equal(balanceBefore, await Balance(owner, f.Subscriber));
        Assert.Empty((await Json(owner, f.Path + "/SalesInvoice/register")).GetProperty("items").EnumerateArray());
        var key = Guid.NewGuid().ToString("N");
        var first = await CommitDocument(owner, f, "SalesInvoice", doc, preview, key);
        var id = first.GetProperty("id").GetGuid();
        Assert.Equal("SI-000001", first.GetProperty("number").GetString());
        var replay = await CommitDocument(owner, f, "SalesInvoice", doc, preview, key);
        Assert.Equal(id, replay.GetProperty("id").GetGuid());
        Assert.Equal(id, (await Json(owner, f.Path + "/commit-result/" + key)).GetProperty("id").GetGuid());
        Assert.Equal(balanceBefore - 1, await Balance(owner, f.Subscriber));
        await Expect(Mutate(owner, f.Path + "/SalesInvoice/commit", new { key, confirmation = preview.GetProperty("confirmation").GetString(),
            document = doc with { Remarks = "Changed request" } }), HttpStatusCode.Conflict);
        var recordPath = f.Path + "/SalesInvoice/" + id;
        var detail = await WaitForDocument(owner, recordPath, row => row.GetProperty("electronicDelivery").GetString() == "AcceptedByProvider");
        Assert.Equal("AwaitingConnection", detail.GetProperty("accounting").GetString());
        Assert.True(detail.GetProperty("header").GetProperty("exactPdfUnitPrice").GetBoolean());
        var savedLine = Assert.Single(detail.GetProperty("lines").EnumerateArray());
        var structured = await Json(owner, recordPath + "/structured");
        var fiscal = structured.GetProperty("data").GetProperty("fiscalSnapshot");
        var structuredLine = Assert.Single(fiscal.GetProperty("lines").EnumerateArray());
        foreach (var field in new[] { "unitPrice", "gross", "vatableSales", "vat", "total" })
        {
            Assert.Equal(quoted.GetProperty(field).GetString(), savedLine.GetProperty(field).GetString());
            Assert.Equal(quoted.GetProperty(field).GetString(), structuredLine.GetProperty(field).GetString());
        }
        Assert.Equal(preview.GetProperty("totals").GetProperty("total").GetString(), fiscal.GetProperty("totals").GetProperty("total").GetString());
        Assert.Equal("AuthorizationRequired", detail.GetProperty("regulator").GetString());
        var sha = detail.GetProperty("file").GetProperty("sha256").GetString();
        var bytes = await owner.GetByteArrayAsync(recordPath + "/pdf");
        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)), sha);
        using (var pdf = PdfReader.Open(new MemoryStream(bytes))) Assert.True(pdf.PageCount >= 1);
        var envelope = Assert.Single(detail.GetProperty("delivery").EnumerateArray());
        Assert.Equal(sha, envelope.GetProperty("attachmentSha256").GetString());
        var provider = envelope.GetProperty("providerReference").GetString();
        using (var parsed = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(_mail, "issued-documents", provider + ".json"))))
        {
            Assert.Equal("buyer@example.test", parsed.RootElement.GetProperty("recipient").GetString());
            Assert.Equal("Invoice SI-000001 totals ₱224.00. VAT ₱24.00.", parsed.RootElement.GetProperty("message").GetProperty("body").GetString());
            Assert.Equal(bytes, parsed.RootElement.GetProperty("attachment").GetBytesFromBase64());
        }
        await Expect(Mutate(owner, recordPath, new { }, HttpMethod.Put), HttpStatusCode.NotFound);
        await Expect(Mutate(owner, recordPath, null, HttpMethod.Delete), HttpStatusCode.NotFound);
        await Db(async db =>
        {
            var rejected = await Assert.ThrowsAsync<PostgresException>(() => db.FiscalDocuments.Where(x => x.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Number, "ALTERED")));
            Assert.Equal("P0001", rejected.SqlState);
            rejected = await Assert.ThrowsAsync<PostgresException>(() => db.FiscalDocumentLines.Where(x => x.DocumentId == id).ExecuteDeleteAsync());
            Assert.Equal("P0001", rejected.SqlState);
            Assert.Equal(1, await db.CreditLedgerEntries.CountAsync(x => x.SubscriberId == f.Subscriber && x.DocumentId == id && x.EventType == "Consumption"));
        });
        await Expect(Mutate(owner, recordPath + "/resend", new { key = Guid.NewGuid().ToString("N"), recipient = "unrelated@example.test" }), HttpStatusCode.BadRequest);
        var resend = new { key = Guid.NewGuid().ToString("N"), recipient = "authorized-copy@example.test" };
        await Expect(Mutate(owner, recordPath + "/resend", resend), HttpStatusCode.Accepted);
        await Expect(Mutate(owner, recordPath + "/resend", resend), HttpStatusCode.Accepted);
        var after = await WaitForDocument(owner, recordPath, row => row.GetProperty("delivery").GetArrayLength() == 2);
        Assert.All(after.GetProperty("delivery").EnumerateArray(), attempt => Assert.Equal(sha, attempt.GetProperty("attachmentSha256").GetString()));
        Assert.Equal(balanceBefore - 1, await Balance(owner, f.Subscriber));

        var (outsiderTenant, _, outsiderEmail) = await SeedSubscriber();
        using var outsider = Browser();
        await Login(outsider, outsiderEmail, _password);
        await Expect(outsider.GetAsync(recordPath), HttpStatusCode.NotFound);
        await Expect(outsider.GetAsync(recordPath + "/pdf"), HttpStatusCode.NotFound);
        var outsiderCompany = await CreateCompany(outsider, outsiderTenant, "FOREIGN");
        await Expect(outsider.GetAsync(DocPath(outsiderTenant, outsiderCompany) + "/SalesInvoice/" + id), HttpStatusCode.NotFound);
    }

    [PostgresFact]
    public async Task BranchClassRequirementIsScopedAndOriginalClassIsPinned()
    {
        using var owner = await BillingBuyer();
        var f = await PaidCompany(owner, "CLASS");
        using var provisioner = await ConnectorVendor(TenantEndpoints.OnboardClients);
        var branches = $"/api/vendor/onboarding/{f.Subscriber}/companies/{f.Company}/branches";
        using var savedBranch = await Mutate(provisioner, branches, Branch("CLASSREQ") with { RequireClass = true });
        Assert.Equal(HttpStatusCode.Created, savedBranch.StatusCode);
        var requiredBranch = (await savedBranch.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var master = MasterPath(f.Subscriber, f.Company);
        var classId = await Add(owner, master, "dimensions", "CLASS", new { dimensionType = "Class" });
        var department = await Add(owner, master, "dimensions", "DEPT", new { dimensionType = "Department" });
        var choices = await Json(owner, master + "/dimensions/lookup?dimensionType=Class&include=" + department);
        Assert.Equal(classId, Assert.Single(choices.EnumerateArray()).GetProperty("id").GetGuid());

        var order = Input(f, "SalesOrder") with { Date = ManilaToday() };
        await DocPreview(owner, f, "SalesOrder", order);
        order = order with { BranchId = requiredBranch };
        await Expect(Mutate(owner, f.Path + "/SalesOrder/preview", order), HttpStatusCode.BadRequest);
        await Expect(Mutate(owner, f.Path + "/SalesOrder/preview", order with { ClassId = department }), HttpStatusCode.BadRequest);
        var invoice = Input(f, "SalesInvoice") with { BranchId = requiredBranch, Date = order.Date, ClassId = classId };
        await Expect(Mutate(owner, f.Path + "/SalesInvoice/preview", invoice with { ClassId = null }), HttpStatusCode.BadRequest);
        var receipt = await CommitDocument(owner, f, "SalesInvoice", invoice, await DocPreview(owner, f, "SalesInvoice", invoice));
        var id = receipt.GetProperty("id").GetGuid();
        var original = await Json(owner, f.Path + $"/SalesInvoice/{id}/source-lines");
        Assert.Equal(classId, original.GetProperty("class").GetProperty("id").GetGuid());

        var credit = Input(f, "CreditMemo") with { BranchId = requiredBranch, Date = invoice.Date, SourceDocumentId = id,
            AdjustmentKind = "Return", AdjustmentReason = "Synthetic return",
            Lines = [new(f.Item, f.Unit, "1", null, null, null, null, SourceLineId: original.GetProperty("lines")[0].GetProperty("id").GetGuid())] };
        var cloned = await CommitDocument(owner, f, "CreditMemo", credit, await DocPreview(owner, f, "CreditMemo", credit));
        var detail = await Json(owner, f.Path + "/CreditMemo/" + cloned.GetProperty("id").GetGuid());
        Assert.Equal(classId, detail.GetProperty("header").GetProperty("class").GetProperty("id").GetGuid());
    }

    [PostgresFact]
    public async Task ZeroBalanceOrderCanSaveAndConcurrentInvoicesCannotOverallocateItsLines()
    {
        using var owner = await BillingBuyer();
        var f = await PaidCompany(owner, "ORDER");
        await Db(async db =>
        {
            await db.CreditLots.Where(x => x.SubscriberId == f.Subscriber)
                .ExecuteUpdateAsync(p => p.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        });
        Assert.Equal(0, await Balance(owner, f.Subscriber));
        var order = Input(f, "SalesOrder", "3") with { AllowPartial = true, PurchaseOrderReference = "SYN-ORDER-REFERENCE" };
        var plan = await DocPreview(owner, f, "SalesOrder", order);
        Assert.Equal(JsonValueKind.Null, plan.GetProperty("availableCredits").ValueKind);
        var saved = await CommitDocument(owner, f, "SalesOrder", order, plan);
        var orderId = saved.GetProperty("id").GetGuid();
        await Expect(owner.GetAsync(f.Path + "/SalesOrder/" + orderId + "/structured"), HttpStatusCode.NotFound);
        await Db(async db => Assert.False(await db.ReportingPreparations.AnyAsync(x => x.DocumentId == orderId)));
        Assert.Equal(0, saved.GetProperty("credits").GetInt32());
        var earlyInvoice = Input(f, "SalesInvoice", "1");
        using (var blocked = await Mutate(owner, f.Path + "/SalesInvoice/commit", Operation(earlyInvoice,
            await DocPreview(owner, f, "SalesInvoice", earlyInvoice))))
        {
            Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
            Assert.Contains("No Save & Send Credits", await blocked.Content.ReadAsStringAsync());
        }
        var who = (await Json(owner, "/api/auth/me")).GetProperty("id").GetGuid();
        await Db(async db => await new CreditEngine(db).Adjust(f.Subscriber, who, 2, "support-approval", "Synthetic credit grant for order test", DateTimeOffset.UtcNow, default));
        var source = await Json(owner, f.Path + "/SalesOrder/" + orderId + "/source-lines");
        var lineId = source.GetProperty("lines")[0].GetProperty("id").GetGuid();
        var choices = f.Path + $"/SalesInvoice/customer-sources?customer={f.Customer}&branch={f.Branch}&q=order-reference";
        var open = Assert.Single((await Json(owner, choices)).EnumerateArray());
        Assert.Equal(orderId, open.GetProperty("id").GetGuid());
        Assert.Equal("SYN-ORDER-REFERENCE", open.GetProperty("reference").GetString());
        Assert.Equal("336", open.GetProperty("remainingAmount").GetString());
        Assert.Equal("Open", open.GetProperty("status").GetString());
        var otherCustomer = await Add(owner, MasterPath(f.Subscriber, f.Company), "customers", "OTHER", new { classification = "Corporate" });
        Assert.Empty((await Json(owner, f.Path + $"/SalesInvoice/customer-sources?customer={otherCustomer}&branch={f.Branch}")).EnumerateArray());
        using var provisioner = await ConnectorVendor(TenantEndpoints.OnboardClients);
        using var sibling = await Mutate(provisioner, $"/api/vendor/onboarding/{f.Subscriber}/companies/{f.Company}/branches",
            Branch("OTHER"));
        Assert.Equal(HttpStatusCode.Created, sibling.StatusCode);
        var otherBranch = (await sibling.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Empty((await Json(owner, f.Path + $"/SalesInvoice/customer-sources?customer={f.Customer}&branch={otherBranch}")).EnumerateArray());
        await Expect(owner.GetAsync(f.Path + $"/SalesOrder/{orderId}/source-lines?customer={f.Customer}&branch={otherBranch}"), HttpStatusCode.NotFound);
        Assert.Equal(2, await Balance(owner, f.Subscriber));
        var partial = Input(f, "SalesInvoice", "2") with { SourceDocumentId = orderId,
            Lines = [new DocumentLineInput(f.Item, f.Unit, "2", null, null, null, null, SourceLineId: lineId)] };
        await Expect(Mutate(owner, f.Path + "/SalesInvoice/preview", partial with { BranchId = otherBranch }), HttpStatusCode.BadRequest);
        var quote = await DocPreview(owner, f, "SalesInvoice", partial);
        var outstanding = await Task.WhenAll(Mutate(owner, f.Path + "/SalesInvoice/commit", Operation(partial, quote)),
            Mutate(owner, f.Path + "/SalesInvoice/commit", Operation(partial, quote)));
        try
        {
            Assert.Single(outstanding, x => x.StatusCode == HttpStatusCode.OK);
            Assert.Single(outstanding, x => x.StatusCode == HttpStatusCode.BadRequest);
        }
        finally { foreach (var response in outstanding) response.Dispose(); }
        source = await Json(owner, f.Path + "/SalesOrder/" + orderId + "/source-lines");
        Assert.Equal("1", source.GetProperty("lines")[0].GetProperty("remainingQuantity").GetString());
        var remaining = Assert.Single((await Json(owner, choices)).EnumerateArray());
        Assert.Equal("112", remaining.GetProperty("remainingAmount").GetString());
        Assert.Equal("Partially invoiced", remaining.GetProperty("status").GetString());
        Assert.Equal(1, await Balance(owner, f.Subscriber));
        await Db(async db =>
        {
            Assert.False(await db.DocumentOutboxMessages.AnyAsync(x => x.DocumentId == orderId && x.Kind != "Accounting"));
            Assert.False(await db.CreditLedgerEntries.AnyAsync(x => x.DocumentId == orderId));
        });
        var detail = await Json(owner, f.Path + "/SalesOrder/" + orderId);
        Assert.Equal("NotApplicable", detail.GetProperty("electronicDelivery").GetString());
        Assert.Equal("NotApplicable", detail.GetProperty("regulator").GetString());
        Assert.True(detail.GetProperty("salesInvoice").GetProperty("canCreate").GetBoolean());
        Assert.False(detail.GetProperty("salesInvoice").GetProperty("fullyInvoiced").GetBoolean());

        var final = partial with { Lines = [partial.Lines![0] with { Quantity = "1" }] };
        var finalQuote = await DocPreview(owner, f, "SalesInvoice", final);
        var finalInvoice = await CommitDocument(owner, f, "SalesInvoice", final, finalQuote);
        detail = await Json(owner, f.Path + "/SalesOrder/" + orderId);
        Assert.False(detail.GetProperty("salesInvoice").GetProperty("canCreate").GetBoolean());
        Assert.True(detail.GetProperty("salesInvoice").GetProperty("fullyInvoiced").GetBoolean());
        var related = detail.GetProperty("related").EnumerateArray().ToArray();
        Assert.Equal(2, related.Length);
        Assert.Contains(related, invoice => invoice.GetProperty("id").GetGuid() == finalInvoice.GetProperty("id").GetGuid());
        Assert.Empty((await Json(owner, choices)).EnumerateArray());
        using var duplicate = await Mutate(owner, f.Path + "/SalesInvoice/commit", Operation(final, finalQuote));
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
        Assert.Contains("exceeds what remains invoiceable", await duplicate.Content.ReadAsStringAsync());
        Assert.Equal(0, await Balance(owner, f.Subscriber));
    }

    private async Task<DocumentFixture> PaidCompany(HttpClient owner, string code, long invoiceInitial = 1)
    {
        var checkout = await StartOrder(owner, "/api/billing", Order("InitialSubscription"));
        var paid = await Simulate(owner, checkout.GetProperty("id").GetGuid(), "paid");
        var subscriber = paid.GetProperty("subscriberId").GetGuid();
        var company = await CreateCompany(owner, subscriber, code);
        var active = (await Json(owner, "/api/workspace")).GetProperty("active");
        var branch = active.GetProperty("branchId").GetGuid();
        return await ConfigureDocumentCompany(owner, subscriber, company, branch, invoiceInitial);
    }

    private async Task<DocumentFixture> ConfigureDocumentCompany(HttpClient owner, Guid subscriber, Guid company, Guid branch, long invoiceInitial = 1)
    {
        var master = MasterPath(subscriber, company);
        var unit = await Add(owner, master, "units", "EA", new { symbol = "ea" });
        var tax = await Add(owner, master, "tax-groups", "VAT", Vat("Exclusive", "2026-01-01"));
        var item = await Add(owner, master, "items", "SERVICE", new { itemType = "Services", unit, price = "100",
            description = "Original committed service", taxGroup = tax });
        var customer = await Add(owner, master, "customers", "BUYER", new { classification = "Corporate", email = "buyer@example.test",
            registeredName = "Original buyer", invoiceRecipients = new[] { "authorized-copy@example.test" } });
        var path = DocPath(subscriber, company);
        var configured = (await Json(owner, path + "/numbering")).GetProperty("series").EnumerateArray()
            .Select(x => x.GetProperty("type").GetString()).ToHashSet();
        using var vendor = await ConnectorVendor(TenantEndpoints.OnboardClients);
        var numbering = $"/api/vendor/onboarding/{subscriber}/companies/{company}/documents/numbering";
        foreach (var kind in new[] { "SalesInvoice", "CreditMemo", "SalesOrder" })
        {
            if (configured.Contains(kind)) continue;
            var prefix = kind == "SalesInvoice" ? "SI-" : kind == "CreditMemo" ? "CM-" : "SO-";
            await Expect(Mutate(vendor, numbering + "/" + kind, new { effectiveFrom = "2026-01-01", prefix,
                digits = kind == "SalesInvoice" && invoiceInitial == 999 ? 3 : 6, initialNumber = kind == "SalesInvoice" ? invoiceInitial : 1,
                expectedRevision = 0 }), HttpStatusCode.OK);
        }
        var sender = new SenderProfile("Synthetic sender", "sender@example.test", null, "platform", null, null, null, null, [], []);
        await Expect(Mutate(owner, $"/api/workspace/{subscriber}/companies/{company}/configuration/sender", new SenderUpdate(0, sender), HttpMethod.Put),
            HttpStatusCode.OK);
        return new(subscriber, company, branch, customer, item, unit, path);
    }

    private static string DocPath(Guid subscriber, Guid company) => $"/api/workspace/{subscriber}/companies/{company}/documents";
    private static DocumentInput Input(DocumentFixture f, string type, string quantity = "1") =>
        new(DocumentRules.Action(type), new(2026, 11, 1), f.Branch, f.Customer, null, null, [new(f.Item, f.Unit, quantity, null, null, null, null)]);
    private static Task<JsonElement> DocPreview(HttpClient browser, DocumentFixture f, string type, DocumentInput doc) =>
        RequestJson(browser, f.Path + "/" + type + "/preview", doc);
    private static object Operation(DocumentInput document, JsonElement quote, string? key = null) =>
        new { key = key ?? Guid.NewGuid().ToString("N"), confirmation = quote.GetProperty("confirmation").GetString(), document };
    private static Task<JsonElement> CommitDocument(HttpClient browser, DocumentFixture f, string type, DocumentInput doc, JsonElement quote, string? key = null) =>
        RequestJson(browser, f.Path + "/" + type + "/commit", Operation(doc, quote, key));
    private static async Task<long> Balance(HttpClient browser, Guid subscriber) =>
        (await Json(browser, $"/api/billing/subscribers/{subscriber}/summary")).GetProperty("wallet").GetProperty("available").GetInt64();

    private static async Task<JsonElement> WaitForDocument(HttpClient browser, string path, Func<JsonElement, bool> condition)
    {
        for (var attempt = 0; attempt < 80; attempt++)
        {
            var data = await Json(browser, path);
            if (condition(data)) return data;
            await Task.Delay(250);
        }
        throw new TimeoutException("The expected document worker result was not recorded.");
    }
}

