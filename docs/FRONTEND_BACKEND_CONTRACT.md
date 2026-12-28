# Implemented API contract

| Method and route | Access | Response |
| --- | --- | --- |
| GET /api/health | Public | 200 JSON with `status: "healthy"` and `service: "embm-efiscal-api"`. An unhealthy process check returns 503 Problem Details. |
| GET /openapi/v1.json | Development only | OpenAPI JSON. |

The health endpoint checks process liveness. It does not report database readiness or integration status. Unmatched routes return 404 Problem Details. Nonpublic endpoints require a server-validated cookie session, and workspace operations also require an active customer membership for the requested scope.

The client preview fetches liveness on entry using TanStack Query, checks the shape with Zod, and offers a retry on failure. The public site and estimator read illustrative terms from the PostgreSQL catalog. The sample workspace uses fictional records and the authenticated workspace uses PostgreSQL data.

## Identity and tenant API

JSON requests and responses use camelCase. Mutations require a token from `GET /api/auth/csrf` in the `X-EFiscal-CSRF` header and its same-origin cookie. Obtain a fresh token after an identity change. Validation errors use Problem Details. Unauthenticated requests receive 401. Authorized users receive 404 for unavailable tenant or company resources.

| Route | Behavior |
| --- | --- |
| POST /api/auth/register | Validate B2B or B2C details and preserve selected plan and billing frequency. Return a generic accepted response for new and duplicate addresses. |
| POST /api/auth/verify-email, /resend-verification | Consume or replace the verification link. |
| POST /api/auth/login, /logout; GET /api/auth/me | Create or revoke the cookie session. Read verified identity and pending subscription data. Vendor sessions also receive their own route permissions and Development regulator access availability. |
| POST /api/auth/forgot-password, /reset-password | Request a generic recovery response. Reset with an expiring token and revoke prior sessions. |
| PUT /api/auth/profile, /password | Update the signed-in user or change their password and end sessions. |
| POST /api/auth/vendor/login, /bir/login | Explicit local vendor login only. BIR rejects access. |
| GET /api/workspace | List member subscribers, pending subscription and currently authorized session context. |
| GET or PUT /api/workspace/{subscriberId} | Read authorized subscriber information or update its display name as the Account Owner. |
| GET /api/workspace/{subscriberId}/rdos | List active reference offices for an authorized subscriber. |
| GET /api/workspace/{subscriberId}/companies | List authorized companies and permissions. Clients can select assigned files. |
| POST /api/vendor/onboarding/lookup | With the vendor onboarding grant, find active subscribers by exact verified owner email and load their company summaries and RDO options. |
| GET /api/connection-requests/rdos | Return active RDO codes and names for the intake dropdown. Fictional offices appear only in Development. |
| POST /api/connection-requests | Accept bounded company and contact details for Standalone eFiscal, AccountingSuite / 1C, or Other accounting software. Support optional setup notes and require consent. Anonymous with CSRF protection and rate limiting. Return a reference. |
| GET /api/vendor/onboarding/requests | List connection requests by status and page for vendor onboarding staff. Include the configured notification mailbox and status. |
| GET or PUT /api/vendor/official-email | Read or save the platform intake mailbox with `Platform.ManageOfficialEmail`. A write submits `email` and `expectedRevision`. Return the saved address, revision and notification readiness. |
| POST /api/vendor/official-email/test | Send a rate-limited test to the saved mailbox through the configured transport. Return a test reference. |
| PUT /api/vendor/onboarding/requests/{id}/contacted | Record that authorized vendor staff followed up. |
| POST /api/vendor/onboarding/requests/{id}/prepare | Approve a contacted request with a user limit. Create one active manual client account and zero-balance wallet in one transaction. Repeated approval returns the original account. |
| GET /api/vendor/onboarding/requests/{id}/setup | Load the approved client, permitted RDO references and any company already created. |
| POST /api/vendor/onboarding/{subscriberId}/companies | Create the company, taxpayer, RDO, first branch, optional PNG logo and initial document series under the subscriber lock. Supply all three document types when configuring numbering and reuse the same `operationId` UUID when retrying database provisioning. A successful response includes `databaseProvisioned` plus the company and branch references. Provisioning failures return 503 and leave the company unavailable. |
| POST /api/vendor/onboarding/{subscriberId}/companies/{companyId}/invitations | Reserve a seat and invite a Company Administrator or Client Operator for that company. For manual onboarding, the approved contact is eligible for the first Account Owner invitation. Acceptance rechecks the vendor grant and company scope. An isolated Development trial can accept regular email addresses through `Identity:AllowRealTrialEmails` and store messages in its private local mailbox. |
| GET /api/vendor/onboarding/{subscriberId}/companies/{companyId}/invitations | List the latest 25 vendor-issued invitations for the exact subscriber and company, including recipient, role, expiry and status. |
| GET /api/vendor/onboarding/{subscriberId}/companies/{companyId}/operators | Search verified Client Operators on the selected subscriber and see assignment status for the exact company. |
| PUT /api/vendor/onboarding/{subscriberId}/companies/{companyId}/operators/{operatorId} | Set `suspended` to false to grant company access or true to suspend it. The server checks the recipient's subscriber role and company scope under the subscriber lock. |

