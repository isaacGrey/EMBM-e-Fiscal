# AccountingSuite local infobase assessment

For the implementation sequence, bridge contracts, recovery rules and release acceptance criteria, see the [AccountingSuite integration engineering plan](ACCOUNTINGSUITE_INTEGRATION_PLAN.md).

Start with the AccountingSuite installation on Windows. A local directory identifies the infobase in the installed accounting software. The OData service root is a separate URL and comes from the web publication of that infobase. Check **About** or the installation information for the AccountingSuite or 1C version and edition. Use a test copy of the intended infobase for write validation.

## Connect from the eFiscal marketplace

Enter Sales Orders, Sales Invoices and Credit Memos in eFiscal. Review and map reference data such as accounts, customers and items separately. In standalone mode, use the company master-data workspace and its reviewed imports. The Windows bridge binds the authorized local resource and transfers committed documents within approved mappings. Company owners set up the connection in **Integrations → Integration Marketplace → AccountingSuite / 1C**. The marketplace displays **Connected** when the signed bridge reports the bound infobase and an enabled mapping matches its current references. It shows each ready document type and whether transfers queue automatically. Open **View synchronization results** for confirmed AccountingSuite document numbers.

1. Ask the EMBM eFiscal team for AccountingSuite access when submitting your connection request. After onboarding, select the company in **Company File**, then open **Integrations → Integration Marketplace → AccountingSuite / 1C** to review access and bridge setup.
2. Ask the AccountingSuite administrator to confirm the intended infobase and publish its test copy through 1C. Keep it on Windows loopback or an approved private network. Use HTTPS away from loopback. Create a dedicated service account with only the permissions needed for the operations being tested. Run the metadata check below from the Windows host and enter its credentials in the local prompt.
3. The eFiscal Account Owner registers the Windows bridge and binds the authorized test resource to the matching Company File. Confirm the branch, customer, product, unit, currency, tax and document references before testing. Enter service credentials locally on the bridge host.
4. Verify posting and readback for each enabled document type, including line discounts and source links. Activate synchronization after these checks pass. AccountingSuite permissions govern its copy.

