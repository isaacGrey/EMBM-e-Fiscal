# EMBM eFiscal development demonstration

Use a dedicated local PostgreSQL development database, the simulated identity mailbox and fictional names and records. Start the API and frontend using the Codex Cloud commands in the README. Provision a synthetic local vendor with the documented bootstrap command. Run the Playwright suite serially against a fixed build. The suite creates fresh fictional subscribers and companies so another run does not require deleting records. Preserve prior runs and select a fresh isolated database when a blank environment is needed.

With the fixture environment loaded, run the scenarios below from the repository root. Use the generated Chromium configuration described in the README when running with Codex Cloud.

```bash
dotnet test Embm.EFiscal.slnx -c Release --no-build --filter 'FullyQualifiedName~BirConnector|FullyQualifiedName~ReportingJobs|FullyQualifiedName~TaxpayerExport|FullyQualifiedName~ContinuityReferences'
cd frontend
npm run test:e2e -- --workers=1
```

Use the browser-created corporate and individual accounts as examples. The document scenario supplies the invoice, email, PDF and export evidence. The Phase 9 scenario supplies the historical invoice, marketplace order and reconciliation records. The PostgreSQL connector and reporting scenarios supply the independent review, activation and retry evidence. These automated scenarios use independent synthetic accounts.

## Client flow

1. Register a fictional corporate taxpayer and confirm payment using the development checkout. Set up the head office and a second fictional branch. Confirm the illustrative RDO and use the separate regulatory authorization page to record supporting evidence. Use the independent authorized review flow to review the evidence.
2. Create one customer, an item, an approved synthetic VAT group and a shipping service. Save a Sales Order and check the wallet. Convert the order to a Sales Invoice, calculate totals, preview the PDF, and confirm Save & Send. Confirm one credit was used. Open the original PDF, download the canonical JSON and use **Verify Integrity**. Inspect the original delivery history in the simulated mailbox.
3. Connect the Development Accounting company file and publish its outbound mapping. Confirm synchronization, run an independent reconciliation, simulate a discrepancy and rerun after correction. Use Historical References to show the cutover exclusion and retrieve a supported mock invoice for a Credit Memo. Use a separately approved development commerce mapping to demonstrate shipping and the seller-funded discount.
4. Open **BIR Reporting Preparation**. Prepare the committed invoice. Observe the canonical and preparation counts, pinned payload and government status. In the development simulation queue, demonstrate acceptance, rejection, retry or status verification and duplicate prevention.
5. Open **Data Portability**. Export the inclusive business date of the demonstration transactions. Download the ZIP and inspect its manifest and checksums. Show the preservation and reporting continuity registers. A manual invoice reference records original identity for review and creates no fiscal document.

## Provider flow

1. Open the local vendor regulatory workspace. Show ESP readiness, application evidence, requirements review and infrastructure declarations. A development record does not confer approval.
2. In **BIR API Configuration**, import or enter the synthetic specification for the reserved simulator origin. Review the internal request and response envelope, run the approval and activation steps with appropriate independent grants, and execute a simulation. Use the aggregate queue counts to show operational state. Access one taxpayer's confidential evidence only through the assigned review case.
3. Show the provider billing record from the subscriber workspace. A confirmed payment supports the billing review and has no issued provider invoice number or verified tax amount.

Use this fictional configuration in the manual configuration field. Use the independent reviewer to record the validation and approval, and an authorized activator to activate it. Select **Accepted** for a fictional acknowledgment and **Validation Rejected** to inspect a fictional rejection. Use the client queue for a retry or status-verification exercise.

```json
{
  "efiscalConnector": 1,
  "servers": ["https://bir-simulator.example.test"],
  "endpoints": [
    {
      "method": "POST",
      "path": "/sim/submissions",
      "request": { "type": "object" },
      "response": { "type": "object" }
    },
    {
      "method": "GET",
      "path": "/sim/status",
      "response": { "type": "object" }
    }
  ]
}
```

## Status and dependencies

Development reporting uses an isolated simulator. Real endpoints, authentication, formats, acknowledgments, deadlines, production hosting and actual accreditation or certification require independent verification and approval. Refer to work on ESP accreditation and the requested system presentation as project-owner information. Keep the official reporting controls disabled. The deadline preview uses fictional rules and can never mark a taxpayer legally overdue.

| Dependency | Required evidence | Current gate |
| --- | --- | --- |
| Applicability and commencement | Authoritative issuance and reporting rules, effective dates, covered taxpayers and branches, and any historical or outage obligations | Regulatory requirement review and fictional deadline preview |
| Official connectivity | Government-issued specifications covering environments, authentication, signing, schemas, error and acknowledgment formats, and status and replay semantics | Internal preparation and in-process simulation |
| Accreditation and certification | Applicable ESP guidance, verified official authorization, and access to the designated certification process | Private development evidence register |
| Record preservation and recovery | Verified retention periods, approved manual series and recovery treatment, and authorization for any controlled disposal | Preserve-all policies, legal holds, and fictional incident references |
| Infrastructure and evidence | Approved residency and processing terms, production hosting evidence, and production file scanning | Private infrastructure declarations and development evidence handling |
| Provider billing | Verified EMBM taxpayer profile, approved service charges, verified tax and discount treatment, and issuance authorization | Confirmed payment and refund history |