Logo uploads accept a PNG with width and height up to 1,600 pixels and file size up to 65,536 bytes. The shared Sales Invoice PDF fits the logo proportionally into a 40 × 36 point box, approximately 14.1 × 12.7 mm.
| GET or PUT …/companies/{companyId} | Read scoped details or save authorized company information. |
| PUT …/companies/{companyId}/branding | Set or clear the company PNG logo, up to 64 KiB. Newly committed documents pin the effective logo. |
| PUT …/companies/{companyId}/taxpayer | Save taxpayer configuration and preserve prior effective-dated RDO assignments. |
| GET or POST …/companies/{companyId}/branches; GET or PUT …/branches/{branchId} | List, read, create or update branches within an authorized company. |
| POST …/companies/{companyId}/evidence | Attach one private multipart PDF in field `file`. |
| POST /api/workspace/{subscriberId}/context | Validate and save active company and optional branch in the server session. |
| GET …/team; POST …/team/invitations; PUT or DELETE …/team/members/{userId} | Read authorized team data, invite users, manage role and company access or remove a non-owner member. |
| GET …/companies/{companyId}/team | List assigned company members, roles, suspension times and server-derived access actions. Requires authorized company access and the invite grant. |
| PUT …/companies/{companyId}/team/members/{userId}/status | Set `{ "suspended": true }` to suspend or `{ "suspended": false }` to restore the company assignment. Checked against delegation and the last active administrator under the subscriber lock. |
| POST /api/invitations/accept, /register | Accept as the verified matching identity or create a new verified identity using the emailed proof. |

A verified, unprovisioned registration reports Pending Payment. Registration does not activate a subscription, provision an owner, or allocate credits. Email links are delivered through the adapter, with no token returned in an API response.

## Company delivery configuration API

Routes are relative to `/api/workspace/{subscriberId}/companies/{companyId}/configuration`. Each requires an active customer session with Company.Manage and authorized access to that company. Writes and previews require the antiforgery token. A missing or inaccessible resource returns 404. Concurrent revisions return 409.

| Route | Behavior |
| --- | --- |
| GET or PUT /sender | Read or save sender and provider preferences with an expected revision. Returns unverified/pending status, local test history, and local platform sender readiness. Provider secrets are excluded and rejected. |
| POST /sender/validate | Validate the same non-secret settings. Reports explicitly that no connection or sender verification was attempted. |
| POST /sender/test | Write an audited sample to the development mailbox using a saved local platform sender preference. The sender read exposes the last successful local test and independent verification and connection status. |
| GET or POST /templates/{kind}/{documentType} | Read the built-in PDF layout or manage email templates for invoices and credit memos. PDF writes are forbidden. |
| GET or PUT /templates/{templateId} | Read current version and history or append a validated version with an expected version. |
| POST /templates/{templateId}/duplicate | Copy the current saved version to a new template in the same company and type. |
| POST /templates/{templateId}/restore | Append the selected historical content as a new version; preserve older rows. |
| PUT /templates/{kind}/{documentType}/default | Select a matching company template or clear the company override to use the built-in default. |
| POST /email-preview/{documentType} | Render allowlisted variables using fictional sample values. |
| POST /email-preview/{documentType}/test | Write a rate-limited fictional sample to the local development mailbox. No caller-supplied recipient or external delivery. |

The editor offers a browser illustration and a watermarked server-rendered sample PDF. The API stores declarative layout versions, including a bounded inline PNG, and preserves mandatory line columns. The Documents API owns issued PDF downloads, source-order retrieval and conversion. Live sender verification and provider connectivity await approval.

## Subscription, billing and wallet API

| Route | Behavior |
| --- | --- |
| GET /api/billing/catalog | Anonymous checkout availability. Returns an empty catalog unless Development checkout is explicitly enabled. |
| POST /api/billing/checkout | Verified customer opens an initial checkout using saved registration. Send `purpose: InitialSubscription` and an operation key. Development only. |
| GET /api/billing/checkout/{id}; POST …/simulate/{outcome} | Purchasing account reads the checkout or simulates a signed result. Supported outcomes are paid, processing, failed, cancelled, duplicate and refund. Development only. |
| GET /api/billing/subscribers/{subscriber}/summary | Billing.View. Returns paid period, entitlements, renewal and eligible packages, plus projected credit balances and lots. |
| POST …/checkout | Billing.Manage for renewal, Credits.Purchase for top-ups. Send an operation key and, for top-ups, a published package version ID. Development only. |
| PUT …/subscription; PUT …/auto-top-up | Manage scheduled plan changes, cancellation and renewal consent, the development payment reference, and authorized top-up settings. |
| GET …/payments | Billing.View. Filter by purpose and status and paginate with `page`. |
| GET …/credits | Credits.View. Filter by Manila dates, company scope, document type and search. Paginate with `page` or set `export=true` for CSV. |
| GET /api/vendor/billing/catalog, /monitor; POST /api/vendor/billing/plans, /packages, /wallets/{subscriber}/adjustments | Authorized local vendor management of new commercial versions, payment and wallet monitoring, and audited adjustments. Development only. |

A checkout result is a status view. Payment fulfillment happens when the server verifies the event. Development payment confirmations are simulation records. The document API uses the internal credit consumption service as part of the commitment transaction.

Self-service registration, checkout and recurring preferences require the Development-only `Billing:EnableSelfServiceCheckout` setting. The owner-managed credit wallet uses the existing `Billing.ManagePlatform` grant and ledger endpoints without a checkout. Client billing summaries for manual accounts expose authorized wallet balances and company references.

## Document action contract and acceptance criteria

The Documents endpoints implement the final actions below. The estimator informs plan selection. The API determines the charge and enforces permissions and commercial and issuance eligibility.

| Document | Frontend final action | Server action | Default credit effect |
| --- | --- | --- | --- |
| Sales Invoice | Save & Send | CommitAndSend | 1 on successful commitment |
| Credit Memo | Save & Send | CommitAndSend | 1 on successful commitment |
| Sales Order | Save | CommitOnly | 0, including when available balance is zero |

