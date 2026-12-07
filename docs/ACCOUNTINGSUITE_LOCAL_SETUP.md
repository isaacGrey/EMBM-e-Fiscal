# AccountingSuite local infobase assessment

Start with the AccountingSuite installation on Windows. A local directory identifies the infobase in the installed accounting software. The OData service root is a separate URL and comes from the web publication of that infobase. Check **About** or the installation information for the AccountingSuite or 1C version and edition. Use a test copy of the intended infobase for write validation.

## Read the metadata on Windows

1. Identify the existing OData publication for that infobase. If there is none, an AccountingSuite or 1C administrator must confirm OData support and publish the test infobase using the vendor-supported procedure. Keep a local publication on the Windows host or an approved private network.
2. Use an account with permission to read metadata. Open PowerShell in the folder containing `Get-ODataMetadata.ps1`. Substitute the real service root or full metadata URL. Use HTTPS for a remote host. The script also accepts HTTP loopback on the Windows machine serving OData.

   ```powershell
   .\Get-ODataMetadata.ps1 -ServiceRoot 'ACTUAL_ODATA_SERVICE_ROOT' -PromptForCredential
   ```

3. Share the AccountingSuite version and the resulting `accountingsuite-odata-metadata.json`. Review custom field and entity names before sharing. The report contains schema names, types, keys and declared operation parameters. The script only calls the metadata endpoint. It sends no create, post, update or delete requests. Credentials stay in the local prompt.

The stock script lives at [Get-ODataMetadata.ps1](../desktop-agents/accountingsuite/Get-ODataMetadata.ps1).

## Decide whether OData is sufficient

Find the Sales Invoice entity set and line type. Confirm the customer and item keys, unit, currency, tax code, quantity, rate, per-item discount property and a stable eFiscal reference. The metadata shows declared fields and operations. The vendor documentation and a sandbox with the intended service account establish which ones can be written and posted in that edition.

Next, create and post one synthetic Sales Invoice using a single commercial line discount, such as 5%. Read it back by the stable reference. Verify the external ID, status, quantity, rate, discount percentage and amount, VAT and total. Confirm the discount scale, permissions, and behavior after an uncertain write. A committed eFiscal line discount is eligible for export as a single rate when it reproduces the committed discount. Complex and statutory discounts require separate validation of their accounting treatment.

Use OData if it supports the full verified workflow. If the service can expose records but cannot create, post or preserve the line discount, use an approved AccountingSuite/1C adapter for the missing operations. A Windows bridge must use a registered company binding and outbound-only communication with eFiscal before a Cloud workflow can use the local endpoint. The current product has bridge registration and revocation records. An authenticated Windows transport and a live AccountingSuite adapter still require implementation and verification.

## Sales Invoice metadata observed in InfoBase33

| Purpose | Confirmed metadata |
| --- | --- |
| Invoice and posting state | `Document_SalesInvoice`, keyed by `Ref_Key`, with `Posted`, `VATTotal` and `DocumentTotal`. |
| Invoice lines | `LineItems` on the header and `Document_SalesInvoice_LineItems` keyed by `Ref_Key` and `LineNumber`. |
| Item discount | `LineItems[].DiscountPercent`, `DiscountType`, and `Discount`. The header has its own `DiscountPercent` and `DiscountLineItems` fields. Map an eFiscal line rate to the line property. Confirm the percent unit, type value and required header flags from a test invoice. |
| Accounting references | Header `Company_Key`, `BillTo_Key` and `Currency_Key`, and line `Product_Key` and `Unit_Key`. Confirm their lookup rules, required defaults, and company ownership in the test infobase. |
| Posting | `Post` is declared for `StandardODATA.Document_SalesInvoice` with `PostingModeOperational`. Confirm the request binding and write permissions in the test infobase. |

From a test copy of the infobase, use the [readback script](../desktop-agents/accountingsuite/Get-SalesInvoiceReadback.ps1) for a known posted Sales Invoice with a 5% line discount. It looks up a single invoice and reads only its line amounts and status. The report omits identifiers and customer or product information. This verifies readback semantics on the actual install. An authorized create-through-OData and post-through-OData test remains a separate step. Confirm a stable writable eFiscal reference before enabling synchronization or retries.

```powershell
$invoice = Read-Host 'Enter the test Sales Invoice number'
.\Get-SalesInvoiceReadback.ps1 -ServiceRoot 'http://localhost/InfoBase33/odata/standard.odata' -InvoiceNumber $invoice -PromptForCredential
```

## Multi-company and multi-user setup

| Layer | Current behavior and setup |
| --- | --- |
| eFiscal subscriber | One account or organization can have multiple Company Files within its plan. Subscription and Save & Send credits are shared at subscriber level. |
| eFiscal Company File | Each legal company gets its own company file, taxpayer settings, branches, master data, document series, records and accounting connection mappings. The sidebar choice carries across modules. A branch belongs to a company. |
| Users | Invite each person through **Settings → Team Members**. Select their role and the company files they may access. The company chooser shows the files available to their account. An owner with broader access can manage those assignments. |
| AccountingSuite infobase | When each legal company has its own local database, bind each eFiscal company to its corresponding verified infobase and credentials. Keep document references and mappings scoped to the binding. Do not reuse one company's binding for another company's invoices. |
| eFiscal database | The current deployment uses one PostgreSQL database with subscriber and company authorization. Company separation is logical. A physical PostgreSQL database per company would require a separate storage design covering provisioning, billing, worker routing, migrations, backups and recovery. |