The requirements registry references the BIR publications below. Retrieve their official versions and applicable amendments for source review. The cited digest could not be retrieved from the cloud environment. [RMC No. 98-2026 digest](https://bir-cdn.bir.gov.ph/BIR/pdf/RMC%20No.%2098-2026%20Digest.pdf) · [RR No. 11-2025](https://bir-cdn.bir.gov.ph/BIR/pdf/RR%20No.%2011-2025.pdf) · [RR No. 26-2025](https://bir-cdn.bir.gov.ph/BIR/pdf/RR%20No.%2026-2025.pdf)

The fictional BIR portal requires a current grant for each taxpayer, company and permitted branch. In Vendor → BIR Access, select a company, provision a fictional identity and choose **This company only** or one of its registered RDOs. Assign each authorized company and enable the **Audit log** category and export permission where needed. In the regulator portal, filter the authorized company list by RDO, select a company and open **Company audit log**. Successful eFiscal sign-ins and sign-outs are associated with each company the user could access at that point. Company and branch selection and successful company API actions and reads appear alongside existing scoped fiscal audit events. Actual government sign-in awaits formal authorization.

## VAT and non-VAT invoice previews

In **Vendor → Fiscal Defaults**, add and publish shared VAT, withholding, and discount choices. Client administrators can load eligible VAT and discount presets in **Master Data** or create their own company rules. The invoice CWT dropdown includes published CWT options based on net sales. To add a company CWT option, create an active **Other** tax group with **Exclusive** price treatment and a single **Creditable Withholding** component on **Net sales**. Leave the item category and customer group blank. EFiscal checks the rule's effective dates and the invoice's company, then records the selected revision on the issued invoice.

1. Open **Vendor → Companies → Invoice permit** for the synthetic company. Enter the documented PTI number, issue date, inclusive validity dates, and approved Sales Invoice prefix, digit count and inclusive serial range. Enter ATP or OCN and accreditation details where applicable. Select **Set up automatic Sales Invoice numbering from this approved range** to publish a company-wide series alongside the permit. The series uses the approved first serial or the existing next number for that prefix, whichever is higher. The latest permit revision applies to new invoices. A posted invoice retains its original revision.
2. Enter a PHP Sales Invoice with a supported company-authorized tax group. Choose **Cash sales** or **Charge sales** in the invoice payment method. With **Use customer terms**, immediate terms or no applicable term select cash, and deferred terms select charge. The selected method is stored with the invoice and marks its corresponding PDF box. In **Creditable withholding tax (CWT)**, select the buyer-confirmed treatment and record the ATC, income-payment classification, rate, tax base and evidence reference. Confirm that the buyer communicated the withholding details. eFiscal records CWT separately and subtracts it when calculating the net amount due.
3. For an eligible Senior Citizen or PWD medicine discount, choose the authorized line discount and complete **Line options → Statutory eligibility**. Under **Statutory discount ID and signature**, select the matching category, enter the fictional ID and draw the signature. The PDF includes the ID and signature. The standard document detail and reporting preparation APIs omit these personal details.
4. Calculate totals and open **Preview PDF**. Check the separate CWT row, statutory ID and signature, and PTI footer. The VAT preview has a VAT breakdown. The non-VAT preview displays its input-tax disclaimer. A configured PTI must cover the invoice and issuance dates and the next serial in order to post. A preview consumes zero credits.

Follow the buyer-confirmation and separate CWT presentation guidance in [RMC No. 112-2026](https://bir-cdn.bir.gov.ph/BIR/pdf/RMC%20No.%20112-2026_redacted.pdf). Use [Annex B-1 and B-2](https://bir-cdn.bir.gov.ph/BIR/pdf/RMC%20No.%20112-2026%20Annex%20B-1%20%26%20B-2.pdf) to compare the required invoice fields. Vendor-entered permit data records the company's documented values. Official authorization uses the independent review workflow. The production posting policy is configured separately as described in [Security](SECURITY.md#company-specific-regulator-and-vendor-monitoring-controls).

## Vendor-led company setup

Submit a fictional business profile and optional PNG logo through **Request a connection**. In the vendor **Connection Requests** inbox, open **Submitted company profile** to review the registration details and logo, then coordinate setup with the contact. The onboarding form prepopulates the company, taxpayer and logo fields. The vendor can keep, replace, or remove the logo before creation. Review the registration details, enter the head office details, and set the dates and starting sequences for Sales Invoices, Credit Memos, and Sales Orders. Choose **Enter approved PTI during setup** to record the invoice permit in the same operation. The Sales Invoice series supplies the prefix, digit count and first approved number. Enter the last approved number and validity dates from the permit.

After approval, the contact opens the link in the confirmation email and enters the one-time code. After confirmation and company creation, the vendor sends the private invitation and company activation code. The account owner uses the invited email as the username and enters their full name, phone and password. Job title and office phone are optional. The vendor invites additional users from **Client User Access** after owner activation.

From **Master Data**, download the Excel template for the selected record type. Upload the workbook, validate the rows, then confirm the import. Import units and other referenced setup records before items or customers that use their codes. A direct Sales Order or Sales Invoice can load an Excel line template from **Import lines from Excel**. Validate the workbook, add the lines to the form, then calculate totals. A linked transaction uses its original source lines.

Open **Transaction Reports**, **Report Builder**, or the **Company Audit Trail**. Double-click a transaction row or activate its document-number link to open the committed document viewer. Use **Tab visits** or **Sign-ins and sign-outs** to view a user's navigation and session events. Open **View details** for the user ID, time and request information.

Use **Companies → Invoice permit** and **Companies → Document numbering** for subsequent vendor changes. In the client workspace, open **Automatic numbering** to view the series. The client form offers the final posting action and the server assigns the number.