- Frontend actions follow the table. A Sales Order exposes only Save. The server rejects mismatched actions, including an invoice or Credit Memo submitted as CommitOnly, and derives credit applicability from the document type and authorized configuration.
- Successful Sales Invoice and Credit Memo commitments validate the document, permissions, applicable mappings, and credit balance. Commit the immutable document and one default credit debit together, enqueue accounting synchronization and applicable electronic delivery, and prepare only applicable authorized reporting. A Credit Memo requires the applicable original invoice reference and preserves that record.
- An entitled, authorized Sales Order with valid mappings saves at zero credit balance and queues accounting synchronization. Verify its synchronization status and audit history. Its wallet does not change and there is no credit check, reservation, delivery job, or BIR reporting job. Delivery, reporting, and credit consumption status are Not Applicable.
- Failed validation or commitment leaves the wallet unchanged. Concurrent or repeated Save & Send requests with the same idempotency key produce at most one commitment and debit. Verify transactional rollback and reuse of the committed result.
- Accounting synchronization, resends, electronic delivery retries, and reporting retries never debit the wallet. A delivery failure after successful commitment retains the original debit. Test the independent statuses for commitment, synchronization, delivery, reporting, and credit use.
- A committed Sales Order can be referenced by a new invoice. Verify that only the resulting invoice's successful Save & Send debits credits. The original order is preserved and unauthorized, duplicate, or excessive fulfillment is rejected.


## Development annual test offers

`GET /api/billing/catalog` exposes `testOffers` and `payMongoSandboxAvailable` for the opt-in Development environment. Registration accepts the annual tester plans with synthetic `.test` addresses. Customer sessions and CSRF protection apply to activation, checkout initiation, and payment verification.

| Route | Behavior |
| --- | --- |
| POST /api/billing/demo/activate | Activate the registered Free Demo after verification. A repeated request returns the existing subscriber. |
| POST /api/billing/paymongo-sandbox/checkout | Create or reopen the registered tester’s ₱1 checkout with PayMongo GCash and card. |
| POST /api/billing/checkout/{id}/paymongo-sandbox | Retrieve the owned session from PayMongo. Check sandbox mode, session and order references, amount, currency, payment status and method. Return the hosted URL while pending. On verified payment, atomically persist the payment evidence and provision the subscriber once. |

Both offers allocate 5,000 credits at activation and expire the lot with the annual term. The vendor performs company onboarding. Production catalog selection and activation exclude the test offers.

## Company master data and financial previews

Routes are relative to `/api/workspace/{subscriber}/companies/{company}/master-data`. Customer sessions, company grants and the existing CSRF header apply. Mutations take the subscriber lock and recheck access.

Company records expose VAT Codes on the existing `tax-groups` route. New VAT code forms configure classification and components. Previously stored price treatments supply a fallback for older item records. Sales Order and Sales Invoice lines may send `vatPricing` as `Inclusive` or `Exclusive`. The line editor selects the built-in `VAT` code at 12% with inclusive pricing. Exclusive pricing offers `VAT`, `ZRT`, `EXT` and `NVT`. The server checks the required classifications and pins the effective treatment. A Sales Invoice linked to an eFiscal Sales Order uses the order line's pricing treatment when the request omits a selection. The invoice may select a different treatment. New lines accept `manualDiscount` with `method` set to `Percentage` or `Fixed` and a decimal-string `value`. A fixed discount applies to the whole line. Validation responses can contain multiple `lines[index].field` errors.

The `ewt-codes` master record uses the existing tax management permission and effective-revision model. It supplies the ATC, income-payment description, account reference and rate to date-scoped invoice options. Application still requires buyer-confirmed evidence and a valid base net of VAT. Account lookups support classification filtering. PHP remains an implicit built-in currency and appears alongside the configured currency records in Master Data.

Invoice permit administration accepts an optional branch scope and separate OCN. A branch permit takes priority over the company-wide permit and the applicable authorization is pinned on commitment. The PDF preview resolves the same financial and template settings without consuming a credit or reserving a number. The committed client viewer displays delivery attempts in the Transaction Log. It exposes accounting synchronization when a confirmed destination record exists. The structured invoice, delivery and audit evidence remain in their existing authorized contracts.

| Route | Behavior |
| --- | --- |
| GET / | Authorized record definitions, editor fields, RDO references, permitted custom definitions, statutory reference catalog, and the published `fiscalChoices` visible to this company role. |
| GET /{kind} | Records with search, active and kind-specific filters, sorted columns and 25-row pages. |
| GET /{kind}/lookup; GET /{kind}/{id} | Scoped reference search and record detail with revision history. |
| POST /{kind}; PUT /{kind}/{id} | Create or revise a record. Updates include the previous revision. Changing the active status appends a revision. |
| GET /{kind}/file?format=csv or xlsx | Export customers or items, or set `template=true` to download the import columns with import permission. |
| POST /{kind}/import/preview, /confirm, /errors | Upload a single multipart `file`. Preview validates the file and returns a signed, short-lived `previewToken` if valid. Re-send the same file and token to confirm. The errors route returns a CSV report. |
| POST /resolve-price; POST /calculate | Resolve dated prices and UOM factors or return financial totals, due date and applied rule revisions. Use decimal strings and ISO calendar dates. |

Calculation results distinguish a Credit Memo reversal direction from its amount magnitude. The calculation transaction is read-only. It does not persist a financial form, issue a number, generate a transaction, or access the Save & Send wallet.

## Platform fiscal defaults

Vendor sessions with `FiscalDefaults.Manage` can call `GET /api/vendor/fiscal-defaults` for the catalog and current revision. `PUT` expects `expectedRevision`, selected `choiceIds`, and `invoicePaper`, with optional `invoiceStyle` and `customChoices`. Publishing appends an audited version and returns 409 for stale revisions. `POST /api/vendor/fiscal-defaults/invoice-preview` takes `paper` and optional `style` and renders fictional invoice data. Writes and previews require the CSRF header.