One AccountingSuite bridge registration can be pending or active per eFiscal subscriber. The pending registration is scoped to a company, and a public-key fingerprint cannot be reused by another active AccountingSuite registration. Revoke the old registration and enroll an available key when replacing it. The registration API accepts bridge metadata. The agent reads the configured service locally using credentials protected by Windows. Direct purchase and production setup remain gated. [1C REST publication and metadata](https://1c-dn.com/1c_enterprise/rest_interface/)

## Enroll the read-only Development bridge

Run the bridge under its intended Windows account with the user profile loaded. Reserve a private state directory on a local drive for that account. Use a synthetic eFiscal subscriber entitled to AccountingSuite, a loopback test publication and the provider `Ref_Key` of an existing synthetic Sales Invoice. The provider key can be read with the OData account through a lookup of that invoice's number or the pilot's stable marker. Keep that key and provider credentials in the local test environment.

From the repository root, build the bridge and set `$agent` to the compiled executable. Set the remaining variables locally and run the commands under the same Windows account.

```powershell
dotnet build desktop-agents/accountingsuite/Embm.EFiscal.AccountingSuite.Bridge.csproj -c Release
$agent = Resolve-Path 'desktop-agents/accountingsuite/bin/Release/net10.0-windows/Embm.EFiscal.AccountingSuite.Bridge.exe'
& $agent key $state
```

1. As the Account Owner, call `POST /api/workspace/{subscriber}/companies/{company}/connect/bridge/registrations` with the returned fingerprint in `publicKeyFingerprint`, `agentVersion: "1.0"`, and `installedAdapters: [{ "code": "accountingsuite", "version": "1" }]`. Use the standard authenticated company request and CSRF token. Capture the returned registration ID.
2. Configure, enroll and run one heartbeat. `configure` prompts for the provider credentials in the local console. The executable uses a Windows CNG key with export disabled and DPAPI current-user protection for local settings. [CNG key creation](https://learn.microsoft.com/dotnet/api/system.security.cryptography.cngkey.create?view=net-10.0) · [Windows data protection for .NET](https://learn.microsoft.com/dotnet/standard/security/how-to-use-data-protection)

   ```powershell
   & $agent configure $state $efiscalOrigin $registrationId $serviceRoot $providerInvoiceKey
   & $agent enroll $state
   & $agent once $state
   ```

3. Call the company `GET /bridge/registrations` route. Confirm that status is `Awaiting Binding` and that the reported resource is from the intended publication. Call `POST /bridge/registrations/{id}/bind-resource` with `resourceId` and `schema` copied from `observedResourceId` and `observedSchema`. Expect `Bound Read Only`. Run `& $agent run $state` for periodic heartbeats. The executable supports Windows Service hosting under the configured account.
4. Check the status after stopping the publication or restarting the agent. The API reports unavailable resources, changed schema and stale heartbeats separately. Restore the publication and confirm that read-only readiness returns. To replace a binding, revoke the old registration and provision a new state directory and key.

The bridge sends an opaque resource ID, metadata digest and the provider keys from the selected synthetic control invoice. It validates the control invoice with a fixed read-only query. The digest identifies the observed schema. A clone containing the same synthetic invoice and schema can pass the probe, so the owner must verify the actual publication before binding.

## Approve a Development posting mapping

1. Verify that the loopback infobase is a test copy with scheduled work and native outbound delivery disabled. Use a posted one-line service invoice with PHP, VAT-exclusive 12%, and a known customer, product, unit, branch and account configuration as the control. The bridge derives the provider references from that control.
2. In **AccountingSuite Windows bridge**, select the document type and the corresponding local branch, customer, item and unit. Approve a mapping revision. Choose automatic synchronization for new documents or use the accounting job's retry action to queue an individual committed document. Existing commitments keep their pinned destination and revision.
3. Commit an invoice with **Save & Send** or a Sales Order with **Save**. The accounting job remains linked to the fiscal record. The bridge independently reads the provider document after each write. A successful readback confirms the external number in the accounting job. A timeout or mismatched readback remains available for review.
4. Use **Reconcile AccountingSuite record** on a confirmed accounting job to request fresh provider evidence. The read uses the pinned identity and has no write permission. Review the result in the existing reconciliation register.

Sales Invoice, Sales Order and service Credit Memo transfers cover the approved PHP mapping, VAT-exclusive 12%, unit factor one and supported commercial line discounts. The linked Sales Invoice transfer verifies the corresponding posted Sales Order and source-line identities through the same accounting connection. Provider document and tax rows carry sequential `LineNumber` values. Credits for a service return require a posted synthetic provider Credit Memo control on the same approved test publication. Pass its `Ref_Key` as the final optional `configure` argument. Use a reserved test email for the synthetic customer's billing contact when the provider's native EInvoice extension requires a recipient. Keep its scheduled sending disabled. If the provider's **Administration → General Settings → Class in all documents** option is enabled, enable **Require Class on transactions** for the corresponding eFiscal branch. Create a company accounting dimension of type **Class**, then use a posted synthetic Sales Invoice control with the approved AccountingSuite Class on its header and line. Approve the eFiscal Class in each outbound mapping. The bridge sends the provider Class keys when the committed transaction uses that mapped Class. Linked credits must match the classes verified on the posted original invoice. Posting and reconciliation readback include the mapped classes.

To update the control invoice on the same bound publication, stop the bridge process or Windows service and run `& $agent set-invoice-control $state $replacementPostedInvoiceKey`. Restart the bridge and reapprove the affected mappings after the new references appear. This preserves the registration, provider destination, and signed sequence. Existing jobs retain their original mapping revisions.

AccountingSuite 2.26 can replace `RefNum` on a Sales Return. The bridge uses the entire eFiscal source marker in `Memo` to find that Credit Memo. It verifies the provider document key, original invoice and source line, stored amounts and posting state before confirming the operation. Invoice and Sales Order readback verifies both the short reference and the full marker.

When a Credit Memo reverses an invoice created from a Sales Order, each credit line also carries that invoice line’s verified AccountingSuite Sales Order and order-line references. The bridge verifies those references in the draft and posted readback. If the posted invoice evidence is missing a required reference, the transfer goes to review. A transfer that already has an unconfirmed AccountingSuite draft should be reviewed by its existing provider reference before any new posting attempt.

The tested publication exposes document lines, the price list and exchange rates. It lacks catalog collections and an authoritative remaining-quantity register for independently created Sales Orders. External Sales Order intake and general catalog synchronization require a reviewed provider capability. Production activation requires authorization for the intended edition, region and operations.

## Read the metadata on Windows

1. Identify the existing OData publication for that infobase. If there is none, an AccountingSuite or 1C administrator must confirm OData support and publish the test infobase using the vendor-supported procedure. Keep a local publication on the Windows host or an approved private network.
2. Use an account with permission to read metadata. Open PowerShell in the folder containing `Get-ODataMetadata.ps1`. Substitute the real service root or full metadata URL. Use HTTPS for a remote host. The script also accepts HTTP loopback on the Windows machine serving OData.

   ```powershell
   .\Get-ODataMetadata.ps1 -ServiceRoot 'ACTUAL_ODATA_SERVICE_ROOT' -PromptForCredential
   ```

3. Share the AccountingSuite version and the resulting `accountingsuite-odata-metadata.json`. Review custom field and entity names before sharing. The report contains schema names, types, keys and declared operation parameters. The script only calls the metadata endpoint. It sends no create, post, update or delete requests. Credentials stay in the local prompt.

The stock script lives at [Get-ODataMetadata.ps1](../desktop-agents/accountingsuite/Get-ODataMetadata.ps1).

For a local file infobase on a supported platform build, the 1C standalone server can publish OData without IIS. Use an unused loopback port, disable the direct and SSH gateways, and deny scheduled jobs for the pilot. The following command assumes PowerShell is in the installed platform's `bin` directory. Use a separate server data directory for the pilot and stop the process with Ctrl+C when finished. [1C standalone publication](https://kb.1ci.com/1C_Enterprise_Platform/Guides/Administrator_Guides/1C_Enterprise_8.3.24_Administrator_Guide/Chapter_7._Standalone_server/7.4._Examples_of_managing_and_starting_the_standalone_server/7.4.11._Infobase_publication/)

```powershell
.\ibsrv.exe '--database-path=<test infobase directory>' '--data=<pilot server data directory>' --http-address=127.0.0.1 --http-port=18314 --http-base=/acs-pilot --disable-ssh-gate --disable-direct-gate --schedule-jobs=deny
```

The OData service root for that example is `http://127.0.0.1:18314/acs-pilot/odata/standard.odata`. Authentication and the enabled entity set still depend on the infobase configuration.

## Decide whether OData is sufficient

Find the Sales Invoice entity set and line type. Confirm the customer and item keys, unit, currency, tax code, quantity, rate, per-item discount property and a stable eFiscal reference. The metadata shows declared fields and operations. The vendor documentation and a sandbox with the intended service account establish which ones can be written and posted in that edition.

Next, create and post one synthetic Sales Invoice using a single commercial line discount, such as 5%. Read it back by the stable reference. Verify the external ID, status, quantity, rate, discount percentage and amount, VAT and total. Confirm the discount scale, permissions, and behavior after an uncertain write. A committed eFiscal line discount is eligible for export as a single rate when it reproduces the committed discount. Complex and statutory discounts require separate validation of their accounting treatment.

Use OData for the verified workflow. If the service can expose records but cannot create, post or preserve the line discount, use an approved AccountingSuite/1C adapter for the missing operations. The Development bridge authenticates and binds a local resource. Application-driven posting requires job claims, a verified mapping and recovery handling.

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

## eFiscal API checkpoint

The authenticated client API exposes `GET /api/workspace/{subscriber}/companies/{company}/connect/accountingsuite/contract` and `GET /api/workspace/{subscriber}/companies/{company}/connect/accountingsuite/sales-invoices/{id}/preview`. Both require an active subscriber, company access and the Field Mapping grant. The preview also requires Sales Invoice view permission and an exact subscriber, company and committed invoice match. Fixture records are restricted to the corresponding development tenant context. The response supplies accounting draft values, unresolved master data references and the link to the original internal structured invoice. It makes no calls to the accounting system or BIR and consumes zero credits.

Version `accountingsuite-sales-invoice-v2` covers PHP, VAT-exclusive lines with a unit conversion factor of one, 12% VAT, and either zero discount or a single commercial line percentage that reproduces the committed amount. Unsupported tax treatment, currency, rounding or discount combinations return `MappingReviewRequired` with the committed fiscal totals and no provider payload. The reference values identify eFiscal master data. An authorized Windows bridge must resolve them to company-specific AccountingSuite records before writing a draft. This includes `Company_Key` for the customer, `BillTo_Key` for its billing address, `Currency_Key`, `ARAccount_Key`, `Terms_Key`, `Location_Key`, line `Product_Key` and `Unit_Key`, and the `Tax_Key` and `Rate_Key` for each tax row.

The earlier InfoBase33 test accepted a synthetic Sales Invoice draft over OData. Independent readback showed quantity 1, a PHP 100.00 unit price, a 5% line discount of PHP 5.00, PHP 95.00 net sales, PHP 11.40 VAT and PHP 106.40 total. The service derived a header discount percentage from the line. The `Post` call returned HTTP 500 from `BeforeWrite` in `CommonUseACS`, and the invoice remained a draft in that infobase.

### Standalone file-infobase checkpoint

The 1C 8.3.27.1859 loopback publication silently truncated a 32-character `RefNum` to 20 characters. Version 2 sends the first 20 characters as the lookup value and writes the full source ID as `EMBM eFiscal:<32-character ID>` in `Memo`. An independent lookup must match exactly one row and verify the full memo before any write. Treat a duplicate lookup, conflicting memo, or pre-version-2 draft with an unverified memo as a reconciliation case. The eFiscal document handoff retains the full source ID.

The AccountingSuite 2.26 test copy initially rejected posting because the General Journal required an account. The customer and PHP currency receivables defaults were blank, as was the account for discounts and allowances. A synthetic service and dedicated test accounts supplied the receivables, income and discounts mappings. The control draft identified the 12% output-services VAT row and a separate service charge. For the eFiscal pilot, the provider payload included only the output VAT row, consistent with the committed totals.

The locally assembled version 2 payload created and posted a single matching synthetic invoice through OData. Independent readback and replay both returned a 5% line discount of PHP 5.00, PHP 95.00 net sales, PHP 11.40 VAT, and PHP 106.40 total. The four active General Journal entries balanced to PHP 111.40 on each side. This evidence covers the tested service, tax and account setup. The signed Windows transport and company binding are required for application-driven accounting synchronization.

`Get-SalesInvoiceReadback.ps1 -PilotReference` verifies the one-line 5%/12% case. Pass `-PostPilot` only for the approved synthetic draft on a loopback publication after its mappings have been reviewed. The probe reads the amounts before posting and independently verifies the same key and number afterwards, even if the HTTP post returns an error. The report excludes identifiers and master-data details. Rerun without `-PostPilot` after an uncertain response. [1C document posting operation](https://kb.1ci.com/1C_Enterprise_Platform/Guides/Developer_Guides/1C_Enterprise_8.3.22_Developer_Guide/Appendix_11._Describing_entities_provided_via_the_standard_OData_interface/11.4._Documents/11.4.1._Methods/)

## Outbound workflow and editing

eFiscal owns the Sales Order, Sales Invoice and Credit Memo. Saving a Sales Order or using Save & Send on a Sales Invoice or Credit Memo commits the permanent eFiscal record and its accounting job together. The Sales Order uses zero credits. After commitment the record opens read-only. An invoice can produce a separate linked Credit Memo, and a saved order can supply a linked Sales Invoice.

`GET /api/workspace/{subscriber}/companies/{company}/connect/accountingsuite/documents/{type}/{id}/handoff` reads one committed document and its original accounting job. It requires an active subscriber, company access, the Integration Manage grant and the document-type view grant. The packet carries the stable eFiscal reference and job ID, committed outbound fields, source document and line links, and the Credit Memo reversal direction. Sales Invoice and Credit Memo packets link to the internal structured record. Sales Order packets contain no reporting link. Responses use private, no-store caching. The handoff excludes arbitrary custom field payloads and does not select connection credentials or change the job.

The AccountingSuite adapter creates a linked copy and reads it back before resolving an uncertain write. Posted eFiscal records are read-only. AccountingSuite users can edit their copy as allowed by their AccountingSuite roles. Changes there become reconciliation evidence. The handoff reports `destinationEditLock: NotRequired` and indicates whether a bridge job is pinned to a current registration.

## Fiscal and accounting field coverage

| Field group | eFiscal fiscal record | AccountingSuite checkpoint |
| --- | --- | --- |
| Invoice identity and dates | Issued type and serial, issue date, due date and numbering snapshot. | `Date`, `DueDate`, the bounded `RefNum` and the full eFiscal ID marker in `Memo`. Read `Number`, `Ref_Key` and `Posted` independently. |
| Seller and branch | Registered name and address, VAT registration, TIN, branch code and address, RDO and captured authorization references. | The company binding identifies the seller infobase. Verify branch-to-location mapping there. Retain taxpayer fields in the issued fiscal snapshot. |
| Buyer | Registered name, addresses, TIN and buyer classification as captured at issuance. | `Company_Key` and `BillTo_Key` require scoped customer and address references. |
| Items and units | Description, item and unit, quantity, committed unit price and gross. | `LineItems`, `QtyUnits`, `QtyUM`, `PriceUnits` and `Subtotal`. Only factor-one units are covered. |
| Tax and discount | Separate VATable, exempt, zero-rated and non-VAT bases, VAT, commercial and statutory discounts, and income and VAT withholding. | VAT-exclusive 12% and one commercial line percentage verified in a draft. Other bases, VAT-inclusive values, statutory discounts and withholding require separate provider verification. |
| Totals | Gross, discounts, sales by VAT classification, separate VAT and withholding, invoice total and amount due. | Draft readback verified net, VAT and total. Reference tax rows require scoped tax and rate bindings. |
| Credit Memo | Separate committed correction with original invoice references and preserved amounts. | Verify the provider's document type, original-invoice binding, signs and posting before enabling an AccountingSuite mapping. |
| Sales Order | Supporting document with Save, zero credits and no electronic invoice delivery or BIR reporting. | Validate the accounting Sales Order mapping and readback separately. |
| Delivery, authorization and reporting | Buyer delivery, applicable permit evidence, immutable correction history and authorized reporting preparation are separate from accounting synchronization. | Preserve the eFiscal structured record as the source of fiscal evidence. The accounting draft API performs no fiscal issuance or BIR transmission. |

The crosswalk uses the invoice particulars in [RR No. 7-2024, Section 6(B)](https://bir-cdn.bir.gov.ph/BIR/pdf/RR%20No.%207-%202024.pdf#page=12), the structured issuance and correction guidance in [RMC No. 98-2026](https://bir-cdn.bir.gov.ph/BIR/pdf/RMC%20No.%2098-2026%20Digest.pdf) and the separate presentation of creditable withholding tax described in the [BIR summary of RR No. 6-2026](https://bir-cdn.bir.gov.ph/BIR/pdf/PR114OCT1026.pdf). The field crosswalk is an internal review aid. Official schema validation, applicability by taxpayer and branch, and authorization remain separate acceptance checks.

## Multi-company and multi-user setup

| Layer | Current behavior and setup |
| --- | --- |
| eFiscal subscriber | One account or organization can have multiple Company Files within its plan. Subscription and Save & Send credits are shared at subscriber level. |
| eFiscal Company File | Each legal company gets its own company file, taxpayer settings, branches, master data, document series, records and accounting connection mappings. The sidebar choice carries across modules. A branch belongs to a company. |
| Users | The vendor starts under **Companies** and opens **Client users** for the company. Invite a Company Administrator for setup or a Client Operator for transaction entry and master-list imports. The client company chooser displays their assigned files. |
| AccountingSuite infobase | When each legal company has its own local database, bind each eFiscal company to its corresponding verified infobase and credentials. Keep document references and mappings scoped to the binding. Do not reuse one company's binding for another company's invoices. |
| eFiscal database | The current deployment uses one PostgreSQL database with subscriber and company authorization. Company separation is logical. A physical PostgreSQL database per company would require a separate storage design covering provisioning, billing, worker routing, migrations, backups and recovery. |

Company administrators start at **Company Setup** to configure their sender, test email delivery, and prepare customers, items, accounts, and fiscal rules. Select the customer on a Sales Invoice to find their eligible Sales Orders, or on a Credit Memo to find their eligible Sales Invoices. The transaction carries the source reference and selected lines into the committed record. [Sales Orders](https://accountingsuite.io/docs/sales-orders/) · [Sales Invoices](https://accountingsuite.io/docs/sales-invoices/) · [Sales Returns and Customer Credits](https://accountingsuite.io/docs/sales-returns-customer-credits/)