The Development bootstrap grants this permission to new synthetic vendor administrators. For an existing local synthetic vendor, operators can run the API with `--grant-local-fiscal-defaults-admin <development-email>` against the designated loopback database.

The published fiscal choices control suggestions and references in company master data. Supported presets populate a new form for company review. Client writes still require company permissions and existing financial rule validation. Withholding choices are references, and company withholding components may be configured for calculation preview. Platform publishing uses no document credits and writes only platform configuration.

The company master-data menu returns `lineDiscountPresets` with transaction IDs for published commercial line presets and the supported statutory presets for Senior Citizen medicine, PWD medicine, Solo Parent, National Athletes and Coaches, and Medal of Valor. Sales Orders and Sales Invoices can select these IDs directly in the Discount dropdown. For a statutory preset, the line evidence may include `authorizedItemId`. The server accepts that authorization only from a user with `DiscountGroups.Manage` in the document's company and only for the selected item. The same statutory eligibility and invoice evidence checks apply to saved company rules and directly selected presets. The server pins the rule and its revision in committed documents. Reference-only entries remain informational.

Select statutory discounts on the line items. The form shows one buyer ID field when a selected discount needs it. For direct presets it sends `attestedStatutoryIdNumber` to attest the ID, supporting documents and eligibility for the full discounted quantity. The server requires company discount management permission, derives the category from the preset, and applies the existing item, buyer, and statutory checks. Split partially eligible quantities into separate lines. Sales Invoice preview and commitment accept an omitted digital signature. The printed invoice retains a blank buyer signature box for manual signing. Credit Memos use the original invoice terms.

For qualifying National Athletes and Coaches sales, the calculator applies the statutory discount to the VAT-exclusive amount and retains applicable VAT on the price before that discount, per RR 13-2020 section 5. The Medal of Valor preset also applies its 20% discount to the VAT-exclusive amount. On VATable lines, it retains VAT on the pre-discount price for both inclusive and exclusive price entry. On Non-VAT lines, it applies the discount without adding VAT. The invoice PDF displays statutory discounts separately from the gross VAT breakdown. The calculation API continues to expose net sales buckets.

New Sales Invoices pin the shared layout version at commitment. The template version advances when paper size or appearance changes. The chart of accounts is a company-scoped master list with CSV/XLSX import. Sales lines can select an active account from that list. The client wallet directory supports lookup by subscriber or company name and uses the existing permission-gated, idempotent credit adjustment API.


## Company document API

Routes are relative to `/api/workspace/{subscriber}/companies/{company}/documents`. Existing CSRF and scoped roles apply. Use `GET /{type}/options` for supported settings and options, `GET /numbering` to read authorized branch series, and `POST /numbering/{type}` to publish a series revision. `POST /{type}/preview`, `/pdf-preview` and `/email-preview` are read-only. The financial preview supplies the confirmation token for `POST /{type}/commit`, which requires a unique operation key and the same approved document input. Recover a committed response with `GET /commit-result/{key}`. The supported types are `SalesInvoice`, `CreditMemo` and `SalesOrder`. The company register (`GET /{type}/register`), its CSV export (`?export=true`), immutable detail (`GET /{type}/{id}`), issued PDF (`/{type}/{id}/pdf`), source lines (`/{type}/{id}/source-lines`), related links in the detail response, and `GET /delivery-history` are scoped reads. Resend and retry require an allowed operation and independently authorized recipient or existing delivery job. The development external-order fixture exercises the source interface without a live connection.

Sales Order source lines expose the saved WHT selection as `whtRate` and the header defaults under `invoiceDefaults`. Creating a linked Sales Invoice uses those rates and the saved CWHT selection as editable defaults. The invoice recalculates withholding from its own quantities and amounts. The order Class initializes the invoice Class. An invoice may submit a different active Class or send `keepSourceClass: false` with no Class when the branch allows it. The committed invoice preserves the Sales Order reference and line allocations. Payment terms, remarks, salesperson, purchase order reference and external reference are also copied when present.

Selecting a customer for a Sales Invoice or Credit Memo calls `GET /{type}/customer-sources` with `customer`, `branch`, `on`, optional text search `q`, and for credit adjustments `adjustment`. The read returns up to 50 eligible sources with their number, date, reference, status, total and remaining amounts, plus prior credit amounts where applicable. Selecting a source loads its remaining eligible lines into the form. Source detail reads accept the customer and branch context from the picker. Source reads, selection and previews use zero credits.

Sales Order source lines include recorded quantity, UOM, unit price, VAT pricing mode, and the IDs of the recorded tax group and applied commercial line discounts. Preview and commitment resolve the selected groups for the new date and validate eligible quantity. Document-wide discounts and statutory eligibility are reviewed on the new invoice. Credit Memo lines use the original invoice terms and prior adjustments. Commitment revalidates source ownership and available quantity and amounts under the existing allocation lock.

A Sales Invoice linked to an eFiscal Sales Order defaults to the order currency. An override requires an explicit unit price for every line in the invoice currency and uses the applicable exchange rate for the invoice date. Selecting a non-VAT code from a VAT-inclusive source line switches its invoice pricing to VAT exclusive. The order reference and ordered quantities continue to govern the allocation.

Sales Order detail returns `salesInvoice.canCreate` and `salesInvoice.fullyInvoiced` based on the committed line allocations in base units. The create action also requires active company access and Sales Invoice write permission. Fully invoiced orders keep their related invoice links. A Credit Memo adjusts its invoice and does not reopen the original Sales Order.

Linked returns and price adjustments against native Sales Invoices allocate the original income and VAT withholding over the gross credit. A credit of the final remaining amount reverses the remaining balances exactly. Withholding reversals are separate from output VAT and reduce the net credit. This workflow covers adjustments to the sale. Post-invoice corrections to withholding alone require a separate workflow.

Sales Orders and Sales Invoices accept the fixed line `whtRate` and transaction-level `creditableVatWithholding`. Both use the existing PHP and VATable-sales checks. Sales Orders pin the calculated withholding with the order. Sales Invoice issuance applies the withholding selected on the invoice.

The customer lookup includes connected accounting Sales Orders and verified historical invoices when the current connector, role and development evidence allow the existing inbound operation. It exposes external totals only when supported by the provider evidence. The AccountingSuite outbound bridge retains its approved direction. The line grid can restrict the invoice’s buyer-confirmed EWT calculation to covered lines. The invoice still uses one EWT rule and verifies its base against covered net sales.

The PHP Sales Invoice preview returns `coveredCwtSales` as a decimal string from the covered lines after discounts and before VAT. The invoice form uses that amount to fill the WC158 tax base when coverage or invoice amounts change. The buyer confirmation and supporting reference are required to apply withholding.

Vendor **Companies → Branches** includes **Require Class on transactions**. Existing branches default to optional. The document options payload exposes the branch flag. Preview and commitment validate the selected `classId` against active company accounting dimensions of type `Class`. Linked documents inherit their original Class when one is recorded. The original Class code, name and revision are pinned in the committed header. This setting applies to Sales Orders, Sales Invoices and Credit Memos.

Company Setup uses Sales Invoice options to show the available entry action and the subscriber credit balance to authorized users. It uses the numbering register to show whether an effective series is published for the entry branch today. The transaction preview and commitment validate the actual document date, branch, delivery configuration, recipient and credit balance.

`POST /template-preview/{type}` renders the shared PDF with fictional values. It takes no layout input and uses no credits. New commitment rejects a custom `pdfTemplateId`. The server pins the current shared version and preserves the original bytes after rendering. Sales Invoice previews and new commitments use the published platform paper size. The layout draws on the [BIR RMC 77-2024 annex](https://bir-cdn.bir.gov.ph/BIR/pdf/RMC%20No.%2077-2024%20Annex%20A1-B6.pdf) and separately shows creditable withholding in line with [BIR guidance on RR 6-2026](https://bir-cdn.bir.gov.ph/BIR/pdf/PR114OCT1026.pdf).

A Development fixture company can request `includeFiscalExamples=true` on `POST /template-preview/SalesInvoice?variant=B1` through `B5`. It uses the company's sample permit and renders fictional sales, a statutory discount ID, a blank manual signature box and CWT. It assigns no serial number, sends no mail and consumes no credits.

The shared Sales Invoice sample accepts an optional `variant` query parameter (`B1` through `B5`). Vendor template previews accept the same option in the request body. A1 and A2 explain required fields. B6 is linked as a supplementary payment receipt reference. Actual invoices derive their presentation from the seller registration and calculated totals. Mixed non-VAT invoices use the pinned `subjectToPercentageTax` flag on company-authorized non-VAT tax groups to show the applicable net sales subtotal for B5. This classification does not compute or charge percentage tax.

Vendor fiscal publication can edit the display name and note of built-in presets and change the default commercial discount rate. Built-in statutory calculations and source references use their verified definitions. Vendor template editors can place the note above or below the line items and the additional footer above or below the permit block. The published PDF version pins both positions. The sample preview uses `SI-000001` and the company logo when configured, with a sample mark for other previews.

## Connector API contract requirements

Future vendor APIs keep import, validation, sandbox testing, approval, publication and revocation distinct. Imported endpoint or auth definitions cannot execute automatically. Client APIs list published, entitled versions, initiate account authorization, discover authorized files or shops, bind one per selected connection scope, configure and validate mappings, test, and activate with an audit trail. Return permitted capabilities, versions, connection status and sanitized diagnostics. Credential material and encrypted storage references stay server-side.

Return orders and original external identities as eligible source records. Quantity, cancellation, refund and duplicate checks apply when the company explicitly commits an invoice. Connector lookups, spec upload, configuration, test calls, sync and retries are zero-credit operations. Connector validation and runtime endpoints belong to the later phases in the master requirements.


### Phase 7 routes

The Vendor Super Admin Builder uses `/api/vendor/connectors` for the registry, choices, details, create and version updates. The `/{connectorId}/versions/{versionId}` suffix supports `import`, `validate`, `approve`, `publish` and `copy`. Uploads use multipart `file`, an `expectedRevision` query parameter and the existing CSRF header. Version mutations require the current revision. Publishing is restricted to approved development adapters. Connector-level disablement suspends running bindings. Lifecycle transitions through `POST /{connectorId}/lifecycle` block new bindings on deprecation and suspend existing bindings on retirement. Published versions remain pinned.

Client endpoints use `/api/workspace/{subscriber}/companies/{company}/connect`. Read the marketplace and individual connector details from `/catalog`. Development authorization uses `POST /catalog/{code}/authorize` and returns an expiring binding ticket and authorized fictional resources. Binding through `POST /connections` requires the ticket, version, resource, name and optional branch. Connection actions include test, mapping, activate, reauthorize and disconnect. The mapping read returns the field metadata and saved revisions. Connection responses expose status and version but omit credential reference details and ciphertext.

The AccountingSuite marketplace card includes `accountingSuiteOffer` with the paid plan eligibility, checkout availability and the subscriber-level registration limit. Clients can review setup in the listing while checkout and live connection are pending. [AccountingSuite setup guide](ACCOUNTINGSUITE_LOCAL_SETUP.md#connect-from-the-efiscal-marketplace)

Active mock accounting connections expose searchable Sales Orders and development master data under the connection. Active mock stores import source records into `/source-orders`. The register and detail return source state and related invoice links. Eligibility is rechecked through the invoice provider interface at preview and commitment. No connect route issues documents or applies a credit debit. `GET` and `POST /bridge/registrations` manage authorized pending development agent metadata. `POST /bridge/registrations/{id}/revoke` revokes a registration in that company. These routes report the runtime as unavailable until an approved agent is implemented.

The AccountingSuite marketplace card reads the scoped connection status from `accountingSuiteOffer.connection`. It reports ready document types only while the signed bridge is current, the observed resource matches the saved binding, and the enabled mapping matches the provider references. The synchronization register uses this health for the AccountingSuite destination and links destination management to the dedicated bridge setup. The provider Class keys are taken from the approved control invoice and included in the pinned posting and readback contract when present.

Development AccountingSuite registrations report `readOnlyBridgeAvailable`, the latest observed resource and schema, and the owner-approved binding. `POST /bridge/registrations/{id}/bind-resource` requires the Account Owner and a fresh matching observation. `GET` and `PUT /accountingsuite/mappings` read and approve the typed document mapping for the selected registration and branch. The owner selects company master-data records with mapping and integration grants. The signed agent routes under `/api/bridge/accountingsuite/v1/registrations/{id}` support enrollment, heartbeat, claim, permit and result. The registration determines the company scope. The server uses the increasing sequence and a lease to authorize one write per step. The existing reconciliation job API can queue a repeat read of a confirmed AccountingSuite document. [Windows bridge setup](ACCOUNTINGSUITE_LOCAL_SETUP.md#enroll-the-read-only-development-bridge)


## Phase 8 mapping and accounting routes

Company Connect exposes `/mapping-fields/{direction}`, `/mapping-profiles`, and profile-level `/versions`, `/activate`, `/disable` and `/preview`. Save a new version against the current revision. A preview returns validation, sanitized source information, transformed payload, request operation and an expected response example. Previews use a synthetic document or an authorized committed document. Connection reference choices and updates use `/connections/{id}/references`. Suggestions require a company administrator to confirm them before saving.

Company Connect exposes `GET /accountingsuite/contract` for document coverage and `GET /accountingsuite/sales-invoices/{id}/preview` for a committed Sales Invoice. Both require active subscriber membership, company access and `Mapping.Manage`. The preview additionally requires Sales Invoice view permission. It returns the versioned accounting projection and unresolved reference keys, or `MappingReviewRequired` when the committed amounts or tax treatment are outside the verified mapping. The link under `fiscalEvidencePath` uses the existing internal structured document route and its integrity checks. See the [AccountingSuite API checkpoint](ACCOUNTINGSUITE_LOCAL_SETUP.md#efiscal-api-checkpoint).

`GET /accountingsuite/documents/{type}/{id}/handoff` requires `Integration.Manage`, the document-type view grant and access to the active subscriber and company. It returns the committed Sales Order, Sales Invoice or Credit Memo fields under the `accountingsuite-outbound-v1` contract, with the original accounting job ID and source line allocations. It omits arbitrary custom fields and uses private, no-store caching. The handoff is read-only and independent of delivery and billing. See the [outbound workflow and editing policy](ACCOUNTINGSUITE_LOCAL_SETUP.md#outbound-workflow-and-editing).

Configure one automatic or manual accounting destination by document type and branch through `/accounting/destinations`. `/accounting/jobs` supports company, date, branch, type, connection, status and document-number views. `/accounting/jobs/{documentId}` returns scoped attempts and confirmed external identity. Its `/retry` action supports `retry` before submission and `verify` after ambiguous submission. An optional activated replacement mapping is accepted before submission for the same pinned destination. Neither action alters commitment or wallet data.

Vendor routes include `/api/vendor/connectors/mapping-templates` and `/runtime/options`, `/runtime/policies`, `/runtime/test` and `/runtime/monitor` under the vendor connector root. They expose the existing granular grants, approved revision-specific endpoints, sanitized test results, rate-limit diagnostics and aggregate operations.

Store retrieval accepts an optional bounded `limit`, a prior `after` cursor and a `changedSince` timestamp. A synthetic refund refresh appends a status observation and reduces eligible source quantity while preserving the external identity. The invoice handoff uses customer and item identity mappings. Source shipping, discounts, refunds and taxes are visible for review. Applying those amounts to an invoice still requires the existing authorized financial workflow.


## Phase 10 / 10.1 reporting preparation API

Routes are relative to `/api/workspace/{subscriber}/companies/{company}/reporting`. GET `/` accepts a one-based `page` (25 documents per page) and returns eligible invoices/credit memos, preparation/simulation indicators and server-derived actions. Mode is PreparationOnly; liveTransmissionEnabled and officialApiAvailable are false. GET `/{document}` returns authorized internal evidence, its schema version, SHA-256 and optional simulation. All government statuses remain NotSubmitted.

POST `/{document}/prepare` copies immutable committed evidence once; retries return the same preparation. POST `/{document}/simulate` is Development-only, requires an existing preparation and synthetic subscriber/document, validates local integrity and records SimulationValidated once. It does not imply BIR validation or acceptance. Reads require Reports.View; mutations also require Company.Manage. Every route checks subscriber and company scope; mutations require CSRF and revalidate permissions under the subscriber lock. Sales Orders and unavailable resources return 404. Simulation before preparation returns 409. No transmit endpoint exists. All operations consume zero credits and leave document processing states unchanged.

GET /readiness under the company reporting group summarizes taxpayer verification, registration evidence count and effective company and branch RDO assignments as of the Manila calendar date. The endpoint requires Reports.View and company access. It reports issuance and transmission as disabled. An RDO assignment is registration context and confers no authorization.

### Regulatory authorizations

Company routes are under /api/workspace/{subscriber}/companies/{company}/regulatory-authorizations. GET / lists paginated evidence metadata and grant-derived actions. POST / and POST /{id}/versions accept multipart metadata (JSON) and one evidence file. GET /{id}/history returns versions and review events. GET /{id}/versions/{number}/evidence checks scope and integrity before an attachment download. POST /{id}/versions/{number}/reviews requires a decision, reason and expectedSequence. GET /eligibility takes branch and documentType and returns the Manila evaluation date, applicable and expired records, limitations and disabled runtime decisions. New records require expectedVersion 0 and new versions require the current version. Invalid data returns 400, missing scope 404, and stale or contradictory changes 409.

### Provider accreditation API

Development-only routes under /api/vendor/accreditation require a vendor session and explicit view or edit grants. GET / lists versions by category and page. GET /{category}/{key} returns history. POST on that path creates a version from multipart metadata and optional evidence. GET /{category}/{key}/{number}/evidence downloads integrity-checked bytes. Version metadata records review identity and timestamps. A documented outside decision does not mark official accreditation verified. Requirements need a BIR HTTPS source reference, a regulatory section, a description and applicability. The application does not fetch or run uploaded content or source URLs.

### Canonical invoice API

GET /{type}/{id}/structured on the company documents API returns the verified internal envelope or available=false for a legacy document. GET /{type}/{id}/structured/download returns the exact hashed UTF-8 JSON bytes as an attachment. POST /{type}/{id}/structured/generate produces a legacy envelope once and returns the existing envelope on retry. All routes require the document-type view grant, company and subscriber scope. Sales Orders are excluded. Generation and retrieval do not call billing or the delivery workers. A mismatched digest returns 409.

### Structured invoice validation and schema registry

The structured invoice response includes internalSchema, issues, schemaChecksum, regulatoryEvidence and officialSchema under validation. officialValidation remains NotPerformed. The download endpoint verifies both hashes and returns the exact stored bytes. GET /api/vendor/regulatory-schemas is Development-only and requires the Accreditation.View grant. It returns verified registry checksums and the reserved official classifications. The permanent document viewer exposes the internal summary, JSON, validation results and legacy generation.

## Development reconciliation and historical issuance

The company-scoped `/connect/reconciliation` routes expose versioned coverage, an impact preview, explicit activation, durable jobs, current and historic registers, comparison evidence, investigation events, and CSV/XLSX reports. Coverage defaults to the supplied adoption date and includes both boundary dates. External discovery applies the approved issuance scope, document types and exclusions. A committed eFiscal document keeps its reconciliation obligation and its pinned accounting destination regardless of discovery coverage.

Exact match rate divides fresh exact matches by fresh conclusive eligible outcomes. Verification coverage divides fresh conclusive eligible outcomes by all eligible comparison units. Partial, incomplete, unavailable, stale and unchecked results do not enter the fresh conclusive count. Historical exclusions and out-of-scope results are reported separately. Export rows retain the individual currency. Investigation events cannot resolve discrepancies without successful subsequent verification.

Accounting destination windows are approved through `POST /connect/accounting/destination-windows` and listed with the synchronization destinations. Dates are inclusive. For a branch and document type, conflicting windows are rejected. A confirmed transition can close a prior open window on the day before the next starts. A committed synchronization pin keeps its original destination. Closed or repointed destinations never rewrite previously posted identities. A linked Sales Order or invoice from another company file requires review before an accounting relationship can be posted.

Historical Sales Orders and eligible historical Sales Invoices are retrieved under the connected accounting account and company file. Retrieval records evidence and can populate an in-session form. An eligible historical Credit Memo request carries `historicalInvoiceReferenceId` and each selected `externalLineKey`. The development ledger fixture has a complete, immutable adjustment history for a single PHP VATable line. Commitment re-reads the scoped original, combines external and local prior adjustments, and uses the existing subscriber lock and one-credit commitment. Production providers, unsupported tax treatment, and incomplete or stale original evidence require review or remain unavailable.

The synthetic commerce mapping version can bind a distinct shipping item and a seller-funded line discount group. Only complete supported financial evidence populates product and shipping lines. Bind the shipping item's external reference and select the reference operation for the Item field in the destination outbound profile before synchronization. The fixture invoices PHP 582.40 and records PHP 562.40 as settlement evidence. Commission, fees and deductions are separate from customer discount and invoice revenue. Vouchers, subsidies, refunds, cancellation and unverified treatments require review. Retrieval, reconciliation, reporting, and synchronization consume zero credits.

## Taxpayer portability and preservation

Authorized users may request a company ZIP for an inclusive business date range via `POST /api/workspace/{subscriber}/companies/{company}/portability`. Generation is bounded to 100 documents, one year and 24 MiB of uncompressed entries. The response identifies a completed export and its SHA-256 checksum. `GET /portability` lists generation history without loading archive bytes. `GET /portability/{id}/archive` rechecks company scope and SHA-256 before returning the archive with private, no-store caching. It contains a JSON manifest, structured original records and evidence, and eligible original PDFs. Credential material, unrelated tenant data and raw request logs are excluded.

The adjacent `/preservation` routes record retention policy versions and scoped legal holds. Only an account owner may release a hold. Release is a separate event and carries no disposal authority. `/continuity` records incident revisions and controlled synthetic manual invoice references. Its development-only deadline policy and preview routes calculate labeled fictional dates in Asia/Manila.

`GET /api/vendor/bir-connector` requires the connector view grant and includes reporting queue counts by mode and state. Development governance counters cover latest incident states, open legal holds and generated exports. The counters contain no taxpayer or record identifiers, and provide no detail access.

`GET /api/billing/subscribers/{subscriber}/provider-records` lists confirmed commercial charges and refunds scoped to the authorized subscriber. Provider invoice and tax fields remain unavailable pending verified authorization. No client fiscal record or wallet entry is created.

## Future regulator read contract

A regulator read request would specify the taxpayer, company, date range and optional branches for an allowed record category. The server would intersect requested scope with an independently authorized, active and unexpired read grant. Any RDO restriction would use effective company or branch assignments for the records requested. Nationwide access would require a separate explicit grant. A request parameter cannot confer scope.

The records available to this contract would be committed invoice and credit memo data, applicable tax summaries, reconciliation evidence, reporting history and authorized audit evidence. Each read and export would record the grant and resolved scope. The contract defines future authorization requirements. There are no regulator accounts, credentials or read endpoints for this contract in Phase 10.

### Transaction calculation and presentation

The authoritative document preview and read endpoints expose each line's stored VATable, exempt, zero-rated and non-VAT bases, both withholding amounts, and the pinned terms. The client displays these decimal strings directly. The document rounding value measures the difference from unrounded inputs and is already reflected in the calculated total. Adding it again would double-count it.

`GET /api/workspace/{subscriber}/companies/{company}/documents/{type}/options` includes active company currencies for authorized Sales Order and Sales Invoice entry. A direct entry can omit its currency override to let the server resolve the customer default, with PHP as the fallback. Linked invoices inherit their source currency and Credit Memos use the original invoice's saved currency and terms. The same preview resolves authorized customer recipients, customer and group terms, price lists, taxes, and discounts. The editor requests a preview after input settles and applies results for the current inputs only. Previews use zero credits. Final commitment still revalidates the server preview and its confirmation.

New document snapshots pin exact unit-price rendering for PDF generation. Quantity and exact unit-price displays show at least two decimal places and retain significant fractional digits. Extended totals use the committed currency precision. Older snapshots without the exact unit-price flag use currency precision for issued unit prices. Original issued files remain served from storage.

The supplied brief's arithmetic reproduces PHP 4,665.17 by subtracting the displayed PHP 245.54 discount from the displayed PHP 4,910.71 base. Retaining decimal precision through both steps and rounding once gives PHP 4,665.18. That arithmetic is a test fixture. It establishes neither a permitted 5% statutory rate nor any requirement to change eFiscal's configured calculation sequence. Page 3 shows the discount on the line and page 4 repeats the same type and amount in the summary. There is no displayed evidence of two cumulative deductions. Page 4 leaves the ID field blank. Page 5 puts PHP 4,665.18 in the line's Gross and Amount columns and in the footer's VAT-inclusive sales and net-of-VAT fields, while also showing the PHP 245.54 discount. The printed footer does not show how subtracting that discount yields its PHP 4,665.18 total. Its gross and sales labels differ from the PHP 5,500.00 transaction starting value. eFiscal treats those differences as reference inconsistencies and independently presents inputs, discounts, bases, taxes and the stored amount due. Existing verification gates for statutory discounts, withholding and regulatory transmission continue to apply.


### Company settings and regulator access

`GET /api/auth/bir/availability` reports whether the fictional Development flow is enabled. The enabled `POST /api/auth/bir/login` uses the standard CSRF flow and accepts verified regulator fixtures. Company assignments come from `GET /api/bir/grants`, optionally filtered by `rdo`. Read and export requests use `GET /api/bir/records/{category}` with the grant, subscriber, company and date bounds, plus an optional narrower branch or district. The `audit` category supports `activity` values `session`, `access` and `action`, and a bounded `q` search. Exports require the explicit export grant.

The regulator records route accepts `export=true&format=xlsx` for the current page. The documents category also accepts `documentType=SalesInvoice` or `CreditMemo` and a `documentId` for a read-only line and total preview. The preview rechecks the same grant, branch, RDO and document-date scope. Client document registers accept `export=true&format=xlsx` with the existing export grant. The client company audit route at `/api/workspace/{subscriber}/companies/{company}/reports/audit` accepts `from`, `through`, `page` and `export=true`. Audit requires Reports.View, and Excel download also requires Documents.Export.

Company audit events store before-and-after values for selected company profile, branding, branch, tax registration, email and numbering settings. Client report viewers with Company.Manage can view or export the recorded setting values. Company-wide password-change and recovery events identify the account and time in its authorized company files, with no password, hash, token or credential values. Template revisions show name and version. Historical settings events retain their original level of detail.

The permissioned Development vendor routes live at `/api/vendor/companies/{subscriber}/{company}/bir-access`. The register returns branches, eligible fictional identities and scoped assignment history. Create a fixture with `POST /identities`. Omit `rdoCode` to restrict the identity to the selected company, or supply a district from the company's registered RDOs. Assign access with `POST /grants` and close an assignment with `POST /grants/{id}/revoke`. Identity restrictions are checked when issuing and reading grants. Assignment accepts JSON or multipart containing JSON `metadata` and one fictional PDF `evidence` up to 2 MiB. The register exposes its filename and SHA-256. `GET /grants/{id}/evidence` checks vendor permission, company scope and file integrity and audits the download. The platform-level account status control suspends the identity and invalidates its sessions.

The vendor register returns the currently effective `companyRdo` and each branch's effective `rdoCode`. New assignments derive their pinned RDO from the company or selected branch on the Manila start date. A supplied `rdoCode` must match that registration. Unscoped Development grants remain visible to the vendor and require reissuance. Regulator grant reads and record exports enforce the pinned RDO even when a request omits its RDO filter. The server resolves document district by business date and branch and uses the requested end date for the taxpayer and branch register.

Company administrators can read `/api/workspace/{subscriber}/companies/{company}/reporting/settings`. Synthetic companies can save an approved simulator version or preparation only through PUT. Queueing checks the company preference and active platform version. Platform vendor routes cannot change the preference.

A local operator can grant these separate capabilities to existing verified synthetic vendor staff with `--grant-local-regulator-admin` or `--grant-local-billing-admin` and the staff member’s fixture email. These commands require a dedicated loopback Development database.
