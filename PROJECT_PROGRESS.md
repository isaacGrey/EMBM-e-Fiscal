# Implementation progress

## Task 01 implemented

Initialized Git at `D:\EMBM-eFiscal`. Built a responsive public site, shared design system, illustrative credit estimator, sample client workspace, and distinct client, vendor, and BIR portal foundations. Account sign-in is disabled. The vendor and BIR shells expose no private records or usable actions. The BIR sign-in preview accepts an optional RDO context locally without granting scope.

Added the ASP.NET Core API host, process liveness, development OpenAPI, Problem Details, structured logging, optional EF Core PostgreSQL registration, and a Docker build definition. The client preview checks the local health endpoint through the Vite proxy. No database was contacted.

## Product positioning correction

The public site now presents EMBM eFiscal as a dedicated Philippine electronic invoicing SaaS from EMBM Services OPC. The hero, sample invoice workspace, six planned capabilities, integration and pricing sections, FAQs, and page metadata reflect that scope. The four named accounting products remain external systems, and Shopee and TikTok Shop are planned sources for eligible orders. Sales Orders are explicitly supporting commercial documents and do not automatically become reportable invoices. The master requirements and development instructions record the scope permanently.

The TypeScript and Vite production build passed. All nine Playwright tests passed against the production preview at desktop (1440px), tablet (820px), and mobile (390px) widths. The checks covered the revised hero and CTA, six capability cards, planned connector labels, Sales Order reporting language, estimator, and portal flows. Desktop and mobile full-page screenshots were inspected. Graphify's local source index was refreshed.

## Phase 1 verification

- TypeScript and Vite production build passed.
- .NET Debug and Release builds passed with zero warnings and errors. Four API integration tests passed in each configuration.
- Nine Playwright tests passed against Vite development and production-preview servers. The browser checks covered desktop (1440px), tablet (820px), and mobile (390px), estimator calculations and validation, FAQ and navigation, sample onboarding, live API liveness, dialog controls, and privileged access screens.
- Inspected full-page and viewport screenshots for desktop, tablet, and mobile. Chrome DevTools Protocol collected homepage console and network diagnostics and script/layout metrics. The production homepage checks found no browser warnings, errors, failed requests, or horizontal overflow.
- Graphify local code graph generated and queried: 236 nodes, 417 edges, and 11 communities. Outputs are local under `graphify-out/`.
- Docker daemon unavailable on the development machine. Image build and PostgreSQL connectivity were not verified.

## Phase 2 public website and subscription preview

Added dedicated Features, Integrations, How It Works, Pricing, FAQ, Resources, and Contact & Support pages using the existing public brand and homepage. All six connectors show Planned. Support requests can be prepared and copied locally.

Pricing uses one illustrative catalog for Starter, Business, and Enterprise, monthly and annual billing, allowances, integration eligibility, renewal, and top-up packages. The estimator calculates monthly and annual credits and recommends a plan using company file and user allowances. See the Save & Send correction below for the current credit rules. It selects an eligible plan from the catalog or reports when no plan fits. The registration preview carries the plan and billing period, validates B2B and B2C sample details locally, and clears details after validation. Client, vendor, and BIR login previews remain separate and locked.

Verified Phase 2 on the existing local frontend and API servers. TypeScript and the Vite production build passed. All 15 Playwright tests passed across desktop, tablet, and mobile, including monthly and annual billing, credit estimates and shortfalls, both registration classifications, return to Pricing, separate login previews, and public navigation. Browser and Chrome DevTools Protocol checks found no page errors or failed requests on the tested journeys. Registration produced no write requests or browser storage entries. Separately verified the support clipboard action and checked Pricing and registration at 320px. Inspected desktop and mobile screenshots under `frontend/TestResults/phase-2`. Refreshed and queried the Graphify source graph.

Commercial values and preview terms are illustrative. Live authentication, payments, provisioning, connector activation, support delivery, and government access are outside Phase 2.

## Save & Send credit model correction

Public pricing, the estimator, FAQs, and registration now use Save & Send Credits. Estimates count Sales Invoices and Credit Memos at the default rate of one each. Sales Order volume can be entered for context and contributes zero. Plan recommendations still consider company file and user limits.

The permanent specifications distinguish CommitAndSend for Sales Invoices and Credit Memos from CommitOnly for Sales Orders. The architecture and API contract document atomic and idempotent deductions, order conversion, independent statuses, and acceptance criteria for the financial and connector modules.

TypeScript validation and the frontend production build passed. All 15 Playwright tests passed across desktop, tablet, and mobile. The pricing regression checks that raising Sales Order volume to 100,000 leaves the credit totals and plan recommendation unchanged, while one additional Credit Memo can change the recommended tier. Verified the Buy Credits link and inspected the estimator at desktop and mobile widths. Graphify was refreshed.

## Phase 3 identity and onboarding

Implemented persisted B2B and B2C identities, subscription selection, verification and recovery email links, protected cookie sessions, account lockout, CSRF protection, and revocation. Verified accounts without a subscriber remain at Pending Payment. Local vendor bootstrap is explicitly gated to Development. BIR access stays disabled.

The existing EF Core context now has an additive identity and tenant migration. Company onboarding, private PDF evidence, effective-dated RDO assignments, branch setup, checked company and branch switching, subscriber and profile settings, and team invitations and membership permissions use authorized PostgreSQL records. Security-sensitive updates produce audit events. Only synthetic development subscribers were provisioned, using local database commands and a simulated local mailbox.

Verified the migration on dedicated loopback PostgreSQL development and test databases. No model changes are pending. The .NET Release build and frontend TypeScript and Vite build passed. Seven backend tests passed, including expired and consumed tokens, session expiration and revocation, cross-tenant denial, privilege escalation prevention, and production denial of development and government access. All 21 Playwright tests passed across desktop, tablet, and mobile. A separate browser smoke check verified local vendor bootstrap, customer scope denial, and sign-out. Reviewed browser screenshots and refreshed Graphify. Rechecked the desktop and mobile onboarding flows after clarifying the workspace navigation's active state.

Production mail, vendor MFA, official RDO data, payment and paid provisioning, live integrations, and government access are outside this verification. The Save & Send pricing correction remains in effect.

## Company workspace delivery configuration

The active company now has Invoicing Workstations and Delivery & Templates pages. The workstation entry points explain independent Sales Invoice, Credit Memo and Sales Order flows without opening financial entry. Company.Manage and current company access govern sender preferences, allowed copies, and email and PDF template configuration. Sender preferences accept no credentials and remain pending provider authorization. Validation does not resolve or connect to any provider.

Email templates support server-validated plaintext and allowlisted variables, fictional sample previews and a separately rate-limited development mailbox test with audit history. PDF layout settings support per-document defaults, a bounded inline PNG, fixed sample invoice fields, configurable layout, and browser previews. Saved template versions are append-only. Duplicate, default and restore actions remain company scoped. Migration `20261126072132_CompanyDeliveryConfiguration` adds three tables to the existing context.

The permanent requirements and planned module boundaries cover authorized live sending, provider secrets, issued PDF retention, external Sales Order sources and partial invoicing. These remain separate from this configuration milestone. No financial drafts, live provider connections, or credit use were added.

The migration was applied to isolated local development and test PostgreSQL databases, and the EF model has no pending changes. The .NET Release, TypeScript and Vite builds passed. All eight backend tests and all 21 Playwright tests passed across desktop, tablet and mobile. Tests covered company and role isolation, sender and template validation, stale edits, version restoration, fictional email previews, local test history and company switching. Refreshed Graphify.

## Phase 4 subscription, payment and Save & Send credit engine

Added the versioned PostgreSQL catalog for plans and credit packages, pinned orders and paid subscription terms, payment history, and one shared credit wallet per subscriber. The client can verify an account, complete a simulated checkout and proceed to company onboarding. The server provisions from signed, matched payment events. Paid renewals and top-ups allocate credits according to the pinned terms. Duplicate events are idempotent. Eligible refund simulations reverse unused credits.

The client workspace includes Subscription, Save & Send Credits and Billing History, with plan changes scheduled for confirmed renewal, renewal and top-up consent settings, filters, and CSV export. The separate local Vendor Super Admin workspace publishes new plan and package versions, reviews payment and wallet activity, and records audited positive credit adjustments.

The future document engine can reserve, release and consume credits within its commitment transaction. Sales Order Save requires subscription entitlement and consumes zero credits. Live payment providers, recurring collection, production vendor authentication, EMBM subscription tax invoices and the financial document commitment integration require their respective approvals or implementation phases.

Applied the additive commercial migration to the dedicated local development and test databases. EF reports no pending model changes. The .NET Release build and TypeScript/Vite build passed. All 12 PostgreSQL integration tests and all 24 Playwright tests passed. The browser suite exercised the homepage, signup, delayed confirmation, onboarding eligibility, duplicate top-up, CSV export, and payment confirmation across desktop, tablet and mobile. Rechecked the three billing browser tests after a table-spacing adjustment. A separate browser smoke test verified local vendor commercial access on desktop and mobile. Refreshed the Graphify source graph and report.



## Integration priorities and Universal API Connector Builder

The permanent specifications now prioritize MYOB Business, AccountRight Online, supported AccountRight Desktop, QuickBooks Desktop and QuickBooks Online, and retain AutoCount Accounting and AccountingSuite / 1C. They prioritize Shopee Philippines, Lazada Philippines and TikTok Shop Philippines for eligible authorized source orders. The approved Builder requirements cover safe import, reviewed and published connector versions, scoped connections and credentials, capability enforcement, declarative mapping, sandbox testing and separate Windows bridge adapters. Provider operations and target editions require official verification and authorization before activation. Connector implementation and marketplace publication remain assigned to Phases 7, 8, 12 and 13.

## Phase 5 company master data, tax and discounts

Added company-scoped customer and item records, groups, units and conversions, effective-dated prices, payment terms, currencies and authorized exchange rates, lightweight accounting dimensions, and typed custom field definitions. The portal supports search, filters, sorting, pagination, status changes and revision history. Customer and item spreadsheet workflows support CSV and XLSX templates, import validation and approval, error reports and authorized export.

The read-only financial service resolves company terms, uses exact decimal arithmetic, and returns separate sales classifications, VAT, discounts, withholding fields, and net due. It supports inclusive and exclusive VAT, commercial line and allocated document discounts, and Credit Memo preview direction. The Phase 6 document engine will use the returned versions and authoritative values for committed snapshots.

### Regulatory coverage

- The preview supports standard domestic VAT with the configured VAT registration, and separate non-VAT seller treatment. Supported exemptions are scoped to reviewed Section 109(R) publication conditions. The zero-rated preview covers the documented direct-export-of-goods scenario. [BIR RR 3-2024](https://bir-cdn.bir.gov.ph/BIR/pdf/RR%203-2024%20%28final%29.pdf) · [RA 11534](https://bir-cdn.bir.gov.ph/local/pdf/RMC%20No.%2089-2021%20RA%2011534.pdf) · [BIR RR 10-2025](https://bir-cdn.bir.gov.ph/BIR/pdf/RR%20No.%2010-2025%20%281%29.pdf)
- The verified senior citizen and PWD scenarios are limited to qualifying medicine for exclusive personal use with confirmed evidence, starting from the supported VATable or non-VAT treatment. The preview separates covered quantity, excludes VAT from the covered base and applies the applicable discount. Competing promotions require review. Solo-parent and athlete or coach references remain available for configuration review. [BIR RMC 71-2022 and interagency guidelines](https://bir-cdn.bir.gov.ph/local/pdf/RMC%20No.%2071-2022%20Annex%20A.pdf) · [RA 9994](https://lawphil.net/statutes/repacts/ra2010/ra_9994_2010.html) · [RA 10754](https://lawphil.net/statutes/repacts/ra2016/ra_10754_2016.html)
- The engine models creditable income withholding and withholding VAT separately. Production calculation for these components is disabled pending scenario-specific verification of payer, supplier, amounts and basis. BIR's separate CWT presentation requirement belongs in the Phase 6 invoice output. [BIR RR 24-2025](https://bir-cdn.bir.gov.ph/BIR/pdf/RR%20No.%2024-2025.pdf) · [BIR notice for RR 6-2026](https://bir-cdn.bir.gov.ph/BIR/pdf/PR114OCT1026.pdf)
- The source catalog identifies the supported preview date floor. A company records the independently configured effective dates and selects the verified scope it authorizes. The catalog is versioned in code and its references never automatically enable company rules.

### Phase 4 acceptance still outstanding

Automatic renewal and automatic top-up persist consent and configuration. Recurring collection, automated top-up charges, and production payment methods require an approved provider and authorized operational policies. Credit expiry and configurable rollover are implemented in the lot allocator and maintenance worker. Final commercial terms and production acceptance for expiration and rollover remain pending.

### Verification

Applied the additive master-data migration to isolated development and test PostgreSQL databases. EF reports no pending model changes. The .NET Release build, TypeScript validation and Vite production build passed. All 19 backend tests passed, including PostgreSQL master-data and tenant-isolation coverage, financial calculations and the Phase 4 regression tests. All 27 Playwright tests passed across desktop, tablet and mobile. The new browser flow verified customer entry, CSV import, Excel export, tax configuration and the calculation preview. The three master-data browser tests passed again after the final contrast adjustment. Chrome DevTools checks observed no browser or server errors in that flow. Refreshed Graphify and saved screenshots under `frontend/TestResults/phase-5`.


## Phase 6 electronic invoice engine and development delivery

### 6A document workflows

Added separate company workstations, registers and permanent viewers for Sales Invoices, Credit Memos and Sales Orders. Forms remain in memory. Direct invoices and invoices linked to eFiscal Sales Orders use the shared Phase 5 calculation service. The synthetic external-order adapter exercises authorized retrieval and preserves source identity and remaining quantities. Linked Credit Memos preserve the original buyer and fiscal terms and enforce quantity and value caps. Accounting work awaits an authorized connection. Sales Orders keep electronic delivery, regulator access and credits out of their lifecycle.

Commitment allocates an effective company or branch series and stores immutable fiscal rows, source allocations, the idempotency result, outbox work and the applicable debit in one PostgreSQL transaction. Save & Send costs one credit for each newly committed Sales Invoice or Credit Memo. Sales Order Save remains available at zero credit balance for entitled companies. The `20261126094118_CommittedDocumentsAndProcessing` migration adds database constraints and immutability guards.

### 6B PDF templates and original preservation

Sales Invoice and Credit Memo PDF layouts have independent saved versions, defaults and restore history. The editor supports a fictional server-rendered preview, line column order and widths, page and font settings, bounded company logo, financial summary, terms and footer. A document pins the content used at commitment. The renderer generates a watermarked synthetic document. The worker stores the original PDF and its SHA-256 hash. Authorized viewing, printing, download and resend reuse that preserved file.

### 6C local email and delivery

Company settings expose non-secret provider preferences, a rate-limited local sender test, local test history, and separate sender and provider status. Individual email templates use allowlisted invoice or Credit Memo variables with fictional previews. Durable processing records separate rendering and delivery states. The development adapter writes the pinned message and exact preserved PDF to a private mailbox with a stable per-job reference. Retrying or resending leaves the original charge unchanged.

Production regulated issuance, SMTP and OAuth sending, credential provisioning, official provider receipt handling and BIR connectivity remain gated to their verified provider and regulatory approvals. The current PDF layouts are synthetic. Philippine electronic invoice readiness requires the appropriate structured data and authorization, independently of PDF rendering. [BIR RMC No. 98-2026 digest](https://bir-cdn.bir.gov.ph/BIR/pdf/RMC%20No.%2098-2026%20Digest.pdf)

### 6D verification and remaining work


Applied the document migration to the development and test PostgreSQL databases. EF reports no pending model changes. The .NET Release build completed with zero warnings and errors. TypeScript and the Vite production build passed. All 26 PostgreSQL tests passed, covering earlier identity, billing and calculation behavior, concurrent commitments and quantity limits, numbering and rollback, unauthorized access, immutable records, original hashes, and recovery from simulated renderer and email failures. Inspected all four pages of the synthetic Sales Invoice and the Credit Memo with Poppler.

All 30 Playwright tests passed across desktop, tablet and mobile after restoring the Invoicing Workstations navigation entry. The new flow verifies zero-credit Sales Order Save, partial invoicing, direct issuance, linked Credit Memo commitment, PDF and email previews, original PDF download, delivery history and resend without a second charge. The company setup flow verifies sender testing and both email and PDF template types. Reviewed browser screenshots and Chrome DevTools diagnostics. Captures are under `frontend/TestResults/phase-6`. Refreshed and queried Graphify.

Production provider onboarding and verification, reviewed production invoice layouts, authorized structured reporting, and live accounting execution remain open. The local renderer keeps mandatory line columns visible. The current workspace uses linked Credit Memos for quantity returns and price adjustments. Corrections involving original statutory discounts or withholding are blocked for review. Additional order lifecycle controls and live connector synchronization history remain pending. The next connector implementation belongs to Phase 7’s registry, approved import and client connection boundary under the updated master requirements.


## Phase 7 EMBM eFiscal Connect

Added the PostgreSQL connector registry, marketplace, Universal API Connector Builder and company connection workspaces. Seeded the approved priority accounting and Philippine commerce listings plus two explicitly synthetic adapters. The Builder imports OpenAPI 3.x JSON and supported YAML, Swagger 2.0, Postman 2.x and eFiscal v1. It stores normalized review metadata, supports manual operations, validates the selected development adapter and separates approval from publication. Separate grants govern reading, editing and publication. Published versions stay immutable. Deprecation blocks new bindings. Disablement and retirement suspend existing bindings without changing history.

The development accounting connector provides company files, master-data lookups and searchable fictional Sales Orders. The development commerce connector provides authorized stores and an immutable, deduplicated source-order register. Company bindings pin the connector version and keep credentials scoped and protected. Company mapping revisions associate synthetic customer and item codes with active master records. Both adapters pass eligible source references into the existing transient invoice workstation and use existing calculations and commitment for issuance. Connector actions consume zero credits. Only successful new invoice or Credit Memo Save & Send consumes a credit.

The Windows bridge foundation stores pending scoped registration metadata, adapter versions and revocation information. A running agent, verified heartbeat transport and live connector execution are later work. The generic mapping runtime, synchronization, provider sandbox traffic and production credential exchange remain gated. Provider-specific editions, rights, eligible regions and commercial terms must be verified before any real connection is enabled.

Phase 6 still requires additional Sales Order lifecycle controls and reviewed Credit Memo adjustments for original statutory discounts or withholding. Production issuance, live email delivery and BIR transmission remain gated.

### Phase 7 verification


Applied `20261127003905_ConnectorRegistryAndCompanyConnections` and `20261127004608_ConnectorLifecycle` to the dedicated development and test PostgreSQL databases. EF reports no pending model changes. The .NET Release build completed with zero warnings and errors. TypeScript validation and the Vite production build passed. The development OpenAPI document exposes 28 Connector Builder and Connect paths. All 29 backend tests passed, including the Phase 6 financial regression suite, published version immutability, scoped authorization, source deduplication, bridge metadata revocation and zero-credit retrieval. Updated and queried Graphify.


The full Playwright run passed 32 of 33 tests and identified horizontal overflow in the mobile Builder. After constraining the wide tables to their own scroll regions, the complete Connector Builder, accounting connection and store-to-invoice workflow passed again on desktop, tablet and mobile. The three targeted runs and the full run together passed all 33 browser checks. Inspected final screenshots including mobile tables and checked Chrome DevTools for page and API errors. Captures are in `frontend/TestResults/phase-7`.


## Phase 8 Universal Field Mapping and accounting synchronization

### 8A Field and reference mapping

Added company-scoped inbound, outbound and response profiles for Sales Invoices, Credit Memos and Sales Orders. Profiles bind to a connection, connector version, operation and document type. The designer exposes searchable field metadata, validation and redacted previews. Typed declarative rules preserve exact committed financial values. Reference lookup decisions and vendor template copies are pinned in immutable revisions. The development field catalogue and references come from approved capability definitions and fixtures. Provider-specific metadata discovery remains gated.

### 8B Controlled execution and Vendor API Sandbox

Added reviewed operation policies, bounded request construction, sandbox authentication, schema checks, rate limits, error classification and sanitized test audit results. Approval binds an operation to its connector version and capability. The execution transport handles requests entirely in process with an isolated mock accounting store. Live provider traffic, approved production egress, provider credentials and operational Windows bridge access are deferred.

### 8C Accounting synchronization and external identity

Reused the transactional accounting outbox and added durable job claims, leases, pinned connector and mapping versions, attempts and readback confirmation. Each applicable company and branch configuration resolves one destination per document type. The mock accounting store creates durable records keyed to stable operation and destination identity. Ambiguous writes are verification-only. The worker preserves the original eFiscal record and number, tracks external identity separately and records material variance for review. Linked Sales Invoices and Credit Memos use confirmed same-destination parent identities. Inbound commerce refreshes preserve source identity and append status revisions, including refund and cancellation observations. Source amounts and adjustments are retained for review through the authorized financial workflow.

### 8D Monitoring and verification

Added company synchronization filters, attempt history, authorized retry and verification, external reference details in permanent document viewers, and aggregate Vendor statistics. Mock connector tests, mapping, retrieval, synchronization and retry use zero credits. The existing Sales Invoice and Credit Memo Save & Send debit rules continue to apply.

The .NET Release build completed with zero warnings and errors. TypeScript validation and the Vite production build passed. All 34 backend tests passed against isolated PostgreSQL, including new mapping, execution security, source refresh and synchronization tests. The complete pre-change Playwright baseline passed all 33 tests, including the Phase 7 mobile case. Graphify was refreshed.


Both `20261127010801_MappingExecutionAndAccountingSync` and `20261127012025_SourceStatusHistoryAndResponsePins` are applied to the development and test PostgreSQL databases. EF reports no pending model changes. The first complete Phase 8 browser run passed all 36 Playwright tests in 5.1 minutes, including the prior Phase 7 mobile overflow case and the new mapping-to-accounting flow on desktop, tablet and mobile. After tightening the pinned currency, tax and discount reference checks, the targeted Phase 8 browser test passed on all three layouts. It also exercised a custom header mapping with a redacted preview. The earlier Phase 7 Connector Builder test passed in a separate targeted mobile rerun. The full PostgreSQL suite passed again. Reviewed desktop, tablet and mobile screenshots and checked Chromium DevTools diagnostics. Captures are in `frontend/TestResults/phase-8`.

The next incomplete workflow is handing marketplace shipping and discounts into the invoice draft under approved financial rules. Provider-specific metadata and approved live provider transports remain open. Live issuance, live email, BIR transmission and operational Windows bridge functionality remain gated. Phase 6 statutory adjustment and Sales Order lifecycle limitations still apply. Phase 9 reconciliation remains pending.


## Official checkout continuation — 27 November 2026

Verified `D:\Projects\EMBM-eFiscal\EMBM-e-Fiscal` against `https://github.com/isaacGrey/EMBM-e-Fiscal.git`. The starting working tree was clean on main at e4e1ef004aeadc472e63d46d9825d03daf48ffc3 (Initial commit - EMBM e-Fiscal). Fetch confirmed zero commits ahead/behind origin/main. No commit or push was authorized or performed.

### Verified baseline and documentation gap

The transferred progress log ends at Phase 8. Its exact recorded incomplete increment is marketplace shipping/discount handoff under approved financial rules, with Phase 9 described as pending. The same repository already contains reconciliation coverage, evidence, endpoints, worker, screens and migration 20261127015051_ReconciliationCoverageAndEvidence. Their presence is not proof of full Phase 9 acceptance; the transferred checkout has no dedicated reconciliation acceptance tests or completed Phase 9 entry. Preserve this work. The owner's current instruction explicitly prioritizes Phase 10 and 10.1: BIR Regulatory Compliance and API-Ready Reporting Gateway.

Prior limitations remain: approved marketplace financial treatment, statutory Credit Memo adjustments, additional Sales Order lifecycle controls, operational Windows bridge, real provider transport, production payments/email/issuance and formally authorized government access. Do not infer completion from these local continuation checks.

### Phase 10 / 10.1 first preparation increment

Implemented company-scoped reporting preparation over committed Sales Invoices and Credit Memos. Internal embm-preparation-v1 evidence copies immutable fiscal snapshots and exact decimal strings and preserves its UTF-8 SHA-256 digest. The workspace lists eligible documents, preparation evidence and independently labeled local simulation. Sales Orders are excluded at both API and database boundaries. Reads require Reports.View and authorized company membership; preparation and simulation additionally require Company.Manage under the subscriber row lock. Read-only users cannot mutate.

Preparation is idempotent per document/schema and simulation is idempotent per preparation. Both records are protected against update/delete by PostgreSQL triggers. Simulation exists only in Development for synthetic subscribers and documents and confirms local evidence integrity only. Original invoice, PDF, delivery, accounting and regulator states remain unchanged. No reporting action changes the wallet. The government status remains NotSubmitted.

The owner reports that BIR's forthcoming API is unavailable. No government specification, authentication, payload, endpoint, acknowledgment or transmission transport was invented. BIR login, production issuance and live transmission remain disabled. The internal envelope is not an official BIR payload. Future transport and official mappings require verified specifications and authorization.

### Local environment and migration verification

Node 24.20.0, npm 11.19.0, .NET SDK 10.0.402, restored dotnet-ef 10.0.15, PostgreSQL 15.8 and Graphify 0.9.120 are available. npm ci completed with zero reported vulnerabilities. Existing private operator configuration outside the repository identifies the loopback PostgreSQL cluster on 15432 and separate efiscal_development/efiscal_test databases. No secrets were copied into source control. The original migration baseline was already applied. Applied additive migration 20261127053018_ReportingPreparationGateway to development and test without deleting existing data; EF reports no pending model changes. Docker CLI is installed but its Linux daemon is unavailable; the current local PostgreSQL/outbox runtime does not require it. RabbitMQ delivery is not activated by this milestone.

The API runs from this checkout at http://127.0.0.1:5108. Its health and Development OpenAPI contracts were verified. The frontend runs from this checkout at http://127.0.0.1:5174 because an unverified existing server occupies 5173. Browser tests use the fixed production preview on 4173. RDO fixture import was verified using an absolute path; README now resolves that path before dotnet run changes the working directory.

### Remaining Phase 10 / 10.1 work

This is the first preparation increment, not completed regulatory certification or full Phase 10 acceptance. Remaining internal work includes versioned company compliance review/authorization evidence, richer readiness validation with reviewed criteria, scoped preparation exports and operational review history. Official payload mapping, transport, delivery policy, government receipts and live testing remain blocked on actual BIR specifications and formal authorization. Nationwide/read-only regulator grants and their acceptance require their separately authorized phase. Continue from this preparation module while preserving the earlier recorded incomplete work.

### Verification results

The Release API build completed with zero warnings/errors and the frontend TypeScript/Vite production build passed. The final PostgreSQL API suite passed all 35 tests with zero skips. Reporting regression covers preparation and simulation replay, SHA-256 integrity, tenant isolation, authorized auditor reads with denied mutation, Sales Order exclusion, production simulation denial, absent transmission routes, immutable evidence, unchanged regulator state and zero additional wallet consumption. The existing connector test now asserts the already-implemented marketplace financial-review block and retains commitment coverage using the authorized accounting order; no financial guard was relaxed.

The initial local API test invocation omitted ConnectionStrings__Efiscal and therefore omitted optional document workers at host construction, causing worker timeouts. Re-running with both connection variables set to the isolated test database resolved them. README records this setup. Initial parallel browser checks hit shared IP/CSRF limits and one check encountered changing preview assets; security limits were retained and final browser verification runs sequentially against fixed assets. Reporting had already passed on desktop, tablet and mobile. The final full-browser result is recorded below. Screenshots are local under frontend/TestResults/phase-10 and Graphify outputs remain ignored under graphify-out.

Final browser verification passed all 36 Playwright tests in 5.4 minutes with one worker and zero skips, covering desktop, tablet and mobile. The reporting extension verifies preparation, local simulation, Sales Order exclusion, unchanged credit balance, no page/API errors and no horizontal page overflow. Inspected final reporting screenshots on all three layouts. The complete final API run passed all 35 tests in 2 minutes 4 seconds. Both development services remain running from the official checkout (frontend 5174, API 5108); the test-only preview on 4173 exited normally. Graphify was refreshed after structural changes: 3,395 nodes, 11,826 edges and 133 communities, with local AST extraction and no model API cost. git diff --check passes. main still points to e4e1ef0 with zero commits ahead/behind origin/main; all continuation changes remain uncommitted and unpushed.

## Phase 10.2 continuation

Checkpoint 0522cda preserved the previously verified reporting preparation and integrity simulation on GitHub main. The transferred source implements a development accounting read adapter, effective coverage and cutover exclusion, both reconciliation modes, missing-record findings in both directions, discrepancy comparison and persisted observations and review history. These are source findings. The transferred test suite has no dedicated historical reconciliation acceptance scenario. Only main was available locally and remotely after fetch.

The checkout contains reconciliation coverage and historical reference records. Full accounting migration, historical Sales Order handoff, Credit Memos against independent historical originals, and prior adjustment accounting have no verified end-to-end implementation here. Marketplace orders with shipping, discounts or refunds are deliberately rejected at invoice preview and commitment. No approved seller-funded discount mapping or marketplace settlement integration was verified.

The first Phase 10.2B increment exposes tenant-scoped taxpayer and branch readiness in the reporting workspace. It derives effective RDO context and evidence counts from existing company records and does not change the data model. Next, implement versioned authorization evidence and reviewer controls. Accreditation, regulatory requirement and schema registries, canonical invoice generation and download, dedicated BIR connector, reporting queue and outcomes, data portability and the demonstration workflow remain open.

Phase 10.2B readiness verification passed the .NET Release build with zero warnings or errors, TypeScript and Vite build, all 35 PostgreSQL API tests, and all 36 Playwright tests across desktop, tablet and mobile. EF found no pending migrations or model changes. Graphify was refreshed. The official local frontend and API are reachable on 5174 and 5108.

## Phase 10.3A authorization evidence

Added scoped taxpayer authorization records for six named authorization kinds and an Other category. Each record covers one branch and either Sales Invoices or Credit Memos. Evidence is versioned, and reviewer decisions append to history. Company owners and administrators submit. A separately assigned Regulatory Reviewer records evidence decisions, external documentation, suspension and revocation. An account owner assigns reviewers to selected companies. Manila-date eligibility excludes expired and inactive evidence and never enables production issuance or live transmission. The client workspace supports submission, history, review and SHA-256-checked attachment downloads. ESP accreditation belongs to the separate provider workspace.

Additive migration 20261127061232 applied to development and test. EF confirmed no pending model changes. The Release API and TypeScript/Vite builds passed. All 36 PostgreSQL API tests passed. All three targeted Playwright workflows passed on desktop, tablet and mobile, using Edge CDP and the local test runner. The browser tests exercise submission, history, download, and credit preservation. Independent review, expiry and revocation are verified by the PostgreSQL API test. The complete browser suite is reserved for Phase 10.3 acceptance. Graphify refreshed. RTK, Context7, Playwright MCP, Chrome DevTools MCP and shadcn MCP were unavailable in this session. The local Playwright runner, CDP and shared UI components were used instead. The Docker daemon is unavailable. The frontend and API are healthy at ports 5174 and 5108.

Next is Phase 10.3B, provider accreditation and readiness evidence, versioned regulatory requirements, and material change review. Canonical invoices and schema management follow. Production evidence malware scanning and verified official applicability policy remain open. Phase 9 recovery gaps remain as recorded above.

## Phase 10.3B provider accreditation

Added the Development vendor Regulatory Compliance workspace with versioned ESP application records, a 15-topic internal readiness checklist, a BIR source requirements register, and material change assessments. Scoped grants protect private, SHA-256-checked evidence files. The workspace identifies the system presentation as project-owner-reported. An outside decision can be recorded with documentary evidence and an application reference. No status establishes official accreditation or runtime eligibility.

The additive 20261127062039 migration applied to development and test. EF found no pending model changes. Both builds passed. The targeted PostgreSQL accreditation test passed. All three targeted Playwright workflows passed on desktop, tablet and mobile after correcting a browser pattern validation error. Graphify refreshed. Next is Phase 10.3C canonical invoice generation and commitment integration.

## Phase 10.3C canonical invoices

Save & Send now stores internal canonical JSON for committed Sales Invoices and Credit Memos in the same PostgreSQL transaction. Sales Orders stay excluded. The envelope pins financial values, parties, document relationships, line rule evidence and documented authorization references effective at both commitment and the document date. SHA-256 covers the exact canonical attachment and its fiscal snapshot. Legacy generation identifies uncaptured information and never fills it from current master data. Retrieval and retries add no credit use.

Release build, four targeted PostgreSQL tests and three targeted browser workflows on desktop, tablet and mobile passed. The tests cover exact amounts, original invoice links, historical buyer and permit snapshots, deterministic bytes, scoped downloads, reporting separation and wallet rules. The first test run exposed a fixture RDO effective after its fixed document date. The test now uses a document date covered by the fixture. No migration was required and EF found no pending model changes. Graphify refreshed. Next is Phase 10.3D schema registry, validation and viewer.

## Phase 10.3D schema and document interfaces

Added distinct internal canonical and Development simulation schema versions with stored content, checksums and history. The vendor registry shows the reserved official categories as disabled. The Sales Invoice and Credit Memo viewer can show structured data and JSON, download the exact committed bytes, request integrity verification, and show internal validation separately from missing regulatory evidence. The customer portal groups the existing taxpayer, branch, authorization and reporting pages under BIR Compliance. An invited, company-scoped Regulatory Reviewer can review evidence from the customer workspace.

The vendor workspace has provider accreditation, readiness, requirements, change review and schema functions. A scoped vendor-side workflow for tenant taxpayer verification and branch and authorization review is still open. Tenant review remains delegated through company grants. Production evidence malware scanning and official applicability policy remain open. Legacy generation reports absent historical inputs and no historical data is reconstructed. Keep Phase 9 recovery work as recorded above. Phase 10.4 integration depends on verified official specifications and formal authorization.

## Phase 10.3E verification

The .NET Release build passed with zero warnings and errors. TypeScript and Vite passed. All 38 PostgreSQL API tests passed with no skips in 2 minutes 11 seconds. All 36 Playwright tests passed in 4.5 minutes with no skips across desktop, tablet and mobile. The browser run covers invited reviewer access, evidence submission and download, provider workspace, material changes, schema visibility, structured Sales Invoice and Credit Memo views, internal validation and integrity checks. Existing financial, wallet, reporting, accounting and tenant isolation regressions passed. Dedicated Phase 9 historical reconciliation acceptance remains unverified.

Three additive migrations applied to local development and test. EF found no pending migrations or model changes. Graphify refreshed to 3,625 nodes, 12,540 edges and 132 communities. The frontend and API are healthy on ports 5174 and 5108. Phase 10.3 development regression passed for the shipped scope. The open vendor-side tenant review, official regulatory dependencies and evidence scanning limits above remain outside that verified scope.

## Codex Cloud onboarding

Prepared the official checkout on Debian 13 with .NET SDK 10.0.404, EF CLI 10.0.15, Node 24.22.3, npm 11.19.1, and PostgreSQL 17.12. The API and Vite proxy returned the development health and database-backed catalog. Both isolated PostgreSQL databases have all 14 migrations, and EF found no pending model changes. The Release build, TypeScript and Vite build, and all 38 backend tests passed.

Graphify 0.9.120 generated and queried a local code graph. RTK 1.2.1 ran direct Git commands and preserved the native exit status. The standard Caveman skill is local to the cloud checkout. Use native Git, Playwright 1.65.1, Chromium 156 and CDP for this workflow. The cloud task exposed no Context7, Playwright, Chrome DevTools or shadcn MCP tools. GitHub fetch through the configured origin worked.

All 36 Playwright cases passed with zero skips across desktop, tablet and mobile, including the vendor scenarios using a synthetic account. The pricing smoke check found no browser console errors. The saved refresh reused unchanged npm dependencies and up-to-date NuGet restore outputs. PostgreSQL, the API and Vite restarted successfully, and the database-backed catalog remained available. The environment draft contains the Linux install and startup instructions and is ready for publication review. This checkpoint covers onboarding.

## Phase 9A and 9B recovery checkpoint

The official Git remote exposed only main. Reused the existing coverage, independent development accounting readback, reconciliation worker, and append-only evidence. Dedicated PostgreSQL tests passed for inclusive coverage dates, adoption defaults, optional end dates, both modes, issuance exclusions, historical counts, and prior findings retained after a coverage change. Independent readback tests passed for exact match, VAT, discount, quantity and total variances, missing and duplicate records, partial evidence, incomplete retrieval, unavailable connections, immutable snapshots, freshness, and resolution after successful verification. The tested reconciliation calls consumed zero credits and created no additional accounting postings.

The overview excludes stale results from fresh conclusive outcomes. Batch rate-limit retries retain the completed cursor and resume at the failed document. Discovery no longer resolves a missing-record finding on an identity link alone. Dedicated worker recovery acceptance and the remaining migration, historical references, marketplace, and browser workflows still require verification.

## Phase 9C–9E recovery checkpoint

Added explicit accounting destination windows with inclusive business dates, overlap rejection, authorized closure of the prior open window, and scoped mapping selection. A committed synchronization pin keeps its original destination. Historical Sales Order handoff retains the external company, source account and line quantities. A PostgreSQL test verified both sides of the cutover and partial historical order quantities.

Historical Credit Memos now support a verified development accounting ledger with one original PHP VATable line and complete prior adjustment evidence. The API re-reads the scoped original at preview and commitment, deducts external and prior local credits, and reuses the locked document commitment and credit path. Tests covered partial return and amount adjustment, excessive and concurrent commitment rejection, incomplete history, and accounting identity. Live provider consistency, statutory discounts, withholding and complex currency treatment remain gated.

The versioned commerce source mapping supports the approved synthetic seller-funded discount and distinct VATable shipping service. Marketplace fees and settlement remain frozen as source evidence. PostgreSQL verified PHP 582.40 invoice revenue, PHP 562.40 settlement, source and mapping pins, the one-credit charge, duplicate prevention and blocked refund treatment. The destination, credit reference and marketplace mapping migrations are additive.

### Recovery classification

- Present and previously verified: committed-document immutability, credit accounting, scoped outbound identities, source retrieval and original PDFs. These remain part of regression acceptance.
- Present and previously unverified as Phase 9 workflows: coverage configuration and history, independent development accounting comparison, jobs, discrepancy review, reports, and document viewer integration. Dedicated PostgreSQL checks and a cross-device browser scenario exercise these paths.
- Partial before recovery: stale verification metrics, rate-limited batch progress, resolution after fresh evidence, accounting migration, and historical Sales Order provenance. The recovery adds the missing controls while retaining prior evidence.
- Missing before recovery: approved accounting destination windows, the complete-evidence development historical Credit Memo flow, and the versioned seller-discount and shipping mapping. The recovery adds these supported paths and blocks unsupported terms before commitment.
- Externally blocked: live accounting and marketplace providers, authoritative financial treatments for unsupported source components, and safe shared consistency for mutable historical adjustment ledgers. The verified development fixtures do not authorize production posting, issuance or BIR transmission.

The Release build and complete PostgreSQL suite passed all 44 tests, including six dedicated Phase 9 acceptance tests. The additive migrations are applied to both development and test databases. Both hold 17 applied migrations and EF reports no pending model changes. The durable batch test verified scheduled and post-sync runs, rate-limit cursor preservation, expired-lease recovery, and zero extra credit use. The browser regression is running with the coverage scenario waiting for the specific newly activated revision.

## Phase 9F development acceptance

Phase 9, 9.1 and 9.2 passed the supported development acceptance. The complete PostgreSQL suite passed 44 tests and the complete Playwright suite passed 39 cases across desktop, tablet and mobile, with zero skips. The browser coverage includes both reconciliation modes, historical exclusions and references, cutover administration, historical Credit Memo and marketplace invoice issuance, comparison and resolution, exports, and unauthorized access. The .NET Release, TypeScript and Vite builds passed. The suite also exercised the existing Phase 10 regulatory workflows. Graphify refreshed locally to 3,678 nodes and 12,962 edges.

The development and test databases each have 17 applied migrations, including the three additive Phase 9 migrations, with no pending EF model changes. Production connectivity, unsupported marketplace treatments, and historical adjustment scenarios without complete provider evidence or safe consistency remain gated.

## Phase 10A vendor review checkpoint

Added opt-in review cases tied to a single company authorization and branch. Vendor case management grants can enroll and assign independent reviewers without exposing evidence to the manager. Expiring assignments and append-only revocations govern read and write access. Clients submit replacement evidence through the existing versioned history. Internal vendor decisions cannot document external authorization or enable runtime eligibility. Evidence downloads check scope, scan state and SHA-256 and record an audit event. Scanning is a labeled synthetic development fixture. Production scanning remains unavailable and file retrieval fails closed.

Two focused PostgreSQL authorization tests passed. The new test covered scoped assignment, quarantine, clarification and replacement evidence, internal approval boundaries and expired or revoked access. TypeScript validation passed. Source retrieval from the BIR CDN returned HTTP 403 for the three previously cited publications. Official applicability stays under review pending verification.

## Phase 10B regulatory connector checkpoint

Added the separate development BIR API Configuration workspace and immutable configuration, lifecycle and test history. It accepts bounded OpenAPI and declarative synthetic connector imports, with a reserved simulator origin and an exact method and path allowlist. Official records can hold pending documentation metadata. The implementation registers no network transport and accepts no authentication credentials. Independent users validate and activate synthetic versions. Test payloads use an internal versioned envelope and simulated responses never establish government acknowledgment.

The dedicated PostgreSQL connector test passed, covering unsafe reference and origin rejection, executable metadata rejection, YAML import, authorization separation, immutable versions and official activation denial. TypeScript validation passed.

## Phase 10C durable reporting checkpoint

Added explicitly selected, company-scoped preparation and development simulation jobs. Each simulated operation pins the canonical hash, schema, mapping and synthetic connector version. PostgreSQL claims and leases recover interrupted work and retain immutable attempt hashes. Safe retries, delayed acknowledgment, partial batch outcomes and status-only verification are supported. Official transmission, certification, and automatic historical submission remain unavailable. Existing synchronous preparation and integrity simulation remain compatible.

A PostgreSQL end-to-end worker test passed. It exercised preparation, duplicate operation replay, an uncertain outcome verified without resubmission, delayed acknowledgment, rate-limit retry after an expired lease, and partial batch results. It verified unchanged reporting credits and fictional acknowledgments. TypeScript validation passed.

## Phase 10D–10F governance continuation

Fast-forwarded the existing work branch to `a0cc483` after preserving the overlapping Phase 9 edits in Git stash `bf32b34`. Used separate development and test PostgreSQL databases for the new migration history. The 10A–10C baseline Release build and four focused reporting and accreditation tests passed.

Existing taxpayer document, canonical data, PDF and reporting reads stay company-scoped after commercial cancellation. New commitment retains the commercial gate. Added bounded taxpayer ZIP export with a manifest and file integrity checks, immutable export history, download auditing, retention policy revisions, and scoped legal holds with owner-only release. Dedicated PostgreSQL tests passed archive and per-file checksum checks, cross-company and cross-tenant download rejection, post-cancellation access, zero extra credits and hold release authorization.

Added incident revisions, synthetic manual invoice references, fictional Manila deadline preview and a private infrastructure evidence register. The provider billing view derives confirmed charges and refunds from the existing commercial ledger. Provider tax values and issued invoice references require verified authorization. The client shows preparation counts and separate governance navigation. The vendor connector shows aggregate queue, incident, hold and export counts without taxpayer identifiers.

Production retention and recovery rules, provider tax treatment, official API and certification, infrastructure approval and applicable jurisdiction-specific obligations still require verified evidence. Retrieval of the cited BIR digest was blocked by the cloud egress policy. No authoritative filing or recovery dates were inferred.

## Phase 10G presentation verification

Added [the development demonstration guide](docs/BIR_DEMONSTRATION.md) with repeatable fictional fixture setup and a simulator specification. A Chromium rehearsal imported that specification, opened its request and response schemas, used three independent synthetic operators for creation, review and activation, and displayed fictional acknowledgment and rejection while the government state remained `NotSubmitted`. The test connector was disabled at the end. The application and worker tests use separate synthetic accounts for customer, accounting and retry coverage. The complete 34-step presentation across both customer and provider systems still needs a single continuous rehearsal.

The provider billing foundation exposes subscription, renewal and credit purchases when present in confirmed checkout history. Provider taxpayer identification, approved service charges, verified tax and discount inputs and legal issuance are open. The next internal verification is the continuous presentation with one curated set of connected fictional records. Official API contracts, production scanning, infrastructure approval and formal government authorization remain external dependencies.

Release build passed with zero warnings and errors. TypeScript and Vite build passed. Both isolated PostgreSQL databases have all 22 migrations applied, including the two additive governance migrations. EF found no pending migrations or model changes. The complete PostgreSQL backend suite passed 52 of 52 tests with zero skips. The complete Chromium suite passed 39 of 39 cases with zero skips, 13 each on desktop, tablet and mobile. The browser regression covered the archive download, vendor governance counters, and the Phase 9 historical invoice, marketplace and reconciliation workflows. Screenshot review caught a wrapping download button on tablet. The corrected button passed the full rerun on all three layouts.

Implementation checkpoint `13e0f2e` was pushed and verified on `main`. The shipped Phase 10 development workflows passed regression. Full Phase 10 acceptance remains open pending the continuous presentation rehearsal and completion of provider billing evidence. Live transmission and formal production regulatory acceptance remain gated. The Phase 11 contract is documented for future use and has no runtime endpoints.

## Transaction workstation and development access management

Reviewed reference pages 3–5 against the current models and renderer. The source shows rounded subtraction of PHP 4,910.71 less PHP 245.54 yielding PHP 4,665.17, and a high-precision equivalent rounding to PHP 4,665.18 at the end. The printed gross and net-of-VAT fields differ from the source transaction amounts. The reference repeats the discount selection, leaves the ID number blank, and does not establish statutory applicability. No source customer data, branding, authorization numbers, QR data or template artwork was imported.

- Existing and verified by the project regressions: ordinary VAT-inclusive and VAT-exclusive calculations, scoped exempt and zero-rated cases, effective rule selection, discounts and allocation, exchange-rate pinning, credit and zero-credit actions, immutable invoice and correction records, development delivery, mock accounting and independent reconciliation.
- Enhanced: original client palette, collapsible navigation, compact shared transaction and master-data forms, searchable line selection, row insertion, authoritative totals and line inspection, responsive PDF preview, and exact unit-price formatting pinned for newly committed PDFs. One engine still serves both preview and commitment.
- Development administration: a separately permissioned directory for fixture identities, existing non-owner team role and company reassignment, session revocation, account suspension or restoration, an audit view and inspection of the protected platform rule catalog.
- Still incomplete: centralized provisioning, custom role definitions, module and action overrides, independent branch assignments, expiring general grants and production operator enrollment. BIR identity and RDO administration require an authorized identity flow. Financial rule publication and review, general statutory eligibility, supported withholding applicability and official reporting schemas require verified inputs before implementation. Existing tenant administration and regulatory gates continue to apply. The Cloud egress proxy denied retrieval of the cited BIR and statute sources during this checkpoint.

The final Release build passed with zero warnings and errors. TypeScript and Vite production builds passed. EF found no model changes, and the development and test databases ran to the current migration head. The enhancements required no new migration. All 55 backend tests passed on the final build, including mixed tax classes, the arithmetic fixture, high-precision preview and canonical parity, and access boundary tests. The complete Chromium run passed 38 cases. The desktop connector workflow initially could not reach the marketplace because the editor hid the sidebar. The separate desktop rerun passed after restoring navigation visibility by default, so all 39 cases passed across the two runs.

Chromium verified keyboard focus, inserted rows, authoritative totals and no page overflow at desktop, laptop, tablet and mobile widths. PDF text extraction verified the same PHP 358.53 total and the exact six-decimal unit price. Visual review covered the worksheet, PDF, linked Credit Memo, Sales Order, committed record, customer, item, tax and discount forms, and development access panels. The restarted Cloud demo passed a rule catalog read and a browser reassignment of a synthetic non-owner account. The original role was restored. Implementation commit `e740900` was pushed to and verified on GitHub `main`.

## Client navigation and transaction entry usability

Grouped supporting client pages under Accounting, Integrations, Compliance, Billing, and Settings. The registers stay visible on desktop. Mobile navigation starts collapsed and closes after opening a page. Added a company-scoped New transaction screen with one choice for each document type and its credit cost. The three editors prioritize standard fields and lines, put optional overrides in disclosures, and use a single review panel for authoritative totals, previews, and the final action. Existing document URLs and server commitment rules continue to apply.

TypeScript and Vite passed. Chromium verified the demo flow at desktop, tablet, and mobile widths, including keyboard movement, two-line totals, cancelling confirmation, and recalculation after an edit. Nine targeted browser cases passed across desktop and mobile, including a desktop rerun after ensuring authorization review waits for its history to load. The cases covered provisioning, billing, documents, connectors, accounting sync, master data, and Phase 9 reconciliation. The Cloud demo passed its health check.

## AccountingSuite discount mapping preparation

Added an opt-in protected outbound Sales Invoice line discount rate sourced from the pinned commercial percentage rule. When a discounted line cannot be represented faithfully by one rate, the selected mapping stops for review. The OData option still depends on edition-specific Sales Invoice metadata and authorized sandbox create, post, and readback checks. Cloud egress blocked the BIR portal and provider reference requests.

## Shared company selector and transaction grid

Moved the Company File and workspace Branch selectors to the sidebar. The current company carries across client modules, and the transaction editor identifies its posting branch as Document branch. A company or workspace branch switch asks before discarding unsaved transaction input.

Sales Invoice and Sales Order entry show item, quantity, rate, discount, tax, and amount in aligned columns on wide screens, with labelled fields stacked on mobile. Credit Memos use a compact layout for the lines being credited. Add line focuses the new item field. Calculate totals displays authoritative line and document amounts, and edits clear the review for recalculation.

TypeScript and Vite passed. Desktop and mobile Chromium smoke checks confirmed a single sidebar company control, company selection across navigation, keyboard focus on a new line, server-calculated amounts, and cancellation of the final confirmation. Four desktop and mobile browser regression cases passed, covering company and branch switching, Sales Order commitment, invoice delivery, Credit Memos, and the inline percentage discount calculation. The desktop historical and marketplace issuance regression also passed.

## Local AccountingSuite assessment and invoice review

The transaction grid shows calculated discount and VAT under the selectors for each line. Team settings explain individual logins and company assignments, and the AccountingSuite marketplace detail identifies the company-scoped infobase and mapping. The Windows metadata collector reads metadata only and exports a schema inventory for adapter review. The [local setup guide](docs/ACCOUNTINGSUITE_LOCAL_SETUP.md) explains separate AccountingSuite infobases alongside the current shared, company-scoped eFiscal PostgreSQL database.

TypeScript and Vite passed. Four desktop and mobile Playwright cases passed, along with a browser smoke check of the AccountingSuite detail, applied VAT, and review invalidation. A synthetic HTTP service verified metadata-only access, authentication challenge, redirect refusal, DTD rejection, and EDMX v3-style associations and v4 types. The local Windows infobase and actual AccountingSuite metadata are unavailable from Cloud. The next checkpoint is to inspect the edition and metadata and verify Sales Invoice creation, posting, discount scale, and readback in an authorized test infobase before implementing the live adapter.

## AccountingSuite Sales Invoice metadata verified

The user-supplied InfoBase33 metadata declares a Sales Invoice resource, per-line discount percentage, amount and type, and a Sales Invoice Post operation. Recorded the observed mapping and added a read-only invoice check for the Windows host. The check exports only the selected invoice's posted status and financial fields. PowerShell 7 fixture tests passed for standard and legacy OData collection responses, duplicate invoice handling, and redirect refusal. Live creation, posting, percentage scale, reference lookup, and company-scoped access remain to be verified in an authorized test infobase.

## AccountingSuite draft API and local posting checkpoint

Added a Development-only company contract and committed Sales Invoice preview for the AccountingSuite draft format. The preview protects committed tax and discount amounts, identifies unresolved accounting master references and links to the existing structured fiscal record. The [AccountingSuite setup guide](docs/ACCOUNTINGSUITE_LOCAL_SETUP.md#fiscal-and-accounting-field-coverage) records the regulatory field crosswalk and the unverified credit memo, order and additional tax mappings.

An authenticated local test created a synthetic Sales Invoice over OData and re-read the 5% line discount, PHP 5.00 discount, PHP 11.40 VAT and PHP 106.40 total. The provider's Post operation failed in `CommonUseACS` before writing. Readback confirmed the record remained unposted. The next live checkpoint is to resolve that provider error, verify posting and uncertain-write recovery, and use the authorized Windows transport before enabling automated synchronization.

Nine targeted tests passed, including an authenticated PostgreSQL preview, a cross-tenant denial and unchanged credit balance. Playwright in Edge verified both OpenAPI routes and their unauthenticated responses.

## AccountingSuite outbound document ownership

The Development handoff exposes committed eFiscal Sales Orders, Sales Invoices and Credit Memos alongside their original accounting jobs, including source document and line allocations and Credit Memo reversal direction. The committed document viewer marks records read-only. AccountingSuite transfer remains gated on verified provider mappings, posting, Windows bridge transport and destination-side restrictions against editing, unposting and deletion.

Nine targeted PostgreSQL and API tests passed. The Edge workflow verified that a saved order, its issued invoice and the linked Credit Memo open read-only, with the expected credit consumption and the original invoice delivery.

## Client navigation and AccountingSuite API access

Kept the transaction registers visible, grouped occasional tools in sidebar disclosures and consolidated store and accounting connections into a filterable list. Menu visibility uses the client's workspace grants. Existing bookmarks and routes remain available under their respective permissions.

Opened the read-only AccountingSuite contract, invoice preview and document handoff to authorized client companies in all environments. The API preserves tenant, company, document-type and fixture isolation, excludes arbitrary custom payloads and uses private, no-store caching. Live AccountingSuite transfer still requires the approved Windows bridge, posting verification and a destination edit lock.

Ten targeted API and PostgreSQL tests passed, including production-mode access for two tenants and denial across tenant, company, fixture and role boundaries. Three Edge Playwright cases passed across desktop and mobile, covering the invoice workflow, sidebar disclosures and the consolidated connections filter.

## AccountingSuite marketplace and subscriber registration

Published the next review-only AccountingSuite listing version in the eFiscal catalog with plan eligibility and client setup instructions. PostgreSQL limits pending or active AccountingSuite bridge registrations to one per subscriber and one per public-key fingerprint. Only the owner of an eligible subscriber can enroll or revoke that registration, with company-scoped access and strict registration input. Registration remains a Development workflow. Direct purchase and live database activation await verified billing, approved commercial terms, authenticated Windows transport and provider acceptance.

Reviewed the upgrade SQL and applied the migration to isolated PostgreSQL databases. Eleven targeted API and PostgreSQL tests and two Edge Playwright cases passed, covering the marketplace guide, plan eligibility, duplicate registrations, cross-company revocation denial and rejection of database URL fields.

## Branding, platform monitoring and company regulator access

- Applied EMBM EFiscal powered by AccountingSuite to the public site, authentication, portals, metadata and synthetic identity mail. Shared blue and neutral tokens replace the former client palette. Committed PDFs and taxpayer branding stay pinned to their original versions.
- Added database-backed platform overview, subscriber and company directories, credit and integration-health rollups, and a limited security event register. Platform commercial writes require a separate grant. Platform access administration handles fictional vendor and regulator identities. Company team role and company assignment changes are performed through the client workspace.
- Added Companies → BIR Access for fictional identity provisioning, company and taxpayer grants, optional branch and RDO narrowing, an auditable authorization reference, dates, read categories, export permissions and revocation. The isolated read-only portal exposes scoped taxpayer, branch, document, tax, structured invoice, reconciliation, reporting and document audit records. The migration adds composite scope keys plus grant and read-audit integrity triggers.
- Added a company-owned BIR settings page that selects preparation alone or an approved active local simulator version. Existing connections, mapping, financial calculations, commitment, source retrieval and separate accounting reconciliation still use their established services. Accounting, e-commerce and BIR connections are grouped under Integrations. Client authorization, Sales, subscription and company settings links remain scoped to the selected workspace.
- Development scope is partially accepted. Dedicated per-company Client Super Admin delegation, custom roles, company-scoped membership suspension, a unified company profile and transaction preferences editor, signed authorization evidence attached directly to a regulator assignment, and per-resource accounting source ownership still need implementation. The existing subscriber owner remains the management authority for team assignments. New production provider access requires approved company and edition metadata, verified sandbox write and readback, authorized bridge transport and production credentials. Official BIR access requires formal enrollment, approved endpoints and schemas, authentication specifications and verified acknowledgment formats. All government access and transmission remain gated outside synthetic Development exercises.

Release .NET build and TypeScript/Vite production build passed. The new migration applied on an empty PostgreSQL database and as an upgrade from the preceding AccountingSuite migration. EF found no pending model changes. The reused PostgreSQL test database contained an older physical schema and inconsistent migration history. All 67 backend tests passed without skips using an isolated schema within the dedicated test database. The complete Chromium run passed all 42 tests across desktop, tablet and mobile. It verified fictional company assignment, scoped taxpayer retrieval and revocation on each viewport, along with checkout, credit use, invoice delivery, accounting synchronization, historical reconciliation and marketplace source issuance. The code-only Graphify graph was refreshed in the Cloud workspace.

## Vendor-led company onboarding and Philippine setup

Company creation moved to Vendor → Companies. An authorized vendor finds an active subscriber by the verified owner's email. The API requires the onboarding grant, enforces verified ownership and subscribed allowance, and records the company, taxpayer and first branch atomically. Clients select assigned companies and manage authorized settings. Registration evidence remains available through company taxpayer settings.

Master Data groups Philippine fiscal setup into Tax Groups, Discount Groups and Withholding Tax. VAT presets cover 12% inclusive and exclusive pricing and the non-VAT seller configuration. Existing senior citizen and PWD medicine presets retain company authorization and sale eligibility checks. Withholding references cover typical qualifying top withholding agent payments, with transaction calculation and special categories awaiting a separate reviewed eligibility workflow.

Release API and frontend builds passed. The PostgreSQL regression suite passed all 67 tests on the initial implementation. Three targeted API tests passed on the final implementation, including client and ungranted vendor denial. Six Edge cases passed across desktop and mobile for company setup, company selection, subscription and fiscal configuration. The code-only Graphify graph was refreshed. Production onboarding depends on the existing vendor MFA and verified RDO setup.

## Standalone entry and shared fiscal PDF

The entry screens group the transaction header, line grid, settings and review totals. Tax, discount and withholding setup opens separately from an unsaved transaction. A Sales Order line brings its unit price, tax group and commercial line discount selections into a linked invoice. The server revalidates the current tax and discount rules and remaining quantities at invoice commitment. The Credit Memo uses the original invoice values, and committed records show links to related documents.

New invoices and credit memos pin a shared PDF populated from the committed record. Company PDF creation, updates, duplication, restoration and selection are blocked. Historic pins and original files are retained. Sales Invoices follow the boxed RMC 77-2024 Annex layout with the seller header, transaction details, sold-to box, four-column item table, side-by-side sales and settlement totals where applicable, and authorization footer. The layout displays creditable withholding separately per the BIR guidance on RR 6-2026. The renderer leaves authorization and beneficiary fields blank when the snapshot has no reviewed values. B6 is a payment receipt and is outside this invoice layout. The next regulatory checkpoint is to validate taxpayer-specific authorizations, applicable footer information and statutory evidence fields before production issuance.

Release API and frontend builds, targeted PostgreSQL authorization and document tests, and code-only Graphify extraction passed. The standalone transaction and fiscal setup passed on desktop and mobile. Sample and issued fixture PDFs were visually inspected after rendering and checked for the seller, buyer, document and source references, fiscal amounts and withholding line.

## Automatic numbering setup

The company administrator can publish a company-wide or branch-specific series with an effective date, prefix, digit count and starting sequence. Setup shows a live number example and each saved revision's formatted sequence. The transaction shortcut carries the document type, branch and date into a separate tab. After publishing, the operator can recheck numbering without losing the entry. The server assigns the final number at commitment using the existing serialized sequence and revision rules.

The frontend build and code-only Graphify refresh passed. Desktop and mobile Edge verified publishing all three series, recovering an unsaved Sales Order after numbering setup, and issuing both the first and second invoice numbers. No database migration was required.

## Vendor handoff and client company setup

Vendor administrators with the onboarding grant can provision a company for an eligible subscriber and invite a Company Administrator for that file. The invitation reserves a user seat and acceptance rechecks the vendor grant, subscriber, and company scope. The purchasing account retains ownership. After sign-in, Company Setup brings together company details and logo, taxpayer registration and branches, sender settings and testing, automatic numbering, customer recipient and tax settings, optional accounting and e-commerce connections, and applicable regulatory authorization evidence. The BIR evidence page uses Permit to Issue Electronic Invoice for PTI.

The company administrator can upload a PNG logo. Newly committed Sales Invoices and Credit Memos pin the logo alongside the shared PDF layout. The invoice review shows the selected customer recipient and relevant readiness checks. The sender form validates and stores non-secret SMTP preferences. Local sender and template tests use synthetic data through the Development mailbox. Live client invitations and SMTP verification, testing and delivery still need approved mail transport, scoped credentials and sender authorization.

The Release API and production frontend builds passed. Applied both migrations to the development database, reviewed the upgrade SQL, and verified EF reports no pending model changes. All 68 API tests passed against an isolated PostgreSQL test schema. Four Playwright cases passed on desktop and mobile, including vendor invitation, first sign-in, company branding, local sender testing, and linked sales entry and delivery. Inspected all four pages of the branded synthetic invoice. The code-only Graphify graph was refreshed.

## Company team access

Users & Access lists members of the selected company. The Account Owner can suspend or restore an assigned member. A Company Administrator can perform those actions for eligible roles in an assigned company. Suspension applies to one company, clears matching session selections and preserves the member's other assignments. The API rechecks scope and status for invitation acceptance, document commitment and reconciliation, and records the company and member in the audit. Suspending, removing or demoting the last active Company Administrator returns a conflict until another administrator is assigned.

Independent per-company role assignment and custom roles remain open. Live provider credentials and official authorization remain external dependencies.

All 69 API tests and two desktop and mobile Playwright cases passed. The development database migration applied and EF reported no pending model changes. Refreshed the code-only Graphify graph.

## Development regulator assignment evidence

Authorized vendor operators can attach a fictional signed authorization PDF to a company regulator assignment. The API stores one immutable, company-scoped attachment with its SHA-256 in the grant transaction. The vendor can download it from assignment history after integrity and scope checks, including after revocation. The Development fixture validates file format and integrity. Formal document and signature verification still require external authorization and approved tooling.

The migration applied in Development and EF reported no pending model changes. Three targeted PostgreSQL API tests and two desktop and mobile Playwright cases passed, covering PDF upload, download permissions, company scope and revocation. The frontend production build and code-only Graphify refresh passed.

## RDO-scoped vendor BIR assignments

Vendor Companies → BIR Access displays registered RDOs for the company and its branches. New read-only assignments pin the RDO applicable on the grant's start date in Manila. Company-level access covers this taxpayer's branches within that RDO. Records and exports resolve the effective district by company, branch and business date. Regulator sign-in can narrow the company list by an assigned RDO. Grants without a recorded RDO require reissuance by the vendor. Official BIR sign-in and transmission remain gated.

The Release and frontend production builds passed. Three targeted PostgreSQL API tests and two desktop and mobile browser cases passed. The tests covered another RDO in the same company, another company, scoped export, the requested district filter at sign-in, and revocation. Refreshed the code-only Graphify graph. No migration was needed for mandatory RDO filtering.

## Vendor to client transaction handoff

The vendor's invitation selects the company returned by the creation API. After accepting the invitation, the assigned Company Administrator can open a Sales Invoice directly from Company Setup, review the subscriber credit balance and effective numbering, or open the other transaction types. Entry links open customer, item, numbering and sender settings in separate tabs. A client can refresh the invoice review after completing sender setup or after the Account Owner adds credits.

Verified the separate Account Owner and Company Administrator roles with a synthetic purchase and company assignment. The invited administrator saved a Sales Order without a credit debit, issued a partial invoice using the 5% line discount and a customer email, and issued a linked Credit Memo. The local mailbox received the issued PDF. Production issuance, live email delivery and AccountingSuite posting still depend on their respective approved authorizations and providers.

The Release API build and frontend production build passed. Five PostgreSQL API tests passed. The onboarding and invited-administrator transaction journeys passed on desktop and mobile, including a subscriber with multiple companies and sender setup without losing the open invoice. Refreshed the code-only Graphify graph. No migration was needed.

## Vendor administration workspace

The signed-in workspace groups Dashboard, Companies, Client User Access, subscriptions, operating metrics, API Integrations and BIR Access. The dashboard uses live application totals and links to the authorized operations. The server supplies the current vendor's permissions and deployment availability for navigation. Company setup and first-administrator invitations reuse the existing vendor-only API. The new invitation register shows the selected company's vendor invitations and their status. Subscription monitoring remains read-only for vendors without commercial management authority. Development BIR grants retain their existing company, branch and effective RDO rules.

RMC No. 110-2026 describes verification of a taxpayer-client's legal existence and registration before acceptance and onboarding. The vendor workspace links to the existing taxpayer verification workflow. Production validation processes, official BIR authorization and live submission remain separate requirements. [BIR circular index](https://www.bir.gov.ph/2026-Revenue-Memorandum-Circulars?label=2026&type=PAGE) · [Circular text, section VII](https://assets.kpmg.com/content/dam/kpmgsites/ph/pdf/InTAX/2026/RMC-No-110-2026-redacted.pdf#page=8)

Verified with a warning-free Release build, the frontend production build, all 69 API tests, and six desktop and mobile Playwright cases. Inspected the dashboard and invitation register in the browser and refreshed Graphify. The next increment adds vendor-published fiscal defaults and shared invoice template settings.

## Vendor fiscal defaults and shared invoice format

Fiscal Defaults lets an authorized vendor select published Philippine VAT choices, withholding references, and discount options. Company master data shows published entries according to the signed-in company role. Company administrators can copy supported presets into a new record or create company-specific rules under existing permissions. Published choices are suggestions and references. Company-specific withholding components continue through the financial preview rules.

The same workspace lets vendor staff preview and publish the shared Sales Invoice in A4 or Letter. The server uses the published format for company previews and pins it at new invoice commitment. Company branding and financial fields come from the company and invoice snapshot. Earlier invoices retain their original PDF bytes. Company users have a shared layout preview, and company administrators continue to own their email templates.

Migration `20261212060510_PlatformFiscalDefaults` adds versioned platform settings. Applied locally and verified that the EF model has no pending changes. The new API regression covers vendor and client permissions, stale writes, catalog validation, and PDF preservation across a version change. The next outstanding verification outside this increment is authorized production issuance and live AccountingSuite posting.

The Release API and frontend production builds passed. All 70 PostgreSQL API tests passed. The vendor setup, preset loading, and invited-administrator transaction checks passed on desktop and mobile. The desktop transaction check passed against the fixed production preview after the first run reached its browser test time limit. Refreshed Graphify and verified the signed-in vendor's Fiscal Defaults and sample PDF in the local portal.

## Vendor-led onboarding and transaction entry

The vendor starts onboarding in Companies. The setup wizard records company and taxpayer information, the first branch, a PNG logo and the initial series for Sales Order, Sales Invoice and Credit Memo. Completion links to company-specific client and regulator access. Vendor-issued Client Operator invitations and grants are company scoped. Client Operators can enter sales documents and import customers and the chart of accounts. Company administrators have a setup screen with sender configuration and testing, customers, items, the chart of accounts and the applicable fiscal rules.

The vendor can publish versioned template appearance and add VAT, withholding and discount classifications to the shared starter catalog. Company administrators review applicable rules for their company. Client Credits shows available and consumed credits by subscriber and records authorized additions through the subscriber wallet ledger. The transaction workstation has searchable customer, item, tax, discount, account and source-document controls in a compact grid.

Migration `20261212063854_VendorOnboardingAndFiscalAdministration` adds the template and custom catalog fields and seeds the Client Operator role and account permissions. The existing 1C transport, live SMTP provider authorization, production issuance and official BIR access are separate rollout requirements.

Applied the migration locally and verified that no EF model changes are pending. The Release and frontend production builds passed. All 71 PostgreSQL tests passed, followed by three targeted API checks on the final PDF and onboarding build. Eight desktop and mobile Playwright checks passed for onboarding, company-scoped regulator assignments, master data and linked discounted sales transactions. Rechecked both vendor onboarding and regulator assignments after the mobile company register adjustment. Verified the client wallet form, template preview and classification form with the local vendor account. Refreshed Graphify.

## Annual subscription test offers

The opt-in Development Pricing page offers a Free Demo and a separate ₱1 Payment Test for verified synthetic accounts. Each starts a one-year period with 5,000 credits granted upfront and expiring with the period. Activation provisions the subscriber and wallet. Vendor onboarding creates the company file.

Free Demo uses an audited complimentary activation. The paid tester uses PayMongo hosted sandbox checkout with GCash and card. The authenticated API checks the PayMongo session and paid payment before awarding credits. The two offers use the existing ledger and cannot activate in Production. Migration `20261212070158_DevelopmentAnnualSubscriptionOffers` adds their plan versions.

The local API runs with offers enabled. The Free Demo browser workflow and the existing payment simulator passed on desktop and mobile. The PayMongo path passed the PostgreSQL test with a simulated provider response, including a mismatched amount and repeat confirmation. Hosted sandbox verification still requires a local PayMongo test credential. Real-money testing requires an authorized live merchant setup and separate live integration verification.

Verified with the Release and frontend production builds, all 72 PostgreSQL tests, and 19 browser checks. The three public regulator-preview checks passed after matching the Playwright setting to the enabled local fixture. The final focused payment test passed after adding identity fixture marking and malformed response handling. The migration applied locally and no EF model changes are pending. Refreshed Graphify.

## Company logo dimensions

Onboarding and Company Profile show the PNG upload limit of 1,600 pixels per side and 64 KiB. Vendor Fiscal Defaults shows the same limits and the shared Sales Invoice print box of 40 × 36 pt, approximately 14.1 × 12.7 mm. The onboarding preview displays the selected pixel dimensions. Client and API validation enforce the upload bounds.

Release and frontend production builds passed. Four targeted API tests passed. Desktop and mobile tests accepted a 1,600 × 1,600 PNG and rejected a 1,601-pixel-wide logo before upload. Refreshed Graphify. No migration was needed.

## Manual connection requests and vendor-managed credits

The public website routes clients to Request a connection. The vendor inbox stores business and contact details, opens an email reply, and tracks contact and approval. Approval creates an active client account with a user limit and an empty Save & Send wallet. The existing vendor wizard creates the company file and invites the approved contact as its first Account Owner. Vendor Client Credits records allocations through the existing ledger. The client can see their balance and usage.

Public subscription registration, checkout, automatic top-up settings and payment-test offers are disabled in the default workflow. The preserved simulator and sandbox offers require explicit Development configuration. The AccountingSuite listing recognizes vendor-approved AccountingSuite requests under the existing single-bridge and environment restrictions.

The `20261212141242_VendorConnectionRequests` migration applied to the local development database and a fresh test schema. EF found no pending model changes. The Release API and frontend builds passed. All 73 PostgreSQL API tests passed, including request authorization, invitation acceptance and idempotent credit allocation. Fifteen Chromium checks passed across desktop, tablet and mobile, including request submission, company setup, invitation and credit allocation. The local mailbox received synthetic request notifications. Refreshed the code-only Graphify graph.

The next rollout step is to configure the verified eFiscal intake mailbox and approved SMTP relay and verify delivery in the intended environment. Live identity invitations and vendor sign-in retain their existing production email and authentication requirements. Direct payments are deferred.

## Vendor official email settings

Vendor Platform Administration now includes Official Email. An authorized operator saves the platform inbox, checks delivery readiness and sends a test. The Connection Requests portal shows the selected address and its delivery status. In production, the saved address must match the mailbox approved for the server relay. Local delivery uses synthetic addresses.

Migration `20261212143902_PlatformOfficialEmail` applied in local development and an isolated test schema. EF found no pending model changes. Release API and frontend builds passed, four PostgreSQL API tests passed, and desktop and mobile browser checks verified mailbox editing, persistence, test delivery and connection inbox visibility. Refreshed Graphify. The verified live mailbox and approved relay still need deployment configuration.

## Scoped BIR identities and company audit reports

Vendor BIR Access lets an authorized operator create a fictional regulator identity limited to one registered RDO or the selected company. The API enforces that restriction for subsequent grants and reads. The BIR portal filters authorized company files by RDO and name. Every file continues to require an explicit grant, which can allow report categories, audit history and export.

Company audit reports show Manila timestamps, actors, branch scope, document references, scoped fiscal events and successful company API activity. Client sign-in, sign-out, and company and branch selections are recorded. Transient financial calculations and document previews retain their read-only behavior. The audit report can be filtered by activity or search term, and a permitted export includes the same scope.

Migration `20261212144900_RegulatorRestrictionsAndCompanyAudit` applied in local development and isolated test schemas. EF found no pending model changes. The Release API and frontend builds and all 73 PostgreSQL tests passed. Desktop and mobile Chromium checks verified the vendor identity restrictions, BIR RDO filtering and the sign-in audit report. Refreshed Graphify.

Actual government authentication and use of these reports require the existing production authorization checkpoint.

## Transaction reports and client workspace cleanup

The client Reports menu opens the Sales Order, Sales Invoice and Credit Memo registers and the company audit trail. Registers and document-linked audit rows open the committed viewer. Client registers can export the filtered report as Excel. The audit trail exports the selected page. The BIR portal adds Excel export, an invoice or Credit Memo filter, and read-only line and total previews within each authorized company and RDO. Sales Orders stay in the client registers.

Company Setup groups company administration and numbering, reference lists and fiscal classifications, and optional connections. Client navigation no longer promotes BIR transmission preparation or BIR connector settings. The development simulator remains accessible for its test workflow. Manual clients see vendor-managed credit guidance. Sales Orders use Save. Invoices and Credit Memos use Save & Send and adjustment through a separate Credit Memo.

Three targeted PostgreSQL tests passed. They cover a new manual client through a 5% discount, linked order, invoice and partial Credit Memo, credit balances, immutable records, Excel reports, BIR drill-down and scope, and the AccountingSuite outbound handoff contract. Desktop and mobile Chromium verified the company setup and transaction flow, the three Excel registers, and opening the committed records from reports and audit history. Mobile Chromium also verified the BIR company profile, transaction preview and Excel download. Release and frontend builds passed. The code-only graph was refreshed.

The AccountingSuite TESTEINVOICE OData metadata endpoint requires authentication. The InfoBase33 metadata probe returned HTTP 500. The committed handoff is available for review. Live posting, destination edit protection and reference synchronization still require authorized provider and bridge verification. Other accounting and e-commerce providers remain subject to their connection and mapping verification. Physical databases per company require provisioning and migration beyond the current scoped shared store.

## Company database provisioning and registration evidence

Creating a new company in Vendor Onboarding provisions a dedicated PostgreSQL database and records its binding before publishing the company file. A retry with the same operation reuses the database. The onboarding response shows whether provisioning succeeded. The company database stores that company's taxpayer registration evidence and uploader records. The platform route still enforces existing company permissions before opening the dedicated database.

Migration `20261212232334_DedicatedCompanyDatabaseBindings` applied to the local platform and an isolated PostgreSQL test schema. EF found no pending model changes. Release and frontend builds passed. Three targeted API tests passed, including distinct physical databases, file isolation, runtime deletion denial, replay, and unavailable provisioning. Desktop and mobile browser tests verified the new company database status through manual onboarding. The local API uses dedicated provisioning and runtime roles. Refreshed Graphify.

Sales documents, master data, numbering, delivery, integrations and existing company records still use the scoped platform store. The next storage increment needs company-aware routing for those modules and background jobs, a migration path for existing companies, and a design that preserves atomic document and credit commitment for subscribers with multiple company files.

## Manual Pay as you go, customer source selection and accounting reports

Vendor **Client Credits → Manage billing** can publish a PHP price per Sales Invoice for a manually onboarded subscriber. **Invoice usage** shows the billable count and cost for a Philippine calendar month or year, with a breakdown when rates changed. A committed invoice keeps its original rate. Credit Memos, Sales Orders, previews and retries do not add usage fees. Pay as you go requires no prepaid balance. Existing prepaid credits can be used when the account returns to prepaid billing. Vendor collection is manual.

Selecting a customer in a Sales Invoice offers their available Sales Orders. Selecting a customer in a Credit Memo offers their eligible Sales Invoices. Number and line references carry into the saved document and accounting handoff. Company reports open the original committed record. Register exports now include monetary fields for discounts, VAT and withholding as numeric Excel cells. The Company Audit Trail is available to authorized client roles and supports searches, activity filters, transaction links and request details.

Posted eFiscal records stay read-only. AccountingSuite permissions govern its copy and the outbound handoff no longer requires a destination edit lock. The next integration checkpoint remains live provider posting and readback through the approved Windows bridge.

Migration `20261212233231_ManualPayAsYouGo` applied to the local development database and to fresh PostgreSQL test schemas. EF found no pending model changes. Release and frontend builds passed. The complete backend run passed 74 tests, and the physical database provisioning case passed separately with its required roles configured. Desktop and mobile browser tests passed for manual onboarding and billing terms. Both viewports also passed the production frontend preview for the linked order, invoice and credit memo, accounting exports and audit drill-down. Refreshed the code-only Graphify graph.

## Company dashboards, report builder, BIR modules and template fields

Client Overview shows posted counts, a business-date chart, currency-specific financial totals, the latest posted documents, and recent audit activity for authorized roles. Reports now has a Report Builder with transaction filters, configurable columns, grouped totals, record links and permission-scoped Excel export. The vendor dashboard charts onboarding by Philippine date and connection status.

The development BIR portal can review explicitly granted modules for commercial Sales Orders, document delivery, numbering, master data, company users, connection status, template metadata and authorization references. Sales Orders are separate from the fiscal document and tax reports. Shared company directories require a company-level grant and the current company RDO. Preview, read and export operations retain the existing company, RDO, branch and expiry checks.

Sales Invoice and Credit Memo emails have formal defaults. Company template editors can use the expanded document variables, and document operators can personalize the message in Delivery options. The committed transaction pins the text and resolves the variables from the stored snapshot. The vendor can drag approved fields into the shared Sales Invoice note or footer and preview the result. The default layout follows the structure of the BIR RMC 77-2024 annex examples with fixed company branding, buyer, item and financial blocks.

The full PostgreSQL suite passed 76 tests and the four targeted tests passed again after final adjustments. Release and frontend builds passed. Desktop and mobile browser tests covered the client and vendor dashboards, custom Excel export, personalized invoice email, drag-and-drop PDF fields, and BIR company access and revocation. Rendered invoice previews confirmed the uploaded logo, resolved fields and aligned financial breakdown. EF found no pending model changes, and the code-only Graphify graph was refreshed.

## Transaction workstations, Excel and December 10 demo

Sales entry now uses an accounting-style line grid, with a compact header, searchable references, separate quantity and unit price fields, applied discounts and taxes, and a posting bar. The PDF preview renders the same server-generated PDF page by page before posting. New series entered in Vendor Onboarding require at least six digits. Transaction registers and Report Builder expose Excel actions, and company audit export includes up to 1,000 filtered events across pages.

A separate fictional QA environment completed connection request, vendor onboarding, company database provisioning, invitation, credit allocation, Sales Order, linked Sales Invoice, and Credit Memo using Gamot, Food and Shoes. The opening balance was 50 credits. It remained unchanged on the Sales Order and finished at 48 after the invoice and memo. The recorded attachment hash matched the invoice in the development mailbox. A temporary Cloudflare Quick Tunnel behind a password gate enabled manual testing of the vendor, client and fictional BIR workspaces. Client sign-in, issued PDF download and RDO-scoped reviewer access were checked through the public URL. Physical company databases currently hold registration evidence. Sales transactions and master data continue to use subscriber and company scopes in PostgreSQL.

The Release and frontend builds passed. All 77 PostgreSQL tests passed, including independent numbering for two companies, physical database provisioning, credit deductions, immutable documents and the local email envelope. Six targeted desktop and mobile browser checks passed for onboarding, transaction entry, rendered PDF preview, Excel exports and scoped BIR access. The public trial also rendered the pre-posting invoice PDF on mobile. Refreshed the code-only Graphify graph.

The December 10 meeting checklist was reviewed against [RR No. 6-2026](https://bir-cdn.bir.gov.ph/BIR/pdf/RR%20No.%206-2026.pdf) and [RMC No. 112-2026 Annex B-1 and B-2](https://bir-cdn.bir.gov.ph/BIR/pdf/RMC%20No.%20112-2026%20Annex%20B-1%20%26%20B-2.pdf). The default PDF includes a separate withholding row, the seller and buyer information, line and VAT breakdowns, and the non-VAT disclaimer. The next fiscal checkpoint requires verified payer-specific CWT selection, statutory eligibility workflows for National Athletes and Coaches, Solo Parents and Medal of Valor awardees, and populated permit, accreditation, approved serial range and validity fields. EMBM Services OPC manages onboarding and the PTI process. The approved maximum and issuance details depend on EMBM and supporting authority records. Live email delivery, AccountingSuite posting and BIR transmission require their respective authorized environments.

## Buyer-confirmed withholding, statutory signature and company invoice permits

The Sales Invoice editor offers a separate CWT dropdown for PHP invoices. The encoder records the buyer's withholding-agent confirmation, ATC, payment classification, rate, tax base and evidence reference. The server calculates the creditable withholding from the confirmed base and allocates it across the invoice lines for adjustments and reconciliation. The committed record retains the withholding figures and the operator's audit event.

For the supported Senior Citizen and PWD medicine discounts, the encoder records the matching ID and captures the buyer's handwritten signature. The invoice PDF includes both fields. Ordinary document-detail and reporting preparation responses exclude the ID and signature. The open statutory scenarios are National Athletes and Coaches, Solo Parents, and Medal of Valor awardees. Each requires verified eligibility and tax treatment before activation.

Vendor **Companies → Invoice permit** publishes a company-specific PTI revision with issue date, validity, approved inclusive Sales Invoice serial range, and optional ATP or OCN and accreditation details. The posted invoice pins the revision. For a configured permit, posting checks its validity and the next serial before reserving a credit. Migration `20261213065202_CompanyInvoicePermitVersions` adds the scoped permit history. The next production checkpoint is independent review of the company's actual permit and authorized series. The development preview remains available for fictional data.

The migration applied to local development and isolated PostgreSQL test storage. EF found no pending model changes. All 79 backend tests and eight desktop and mobile Playwright checks passed, including manual onboarding, mouse and touch signature capture, PDF text verification for VAT and non-VAT invoices, and the existing Sales Order, Sales Invoice and Credit Memo flow. The PDF review confirmed separate CWT, ID, signature, permit and approved serial range. Refreshed the code-only Graphify graph.

## Automatic invoice series and Cash or Charge selection

The vendor can publish the company-wide Sales Invoice series with the approved PTI range. The sequence starts at the approved first serial or continues from the existing next number for that prefix. The vendor permit screen shows the next company-wide number, and commitment still assigns the actual number under the subscriber lock. Posting outside the approved range fails before credit reservation.

Sales Invoice entry offers Cash Sales, Charge Sales and customer terms. Cash uses the invoice date as the due date. Charge can use deferred payment terms. The committed snapshot retains the invoice payment method, and the PDF marks its matching Cash Sales or Charge Sales box.

The API tests posted `SI-000020`, blocked a second posting at the exhausted limit and showed `SI-000021` after the approved range was extended. The Release and frontend builds passed. All 79 backend tests and eight targeted browser checks passed. The browser checks covered vendor setup, mutually exclusive payment marks in both VAT and non-VAT PDF previews, manual onboarding, and the linked Sales Order, Sales Invoice and Credit Memo flow. Refreshed Graphify.

## Submitted company profiles, onboarding PTI and vendor-only series

New connection requests include the registered business name, full address, contact details, TIN, VAT status, RDO, business classification, and BIR registration details. Vendor operators open the submitted profile in Connection Requests. The reviewed values prefill company setup and remain editable by the vendor before creation. The request email contains the reference and vendor portal link. Earlier requests can still be reviewed and completed.

The company wizard configures initial Sales Order, Sales Invoice, and Credit Memo series. It can save the approved Sales Invoice PTI in the same operation. The permit uses the invoice series prefix, width and first serial, and the vendor enters its inclusive last serial and validity. When the PTI is pending, the vendor can enter it later. Subsequent numbering and permit changes use the vendor company register. Client company administrators can inspect numbering history, and client mutation requests are rejected by the API.

Migration `20261213073629_SubmittedConnectionRequestProfiles` adds the submitted company profile to the request. The migration applied to local development and isolated PostgreSQL test schemas. EF found no pending model changes. The Release and frontend builds, all 79 backend tests and 14 desktop and mobile browser checks passed. Coverage included private profile access, prefilled setup, PTI creation, all three initial numbers, vendor-only revisions, linked transactions and both invoice previews. Refreshed Graphify.

Applicants can also submit an optional PNG company logo up to 1,600 × 1,600 pixels and 64 KiB. Authorized vendor users can preview it in the submitted profile and keep, replace, or remove it during setup. A retained logo becomes the company branding used by the Sales Invoice template. The existing submitted profile stores the logo, and the notification email carries the request reference and portal link.

The frontend build, three targeted API tests, and the manual onboarding flow on desktop and mobile passed. The API tests covered invalid logo rejection, vendor access, and saved branding. Refreshed the code-only Graphify graph.

## Company fiscal choices and linked transaction demo

The Sales Invoice CWT dropdown includes the company's effective, active tax groups that contain a single net-sales creditable withholding component. The invoice keeps the selected company rule revision and requires buyer confirmation. The API scopes lookup and invoice validation to the subscriber and company, including companies within the same subscriber. Published VAT, WHT, and discount choices are available to clients through the shared vendor catalog.

The frontend build and four focused PostgreSQL tests passed. Two separate subscribers received the same published options. A sibling company and a separate subscriber could neither retrieve nor apply another company's private VAT, WHT, or discount rules. Desktop Playwright verified the company CWT dropdown and completed the fictional linked order, invoice and credit memo, dashboard, report drill-downs and Excel exports. Captured 13 screenshots and five Excel examples. Refreshed the code-only Graphify graph. No database migration is required.

## Verified onboarding, workbook entry and audit drill-down

Vendor approval issues a one-time email confirmation code. The vendor sends the private owner invitation and company activation code after confirmation and company setup. Acceptance checks and consumes the invitation before granting access. The owner enters their invited email as the username, full name, mobile and password, with optional job title and office phone. The vendor controls additional staff invitations for manually onboarded companies. Sign-in selects the sole authorized manual company when there is exactly one accessible file.

The transaction editor uses paired customer and document sections, an item grid with a unit column, and a two-decimal display for calculated amounts. Company-scoped Excel templates support transaction setup and direct Sales Order and Sales Invoice lines. Workbook lines populate the form for calculation and review. Clients can choose a workspace palette, font and font size per browser account.

Transaction registers, Report Builder and the company audit trail support double-click and keyboard-accessible transaction links into the read-only viewer. The audit trail and Excel export include the named client actor and stable user ID, successful workspace actions, tab visits, and sign-ins and sign-outs. The browser records approved workspace sections and the API verifies any linked transaction in the company scope. The migration `20261213084401_VerifiedClientOnboarding` applied to local development and the isolated test schema. Production onboarding email still requires the deployment identity mail adapter.

All 82 PostgreSQL API regression tests and the frontend build passed. Desktop and mobile Playwright verified vendor approval, local OTP and activation email, owner sign-in, workbook entry, a linked order, invoice and credit memo with a 5% discount, read-only report and audit drill-down, Excel exports, and named activity from sign-in through sign-out. Captured desktop and mobile screenshots and Excel samples and refreshed the code-only Graphify graph.

## AccountingSuite loopback Sales Invoice checkpoint

Authenticated against the supplied Windows test infobase using 1C 8.3.27.1859 standalone OData. A synthetic draft demonstrated that the provider truncates `RefNum` at 20 characters. The version 2 invoice preview fits that field and includes a full source ID marker in `Memo`. The Windows pilot probe checks for a single match and verifies the full marker before posting. It independently reads back the key, number, amounts and posting state after the request.

AccountingSuite 2.26 posted a synthetic Sales Invoice assembled locally with the version 2 mapping after the test copy had a receivables account, item income account, discounts account and output-services VAT binding. The payload included the 12% output VAT row. The test copy's tax group also had a service charge, which the payload omitted because the pilot invoice amounts did not include it. Independent readback and replay matched one posted invoice with PHP 5.00 discount, PHP 95.00 net, PHP 11.40 VAT and PHP 106.40 total. Four active journal entries balanced to PHP 111.40 on each side. The next application checkpoint is authenticated Windows transport with a company-scoped binding and recovery of the existing eFiscal accounting job. Sales Order and Credit Memo mappings and production transfer remain gated.

All nine AccountingSuite API tests passed against the isolated PostgreSQL cluster. The full API suite passed 81 tests and skipped the separate company database provisioning test. The production frontend build passed, and Playwright verified the catalog on desktop, tablet and mobile. Local PowerShell 5.1 and 7 mock checks covered ambiguous and duplicate references, readback after a failed response, and replay of an already posted invoice. Refreshed the code-only Graphify graph.

## AccountingSuite engineering handoff

The [integration engineering plan](docs/ACCOUNTINGSUITE_INTEGRATION_PLAN.md) traces the verified Sales Invoice pilot to the existing accounting outbox, mapping, registration and reconciliation code. It specifies the proposed bridge contracts, company binding, per-step write recovery, three-document acceptance matrix and production approval criteria. The next implementation checkpoint is read-only enrollment and binding of the authorized Windows test infobase. Application-driven posting remains pending.

## AccountingSuite Windows bridge enrollment and read-only binding

The Development bridge enrolls a company-scoped Windows signing key and validates signed heartbeats under the subscriber lock. The Account Owner binds one recently observed resource and schema. The Windows agent stores its key in CNG and protects local settings with Windows DPAPI. The initial adapter reads OData metadata and one approved synthetic invoice on loopback. It reports readiness, unavailability and schema changes without sending provider addresses, credentials or invoice records to eFiscal.

The Windows executable enrolled against a local eFiscal server, verified the authorized AccountingSuite 2.26 test publication, reached `Bound Read Only` on a subsequent invocation and the owner revoked the registration. The PostgreSQL bridge tests cover incorrect proof, stale and replayed messages, concurrent heartbeat acceptance, sibling company isolation, changed schemas and revocation. The frontend build and desktop, tablet and mobile Playwright catalog checks passed. The setup instructions describe the company API workflow and the limit of the synthetic invoice as a resource check. Windows Service installation was outside the local process verification.

The full PostgreSQL API regression passed 82 tests and skipped the separate-company database provisioning test. The migration applied to the isolated test database. Refreshed the code-only Graphify graph.

The next checkpoint is company-specific reference retrieval and versioned mapping validation. Job claims, draft creation and posting through eFiscal are pending.

## Compact transaction entry and live totals

Sales Order, Sales Invoice and Credit Memo entry use a compact customer, date, branch and currency header with the item grid open by default. Terms, references, discounts, withholding, statutory evidence and delivery are available in the entry tabs for the applicable document type. Source selection and Credit Memo adjustment inputs stay above the item grid. The primary action sits below the entry tabs and uses the authoritative preview before posting. The confirmation provides the PDF preview before Save & Send. Sales Orders continue to use Save with zero credits.

The currency selector shows the effective customer default or PHP, with active company codes available for direct-entry overrides. The server continues to resolve customer group terms, default prices, tax, discounts, contact details and authorized delivery recipients. Linked invoices inherit their Sales Order currency. Credit Memos keep the original invoice currency and terms. The editor recalculates line and document amounts after input settles and ignores obsolete results. Normalizing numeric display on blur leaves the calculation valid. No migration is required.

The production frontend build passed. Desktop and mobile Playwright completed vendor-assisted onboarding, PHP order-to-invoice-to-credit posting, local PDF and email previews, read-only report drill-down, and Excel exports. The transaction checks verified automatic totals, explicitly configured currency inheritance, and scoped customer defaults. Refreshed the code-only Graphify graph.

The isolated PostgreSQL regression passed 83 tests. The separate-company database provisioning test was skipped because this run used a single development database per environment. Desktop and mobile browser checks also passed for the invited company administrator and for VAT and non-VAT previews with buyer-confirmed withholding.

## Connection request form choices

Public intake accepts Standalone eFiscal, AccountingSuite / 1C, and requests for other accounting software. E-commerce appears as a disabled Coming soon option, and the API rejects it for new requests. Text fields show examples. Business classification and registered RDO use dropdowns. Other business classifications can be specified, and the form accepts a typed RDO code when reference data is unavailable. Existing requests remain available to the vendor. No migration is required.

The frontend build, two PostgreSQL onboarding tests, and desktop and mobile form checks passed. The public trial accepted a synthetic Other accounting software request and displayed its custom classification in the vendor inbox. Refreshed Graphify.

## Regular email addresses in the hosted trial

The hosted trial accepts valid email addresses without a `.test` suffix for connection requests, vendor invitations, and authorized invoice senders and recipients. `Identity:AllowRealTrialEmails` enables this path on an isolated Development host with the private mailbox configured. Approval codes and activation links use the configured public HTTPS origin. The trial stores identity messages and invoice attachments in the private mailbox, and its PDFs use development issuance.

Verified public HTTPS intake with a reserved `example.com` address through OTP, vendor company setup, owner activation, and linked PHP Sales Order, Sales Invoice and Credit Memo commitment. The invoice attachment hash matched the issued PDF. The trial RDO selector has 131 reference entries from the [BIR eAFS registration selector](https://eafs.bir.gov.ph/eafs/registration.xhtml). The change requires no database migration.

The Release and frontend builds passed. The two PostgreSQL onboarding tests and three document recovery and commitment tests passed. The hosted trial guide explains how to open the private approval and activation messages. Refreshed Graphify.

## Vendor numbering, fiscal defaults, email, and client access

Sales Order, Sales Invoice, Credit Memo, and PTI serial fields display leading zeroes at the configured width. Fiscal Defaults uses tabs for VAT, withholding tax, discounts, classification entry, and the invoice template. The vendor can invite users, cancel pending invitations, edit company assignments and access status, and remove assignments while retaining audit authorship. Role changes respect existing assignments to other companies and protect the owner and last active Company Administrator.

Official Email accepts encrypted credentials for a server-approved STARTTLS relay. The vendor Security & Audit register shows the user, company, target, timestamp in Manila, and stored activity details with date and company filters. The company register links to that company's audit activity.

Desktop and mobile Playwright verified onboarding, padded series and PTI, classification tabs, company invitations, and filtered audit. Edge verified SMTP credential storage, local test delivery, and its audit entry. The migration was applied to isolated PostgreSQL and the hosted trial. A synthetic vendor sign-in confirmed Fiscal Defaults, Official Email, Security & Audit, and scoped company users on the public trial. Live delivery requires the team's approved relay and verified mailbox. Refreshed Graphify.

The PostgreSQL regression passed 82 of 84 cases on the first complete run. The onboarding test passed on rerun after its attachment assertion was updated to select the single successful delivery when retry history is present. The database provisioning test was skipped by the main run and passed separately with dedicated provisioning and storage roles.

## Fiscal classification management, trial SMTP, and shared BIR layouts

VAT, Withholding Tax, and Discounts each have an Add action. Vendor operators can read, edit, and delete custom classifications in the draft. Publishing creates a new platform revision, and earlier issued invoices retain their original content. Built-in reference choices may be enabled or disabled.

Official Email accepts regular addresses for local tests on explicitly enabled trials. HTTPS trials can enable authenticated STARTTLS for a manual message to the approved official mailbox. Development request notifications remain local. The hosted trial has a certificate-verified relay configured and accepts the mailbox password through the portal.

The shared invoice gallery offers B1 VAT, B2 Non-VAT, B3 VAT-Exempt, B4 Zero-Rated, and B5 mixed Non-VAT samples. Sales Invoices select the applicable format using the company registration and transaction totals. The B5 percentage-tax subtotal reads only lines whose pinned company tax group expressly marks the sale subject to percentage tax. The gallery links to B6 as a supplementary payment receipt reference. [BIR RMC 77-2024 Annex A1–B6](https://bir-cdn.bir.gov.ph/BIR/pdf/RMC%20No.%2077-2024%20Annex%20A1-B6.pdf)

The frontend and Release builds passed. Desktop and mobile Playwright covered the classification actions for all three tabs. PostgreSQL tests verified SMTP test authorization, fiscal defaults publication and reads, and shared Sales Invoice previews. The five resulting PDFs were rendered and checked against the annex.

## Editable vendor SMTP and invoice defaults

Official Email lets authorized vendor users edit the host, port, sender, username, and password. The server validates approved relay combinations and supports mandatory STARTTLS and implicit TLS. A relay or username change requires saving a password for the new settings. The hosted trial offers its verified relay names on ports 587 and 465.

Built-in VAT, WHT, and discount presets support editing their names and notes. The default commercial discount also supports rate changes. Published company catalogs use the saved values. The shared invoice template lets the vendor drag its note and additional footer between their supported positions, with dropdowns for keyboard use. The PDF sample shows `SI-000001` and a logo. Company branding is used when a logo is configured. Required invoice blocks remain in their shared positions.

Desktop and mobile browser checks covered SMTP changes, built-in preset edits, template placement, and preview. The PostgreSQL checks covered approved SMTP combinations, versioned publication, and historical PDFs. The updated trial sample was rendered and checked for its invoice number, logo, and placement. Authenticated live email awaits the official mailbox password.

## AccountingSuite Development posting and reconciliation

Company owners can enroll the Windows bridge, bind its resource and approve a branch, customer, item and unit mapping for Sales Invoices, Sales Orders or service Credit Memos. Fiscal commitment pins the accounting job to the reviewed mapping revision. The Windows bridge claims the original accounting job and requests separate create and post permits. PostgreSQL preserves the destination and advances write stages once. A lost response after a permit switches recovery to readback. Confirmed provider identities are visible in the existing accounting register and can be reconciled through separate read-only jobs.

Verified against AccountingSuite 2.26 and 1C 8.3.27.1859 using the supplied test infobase and an isolated copy for Credit Memo testing. Each real provider run committed a standalone Sales Invoice with a 5% discount, one Sales Order, two invoices against that order and one linked service Credit Memo. The two runs covered a full and a partial service credit. Independent OData readback found one posted provider record per commitment and balanced General Journal entries for invoices and credits. The Sales Orders produced no journal postings. Four fiscal credits were consumed for each five-document run. The live bridge readback produced a matched reconciliation result. Provider-side trial sending stayed offline, using a reserved test recipient on the isolated copy and denied scheduled jobs.

The Credit Memo provider replaces its short reference. Its bridge lookup uses the full eFiscal memo marker and verifies the pinned source invoice and line, document key, financial values and posting status. The permanent PostgreSQL integration tests cover one-use permits, read-only recovery after an uncertain post, and reconciliation of changed provider values without replacing the fiscal commitment or external identity.

After updating to the latest `main`, repeated the full and partial credit workflows against the isolated provider. Independent OData readback matched all ten records, with eight fiscal credits consumed across both runs. The bridge reconciliation job matched Sales Orders, Sales Invoices and Credit Memos in the full-credit run. The release and frontend builds, desktop and mobile Playwright linked-document workflow, and PostgreSQL upgrade, rollback and reapplication checks passed. The full API run passed 84 tests. The separate company database provisioning test passed in a second run with dedicated PostgreSQL roles.

The supported Development profile covers PHP VAT-exclusive 12% service documents, unit factor one and supported commercial line discounts. The test publication exposes no catalog collections or authoritative remaining-quantity register for independently created Sales Orders. External order intake, broader catalog sync and additional fiscal treatments require provider evidence for the corresponding operations. Production activation still requires signed bridge distribution, approved provider and company authorization, and an approved deployment. [AccountingSuite setup and scope](docs/ACCOUNTINGSUITE_LOCAL_SETUP.md#approve-a-development-posting-mapping)

The marketplace now labels AccountingSuite as Available for testing when the selected company can enroll the Development bridge. Verified that the local ACSTEST company can open the setup form.

## Vendor administrative workflow and client workspace

Vendor Admin can start company onboarding in Companies without a public request. Company Details centralizes legal and branding updates, approved numbering and permits, branches, assigned users, credits, and initial master-data imports. Excel and CSV imports reuse scoped validation and confirmation. Client profile and branch edits now require the vendor onboarding API. The client workspace displays a fixed company name, user menu and current credits, with direct Sales navigation, searchable branches, multiline remarks, and company-scoped reports and Excel exports.

The successful official SMTP test exercised the platform notifier. Onboarding confirmation and activation used the separate development identity mailbox. The `20261214034007_AdministrativeMail` migration adds an encrypted onboarding queue and independently versioned company SMTP credentials. When enabled, the queue sends verification and activation through the approved official relay and records relay acceptance separately from receipt. Approved company SMTP attaches the preserved PDF within the existing development issuance boundary. Live OTP and company SMTP receipt still need an authorized relay run on the deployed build. The current AccountingSuite publication has no approved master-data read operations for initial migration.

The additive migration applied in isolated PostgreSQL and EF reported no pending model changes. The Release and frontend builds passed. The full database regression exercised 86 cases, with 84 passing initially. Targeted reruns passed both updated assertions for authorized company selection and SMTP response metadata, along with direct vendor onboarding, scoped reports and XLSX totals. Company SMTP checks also verified encrypted storage, cross-company denial, and rejection of private relay addresses.

Edge Playwright verified direct vendor provisioning, physical registration storage, branch creation, CSV import, OTP and owner activation through the local mailbox, client sender setup, linked Sales Order, Sales Invoice and Credit Memo posting, the 5% discount, issued PDF download, two credit deductions, Excel export and read-only report drill-down. The flow passed on desktop, tablet and mobile following a company selector correction in the browser test. The next checkpoint is an authorized external relay verification of onboarding OTP, activation and company document delivery.

## Client workspace, accounting reports and company SMTP

Personal Profile and Password & Security are available from the username menu. Master-data records use shared view and edit dialogs. The Integration Marketplace is the entry point for standalone companies, with the relevant settings available after an authorized connection is confirmed.

The dashboard uses posted sales, discounts, credit memos and VAT in the original document currency. The accounting report center supports document registers, monthly summaries, customer and item summaries, reconciliation, scoped drill-down and Excel and PDF exports. The audit trail includes company, branch, user, action, record, result and authorized previous and new master-data values. Exports include only records available to the active role. Browser print uses the displayed report page. Full Excel and PDF exports accept up to 1,000 rows per request.

Company SMTP setup lists only the relay and sender combinations approved for the active company. The PostgreSQL SMTP test used a simulated relay to verify the saved sender, submit the original invoice PDF to the customer address and consume one credit. An authorized delivery to the client's real mailbox remains the next SMTP verification step.

The frontend production and .NET Release builds passed. The PostgreSQL regression passed all 86 existing cases and the new SMTP verification passed separately. Edge passed the onboarding through posting workflow at desktop, tablet and mobile sizes, including standalone navigation, master-data dialogs, unavailable relay handling, Excel and PDF downloads, report and audit drill-down, and dashboard charts. Refreshed the local Graphify code graph.

## Invoice pricing, withholding and authorization

VAT Codes keep the existing scoped API and effective versions. New forms move inclusive and exclusive pricing to Sales Order and Sales Invoice lines. Item defaults, company EWT codes, account classification filters and built-in PHP visibility are available in Master Data. EWT requires buyer-confirmed applicability and a supported base. The server pins the resolved pricing, rates, account references and tax evidence. Linked invoices preserve Sales Order pricing.

The invoice preview uses the same authoritative calculation and template as commitment. The layout includes the applicable statutory ID and signature, VAT relief, amount in words, buyer-confirmed EWT, and a blank receipt acknowledgment where applicable. Vendor permit records support company-wide and branch-specific authorization with separate OCN and a fixed approved serial range. The client viewer puts actions first and shows delivery attempts in the Transaction Log. Existing issued files, calculation terms, structured data and audit evidence remain available through their authorized backend contracts.

The statutory rules require company authorization and separate eligibility evidence. Senior Citizen and PWD covered medicine, Solo Parent covered goods, NAAC covered sales and the non-VAT Medal of Valor scenario have separate calculation paths. Production eligibility and AccountingSuite's approved posting profile retain their existing gates. [BIR invoice requirements](https://bir-cdn.bir.gov.ph/BIR/pdf/RR%20No.%207-%202024.pdf) · [Solo Parent scope](https://www.ntrc.gov.ph/images/BIR/RR/2023/RR%20No.%201-2023.pdf) · [NAAC regulations](https://www.bir.gov.ph/2020-Revenue-Regulations) · [Medal of Valor statute](https://www.lawphil.net/statutes/repacts/ra2001/ra_9049_2001.html)

The full PostgreSQL run passed 91 cases and skipped the optional company-storage case, which passed in a separate run with dedicated roles. Targeted tests verified the inclusive and exclusive EWT examples, mixed VAT composition, branch and company permits, zero-credit previews and AccountingSuite safeguards. Desktop and mobile Edge passed the manual onboarding, preview, posting, delivery log and linked-credit workflow. Rendered VAT and non-VAT statutory invoice samples fit their signature and authorization sections on one page. A legacy paid-checkout browser scenario still references the company selector removed upstream.

## Customer transaction selection and line entry

Sales Invoice and Credit Memo creation open a common searchable picker after customer selection when the branch and document date have eligible sources. Operators can select a number or double-click a row to load the remaining lines. Sales Invoices can still start directly. Source selection uses no credits. The server revalidates the source customer, company, branch and allocations at commitment. Native order lines carry their recorded quantities, prices, commercial line discounts and VAT settings into the editor. Credit Memo adjustments use the posted amounts and original tax and discount terms.

The line grid uses one row for the nine transaction columns and scrolls within the editor on narrow screens. It keeps line breakdowns and optional details expandable. EWT selection can identify the lines covered by the existing buyer-confirmed invoice rule.

The picker includes authorized accounting orders and verified historical invoices through the existing development connectors. Unmapped external financial adjustments remain subject to review. Live incoming AccountingSuite documents require a separately approved inbound capability. The AccountingSuite bridge continues its eFiscal-to-AccountingSuite workflow.

The Release API and production frontend builds passed. Nine focused PostgreSQL cases passed on the final changes, including source eligibility, customer and branch scoping, concurrent allocation, approved external evidence and covered EWT lines. The Edge onboarding and posting workflow passed on desktop, tablet and mobile, including the empty picker case, direct entry, source search and selection, quantity and amount adjustments, and credit balances. Refreshed the local Graphify code graph.

## Branch transaction Class and AccountingSuite connection status

Vendor branch configuration can require a transaction Class. Existing branches remain optional after migration. The Company Class picker uses scoped accounting dimensions. The server checks the branch rule before commitment and pins the selected Class in the immutable transaction header. A linked native document inherits the original Class where recorded.

AccountingSuite marketplace and destination status report the current signed bridge, bound infobase and eligible mappings. The synchronization register links the operator to the AccountingSuite mapping controls. The bridge reads header and line Class keys from an authorized posted control invoice. The company owner explicitly maps its eFiscal Class, and outbound posting and readback verify the mapped provider keys. The control invoice can be replaced locally without replacing the resource binding or sequence.

The branch migration applied to the local database and EF reported no pending changes. Release and frontend builds passed. Thirteen focused PostgreSQL cases and desktop and mobile browser workflows passed. Verified real Sales Order and linked Sales Invoice posting and readback on the isolated Paramount269 copy. That copy initially rejected an outbound Credit Memo during posting even after the accounting classes matched.

## AccountingSuite posting for linked Credit Memos

Credit Memos copied from order-backed invoices now carry the AccountingSuite order and order-line references from the verified posted invoice. Draft and posted readbacks verify both sets of source references and the mapped Class. A transfer goes to review if the invoice evidence lacks the required order-line reference. Credit Memos for direct invoices keep their existing payload.

The signed Windows bridge posted a synthetic Sales Order, its Sales Invoice and two partial Credit Memos in the original Paramount269 test infobase. An independent readback verified both posted credits, their invoice and order links, Class on the headers and lines, and the original amounts and VAT. The configured eFiscal branch required Class, and its sibling accepted a preview without Class. AccountingSuite’s Class setting was enabled throughout. Reconciliation matched the four records, and eFiscal rejected an additional credit after the invoice had been fully credited.

Production AccountingSuite access still requires the approved signed distribution and production authorization for the provider resource.

## Discount presets in transaction entry

Sales Order and Sales Invoice entry now open published discount presets beside the line grid. Authorized users can review and save a company discount group from the existing editor and select the saved active group in the transaction. The company permission, effective-date and statutory eligibility rules continue to govern use.

The production frontend build passed. Edge verified that the Sales Order form loaded and saved a commercial preset through the company API, then confirmed that both transaction forms could select the new group.

Published commercial line discounts can now be selected directly in either transaction's Discount dropdown. The calculator resolves the published rate on the server and carries its revision in the document snapshot. Statutory entries remain visible for reference and require a company-authorized rule. Edge verified both dropdowns with a Transaction Encoder, and the PostgreSQL fiscal defaults test verified both transaction previews using a published preset at its configured rate.

The verified Senior Citizen medicine, PWD medicine, and Solo Parent presets now open the eligibility fields when selected directly in Sales Orders and Sales Invoices. A user with company Discount Groups management permission can authorize the selected item on the transaction. The server enforces that permission and the existing eligibility and invoice evidence checks. PostgreSQL tests verified direct medicine discounts on both document types, rejection of missing authorization or evidence, and the additional Solo Parent program confirmation.

Direct statutory discounts now show one shared buyer ID field in transaction entry. An authorized user's ID entry attests that the supporting evidence and eligibility were checked for the full discounted line. The server still validates the selected program, company permission, buyer and item scope. The Sales Invoice signature moved to final issuance review, so totals can be calculated from the ID entry. Edge verified the simplified entry for all three presets on both forms. Three PostgreSQL regression tests passed, including ID-only calculation and rejection of unsigned invoice commitment.

## Automatic WC158 base in Sales Invoices

Selecting WC158 fills the tax base from the authoritative PHP invoice preview, which sums covered lines after discounts and before VAT. Line coverage and invoice amount changes refresh the base. Applying withholding still requires buyer confirmation and a supporting reference, and commitment validates the base against current covered sales.

The Release API and production frontend builds passed. Three PostgreSQL invoice tests passed, including a preview with one covered and one excluded discounted line. Edge verified automatic base calculation, line exclusion, quantity changes, and withholding totals in the local app. No migration is required.

## Sales Invoice receipt acknowledgment amount

The Sales Invoice PDF prints the total amount due under the receipt acknowledgment wherever that acknowledgment appears. The checkbox stays blank. The local VAT-inclusive Laptop preview shows PHP 49,553.57 in both places after WC158 withholding. Edge opened the preview, and a previously issued PDF retained its original hash.

## Discount codes in transaction entry

The Sales Order and Sales Invoice discount pickers show codes for company discount groups and published presets. Descriptions remain searchable and appear on hover. The frontend build and Edge checks passed for both forms.

## Statutory discount comparison

The Sales Invoice PDF separates the statutory discount from the gross VAT breakdown. NAAC retains VAT on the pre-discount amount under RR 13-2020 section 5. On the workbook's PHP 100,000 VAT-exclusive input, invoice previews returned PHP 80,000 for SC and PWD, PHP 90,000 for Solo Parent, and PHP 92,000 for NAAC. The NAAC PDF showed PHP 12,000 VAT and PHP 20,000 discount. Twelve financial arithmetic tests passed, and Edge verified the five statutory discount choices. No migration is required.

### Medal of Valor VAT calculation

Sales Orders and Sales Invoices apply the MOV discount to the VAT-exclusive price and retain the original VAT on VATable lines. The existing Non-VAT option and eligibility checks still apply. The workbook example returns PHP 20,000 in statutory discount, PHP 80,000 in net sales, PHP 12,000 in VAT and PHP 92,000 due with either inclusive or exclusive price entry.

Seventeen focused Release tests passed, including PostgreSQL previews for both document types and pricing modes. Edge verified the 20% preset, 12% VAT code and PHP 92,000 line amount in both local document forms. No migration is required.

## Linked Credit Memos with withholding

Native Sales Invoice lines with income or VAT withholding are eligible for linked returns and price adjustments. The calculator allocates withholding from the remaining source balances and reverses the exact balance on the final credit. PostgreSQL tests verified partial and final commitment, both withholding amounts, and rejection of an excess credit. Edge verified the source picker and net-credit preview against an existing withheld invoice. No migration is required.

Withholding reversals still require a verified AccountingSuite provider mapping and posted readback. Historical source evidence and CWT-only adjustments are outside this change.

## Sales registers and transaction line entry

The Sales Register shows gross sales including VAT before discounts, then discounts, VAT and Net Sales Amount. Net Sales Amount uses the discounted amount excluding VAT. Sales and Credit Memo Detail subtracts Credit Memos from displayed totals. The browser, PDF and Excel show negative credit amounts in parentheses. Excel retains numeric values.

Sales Order and Sales Invoice line items show the discount preset beside its rate or amount. Regular Discount accepts a percentage or fixed line amount, and new rows start with No Discount. Discount Group entry hides calculation priority and combination rule. Existing rule versions retain their calculation behavior. VAT-inclusive entry selects 12%, and VAT-exclusive entry offers 12%, ZRT, EXT and NVT. Line errors appear above the grid as entries change. Sales Orders now calculate WHT and CWHT with the existing fixed-withholding logic.

The .NET Release and production frontend builds passed. Ten focused calculation and PostgreSQL tests passed, including mixed pricing, Sales Order withholding, signed report totals and numeric Excel adjustments. The focused desktop and mobile workflows exercised discount entry, VAT selection, live validation, Sales Order withholding, the Sales Register columns and negative Credit Memos. No migration is required.

## Company Auditor invitations

Vendor onboarding can invite an Auditor for a single company through the existing invitation email flow. The invitation history displays the role. Acceptance verifies the inviter, company assignment and subscriber user limit. The existing Auditor grants allow sales document and report viewing with no document posting authority. The production frontend build and PostgreSQL invitation and scope test passed. No migration is required.

## BIR demo sign-in by RDO

The Development regulator portal requires selection of an active Revenue District Office at sign-in. The company picker shows active grants for the selected RDO. Readers can switch between assigned districts and browse the granted record categories. The browser test verifies an unassigned district has no companies, an assigned district opens read-only records, and revocation removes access.

The public site can host the synthetic demo on a separate API path with an isolated service and database. Edge verified the branded sign-in, official RDO labels, the assigned company, the sample Sales Order preview, and denial for an unassigned RDO. Production regulator login still requires formal authorization and a separately authorized implementation.

## Company SMTP verification in document previews

Sales Invoice and Credit Memo previews report whether the approved company SMTP sender is verified independently of issuance eligibility. The PostgreSQL regression test covers unverified and verified senders, locally authorized PDF delivery, and a verified SMTP configuration with issuance disabled.

Company Setup and transaction entry show when Save & Send is unavailable using the name of the action. A Sales Order with saving disabled shows its own status. The production frontend build verifies the updated screens.

## Transaction availability banners

Removed the standing availability notices from transaction entry, Company Setup, and the client-facing authorization and reporting screens. The transaction forms display the actions available to the company and retain field validation, calculation errors, and transaction-specific requirements. The hosted frontend build passed. Edge verified the Sales Invoice, Credit Memo, and Sales Order forms with commitment both available and unavailable. No migration is required.

## Sales Order defaults on linked Sales Invoices

A linked Sales Invoice now starts with the Sales Order's line WHT rates, CWHT selection, payment terms, remarks, salesperson, and purchase and external references. The invoice recalculates withholding using its own quantities and amounts. Existing orders with fixed withholding use the selections already stored in their snapshots. The production frontend build, three PostgreSQL regression cases, and a focused Edge check passed. No migration is required.

A linked Sales Invoice now labels its Sales Order reference and lets the user change the copied VAT pricing and Class along with the other invoice inputs. The server preserves the order and line references and continues to validate the customer, branch, currency, item, and remaining quantity under the linked-order workflow. The frontend build, three PostgreSQL tests, and Edge verification passed. The PostgreSQL test committed a synthetic invoice with edited VAT pricing, Class, payment method, and withholding and verified its saved order reference. No migration is required.

The invoice currency and VAT code are now editable on an eFiscal order-derived invoice. Changing currency requires fresh line prices and keeps the Sales Order reference. Choosing a non-VAT code on an inclusive source line selects exclusive invoice pricing. The production frontend build, three PostgreSQL tests, and an Edge check passed. No migration is required.

## Manual signing of statutory discounts

The transaction forms use line items for discount selection and show a single buyer ID input when the selected discount needs it. Sales Invoice commitment accepts a manually signed workflow without digital signature capture. The printed invoice keeps the buyer signature box, and older committed snapshots still render their stored signatures. Sales Orders and Credit Memos show no signature capture. The frontend build, fourteen focused backend tests, and Edge checks for all three transaction forms passed. No migration is required.

## Homepage and transaction layout

The homepage puts the connection request, product features, integrations, and FAQs first. The dedicated workflow page holds the walkthrough, and the homepage keeps the BIR transmission status visible. Sales Orders, Sales Invoices, and Credit Memos use wider controls and switch from aligned columns to labeled rows according to the space available in the workspace. The frontend build and Edge checks passed at desktop, tablet, and mobile widths.

## Production surface cleanup

The homepage and sign-in pages no longer show a sample workspace. The retired preview URL sends users to client sign-in. The BIR portal uses the production API origin and shows an access screen while formal authorization is pending. Local Development retains its isolated fixtures. On the production host, retire the legacy demonstration proxy and disable the separate synthetic BIR service while retaining its data and rollback files. The frontend build and six public-layout checks passed at desktop, tablet, and mobile widths.

## Single active sessions and BIR revenue review

A successful sign-in replaces earlier sessions for that account. Session validation also accepts only the newest session for identities created before this change. Super Admin sign-in moved to `/admin/sign-in`, with its authenticated workspace at `/portal/admin`. Production MFA and server-side role checks continue to apply.

The BIR Portal has monthly revenue and company comparison charts, a company-level revenue report and an Excel export where grants allow it. The report uses committed Sales Invoices and Credit Memos, groups amounts by currency and rechecks the effective RDO, company and branch for each record. Development uses fictional regulator identities. The next production regulator checkpoint is official enrollment and formal authorization.

Focused PostgreSQL tests verified session replacement, grant and RDO scoping, revocation, numeric Excel export and the Super Admin link in onboarding emails. The production frontend build and desktop and mobile Playwright checks passed. The full PostgreSQL run passed 114 tests and skipped the optional separate company-storage provisioning test. Focused reruns verified the final onboarding URL and workbook changes.

## Sales document preview and email regression

The invoice layout matrix calculates current-date VAT, non-VAT, VAT-exempt, zero-rated and mixed non-VAT sales from separate synthetic company fixtures. It checks a 5% line discount, each sales bucket, the amount due, Cash and Charge selections, the saved customer recipient and the generated PDF and email preview. The test verifies that previews preserve credits. Related PostgreSQL tests covered Sales Order allocation, linked Credit Memo calculations and SMTP submission with an issued PDF through the isolated test transport.

A production check used the existing practice company's Sales Order and customer to preview Sales Order totals and Cash and Charge invoices. The invoice email preview resolved the saved customer address. Production rendered all five sample variants. The check made no document commitments and did not send mail.

The standard VAT invoice labels its line amount as VAT-inclusive and shows the VAT included in each taxable amount. The unit price identifies its VAT basis. The practice preview mode renders B1–B5 with the sample permit and serial range, a statutory discount ID, a blank signature box and a nonzero CWT example. All five PDFs rendered on one page and passed content and visual checks. Four targeted PostgreSQL cases passed, including the expanded invoice layout matrix.

## Authorized production Save & Send

The posting API now checks a production deployment approval reference and the documented company, branch and document-type authorization. The invoice permit must match the authorization and numbering checks. A production Credit Memo must reference a production invoice. The delivery worker preserves the issued PDF and sends it to the pinned customer recipient via verified company SMTP. Production government transmission remains disabled.

Four targeted PostgreSQL tests passed. The SMTP regression posted a Sales Invoice and linked Credit Memo in Development and in a Production-mode host with synthetic reviewed approvals. It checked each MIME attachment against the saved PDF bytes and verified that an unapproved posting failed without charging credits. The frontend build passed. Production activation still requires an approved deployment reference and a production evidence scanner to record new external approvals through the app.

## Practice numbering and PDF delivery

Verified a new practice Sales Order, a Sales Invoice created from it, and a linked Credit Memo against the configured six-digit company series. Both issued PDFs printed the source references and used the configured company logo. The practice mailbox received both attachments with hashes matching their issued files. The five Sales Invoice template previews and the Credit Memo template preview showed the uploaded logo and two-decimal Philippine peso amounts. PDF quantity and exact unit-price formatting now pads to two decimals while retaining significant fractional digits.

A browser check signed in through the local BIR Portal with a company-scoped, read-only practice grant. The assigned RDO could open the three records and a different RDO was rejected. Four PostgreSQL regression tests passed for isolated numbering, invoice previews, SMTP delivery, and regulator sign-in restrictions. This checkpoint used the isolated practice instance. Production regulator access still requires formal authorization.

## TikTok Shop Development Shop pilot

Added a Development-only read adapter and company-scoped seller sales dashboard. Operator-configured authorization binds each Philippine shop to one fixture company. The adapter signs requests, confirms the authorized shop, and reads orders and refund updates. Repeated syncs preserve a single source order and append only changed observations. Refund updates resolve against the original order within the same shop. The dashboard shows paid order value and completed refund counts separately.

Two independent seller fixtures verified that identical external order IDs stay separate, repeated reads do not duplicate records, and a refund outside the order search results attaches to the original sale. The frontend build and browser walkthrough with fixture data verified the marketplace entry, shop selection, amounts, and refund display.

The live Partner Center test used two authorized Philippine Development Shops, each with one test order. In eFiscal, repeated syncs preserved one original order per company and imported zero duplicates. Seller A's refund progressed from pending to complete and remained linked to its original order. Seller B had no refunds. Both companies were denied cross-company reporting and cross-shop sync. The next checkpoint is to verify production provider authorization and approved scopes before exposing seller onboarding outside Development. [Sandbox setup and verification](docs/TIKTOK_SHOP_SANDBOX.md)

The Development host now syncs assigned shops automatically, at startup and every five minutes by default. The dashboard displays the interval and last successful sync and retains manual date-range sync. A PostgreSQL test verified hosted startup imports for two seller fixtures with identical external order IDs, a scheduled refund update on the original order, stable record IDs, and no duplicates when a manual sync overlaps a worker run. Edge verified the cadence, last-sync timestamp and manual control with fixture responses. The next check is to run the updated host with the two authorized Development Shop credentials. [Automatic sync settings](docs/TIKTOK_SHOP_SANDBOX.md)

## Sales transaction lists

The Sales cards open their corresponding Sales Order, Sales Invoice, and Credit Memo lists. Creation uses the plus action on each list. The register sorts on the server before paging and applies the same filters and order to Excel exports. The document link covers the entire row. The focused PostgreSQL test verified filtered sorting and Excel row order. Desktop and mobile Edge verified all three card routes, creation links, search, sorting, Excel downloads, and opening transactions from outside the number cell. No migration is required.

## Client entry, Master Data, and dashboard

Master Data groups Customer Groups with Customers, Item Categories with Items and Services, and Withholding references with EWT. Sales Order, Sales Invoice, and Credit Memo entry include dimension management and custom field creation. The line grid places Remove first and keeps memo and dimension fields with each line. The optional document-wide discount stays in Terms & References, and the separate Discounts tab, Excel line import control, and general Line options panel were removed. Conditional fiscal evidence remains available when applicable.

Detailed custom reports and Excel exports can include scoped customer, item, and transaction custom fields from committed snapshots. The dashboard supports optional charts with browser preferences per user and company, Manila quarter filters, and links to matching accounting and audit reports. Five focused PostgreSQL tests passed. Desktop and mobile Edge verified grouped navigation, entry controls, saved chart choices, and quarter drill-down. The desktop check also created a customer custom field and verified it was available in the report builder. No database migration is required.

## Shopee Philippines sandbox pilot

The Development host reads authorized sandbox shop orders automatically at startup and every five minutes by default. The seller dashboard shows per-shop orders, statuses, and paid order value before refunds and fees. It includes Manila date filters, the last successful sync, and a manual order sync. Source records stay scoped to their subscriber, company, and shop. No database migration is required.

The Shopee and TikTok PostgreSQL tests passed. Two synthetic Shopee shops returned the same order number and overlapping pages. The test verified isolated totals, a cancellation update, and stable order IDs without duplicates when scheduled and manual sync overlapped. The frontend build and Edge fixture walkthrough verified marketplace navigation, date filters, shop selection, and manual sync. The next checkpoint is to validate the adapter with two authorized Philippine Shopee sandbox shops and verify the provider's seller authorization and renewal requirements before production activation. [Shopee sandbox setup](docs/SHOPEE_SHOP_SANDBOX.md)

The Shopee pilot also reads return updates and retrieves the original order even when it is absent from the order search. Paid refunds link to a single scoped posted invoice through its source order or the exact shop and order reference. Matching SKU amounts may prefill the Credit Memo. The server confirms the refund, original invoice, remaining line values and exact total within the existing manual Save & Send flow. The committed snapshot carries the Shopee return reference and prevents a second Credit Memo for the same shop and return. No database migration is required.

Two synthetic shops verified pending and paid partial refunds, identical return IDs across companies, duplicate scheduled and manual sync, tenant isolation, exact refund total validation, and one credit debit per manually posted Credit Memo. Edge verified the linked invoice, SKU and partial amount prefill, and manual Save & Send control. The provider checkpoint still requires two authorized Philippine sandbox shops with Orders and Returns access. [Shopee refund workflow](docs/SHOPEE_SHOP_SANDBOX.md#review-a-refund-and-issue-a-credit-memo)

The frontend build, TikTok seller regression, and last-credit concurrency test passed. The existing Credit Memo and external-order delivery tests timed out waiting for the document worker on both this change and the previous commit `a1357d6`.

## Lazada Philippines seller authorization pilot

Assigned Development companies can start Lazada authorization from the marketplace card, submit the registered callback URL, and exchange its code using Lazada's official authorization host. The expiring state is bound to the app, user, subscriber, company and seller. Tokens are protected in the existing credential store and kept out of portal responses. Refresh and local removal are available for the assigned seller. No new database migration is required.

Three focused PostgreSQL tests passed for Lazada authorization, Shopee refunds, and TikTok seller sales. Two Lazada seller fixtures verified signed requests, company and state checks, wrong-seller and wrong-market rejection, single-use code handling, protected token persistence, refresh, and local removal. The frontend build and Edge fixture walkthrough passed. To verify live provider behavior, use a Lazada Testing app, its registered HTTPS callback, and an authorized Philippine test seller. Sales and refund synchronization remain a separate checkpoint. [Lazada authorization setup](docs/LAZADA_SANDBOX_AUTHORIZATION.md)

## Marketplace integration requests

The client marketplace has separate Accounting and E-commerce tabs, provider guides and company-scoped request status. Super Admin users with company onboarding permission review pending requests in Integration Requests. The API requires approval for the exact company and connector before eligible setup or sync, including AccountingSuite bridge enrollment, Lazada authorization and marketplace background sync. Requests and decisions are audited. Existing connector data stays stored and requires approval before use under the new workflow. Apply `20261223012352_MarketplaceIntegrationApprovals` before deployment.

Nineteen focused PostgreSQL tests passed, including duplicate requests, decline and resubmission, stale decisions, vendor permission, company and connector isolation, and the affected integrations. Edge fixture checks verified desktop and mobile category navigation, guides, request submission, vendor approval and post-approval access. The frontend build and EF model check passed. [Marketplace request guide](docs/MARKETPLACE_INTEGRATION_REQUESTS.md)

Sales Order, Sales Invoice, and Credit Memo registers show an explicit Add action for users with creation permission, including when opened from Reports. Excel exports remain in the register toolbar. Master Data lists use Add and expose CSV and Excel for modules with export support and the required permission. The frontend build passed and Playwright discovered the updated browser cases.

Master Data record dialogs expose Edit and Delete for authorized users. Delete deactivates the record through the versioned write path, preserving history and references. Stale revisions and cross-company or read-only requests are rejected. Two focused PostgreSQL Master Data tests and the frontend build passed.

Transaction entry fills the available header columns and gives item, unit, discount, VAT, WHT and memo controls more room in the scrollable grid. The government transaction checkbox still applies the existing CWHT calculation. Terms & References places Salesperson before the other inputs. Line discounts remain available and the document-wide discount control was removed from entry. The frontend build passed.

Grouped Master Data lists use tabs attached to the record panel, with keyboard navigation and direct URLs for each list. The frontend build passed.

The standalone Custom Fields area is hidden from Master Data, and its old URL returns users to the first available record list. Authorized users still add fields from Customers, Items and Services, or a sales transaction’s Dimensions & Fields tab. The frontend build and an Edge fixture check passed.

The Integration Marketplace attaches Accounting and E-commerce tabs to its catalog panel. Catalog cards and connection guides share locally bundled official marks for AccountingSuite, AutoCount, QuickBooks, Shopee, and Lazada. MYOB and TikTok Shop retain generic marks pending artwork clearance. The frontend build and desktop and mobile Edge fixture checks passed, including keyboard tabs, logo loading, search, connection guides, and approval-gated setup. The next branding checkpoint is to add the cleared MYOB and TikTok Shop artwork.

Sales Order, Sales Invoice, and Credit Memo entry place Document date at the right of the header and give addresses, remarks, and the adjustment reason full-width rows. Master Data groups file actions under Import & Export and puts Excel template generation and file upload in the Import dialog. Edge checks at desktop, tablet, and mobile widths verified the form layout, menu focus, template generation, upload validation and confirmation, and CSV and Excel downloads against a local fixture.

Vendor company creation records whether the company has branches. Single-location companies still receive a head office for transactions and omit Branches from the client settings. Existing companies with an additional branch keep client access to that tab, subject to the branch-view grant. Apply `20261223033054_CompanyBranchSetup` before releasing the API. Two focused PostgreSQL tests passed and EF found no pending model changes. The frontend build and desktop and mobile Edge fixture checks passed for both choices and the single-location route fallback.

Sales Order, Sales Invoice, and Credit Memo register dropdowns use the same full-width styling as adjacent filter inputs. The customer filter keeps searchable selection and shows All customers before a selection is made. The frontend build and desktop and mobile Edge fixture checks verified layout, keyboard selection, and the submitted filters.

Price list and Payment terms now fill their columns in Terms & References and align with Salesperson. The frontend build and desktop, tablet, and mobile Edge fixture checks passed, including searchable selections and the conditional payment terms for cash sales.

Customer records can reuse the registered address for billing and shipping independently while editing. Saving stores the resulting address values in the existing fields. The dashboard shows the selected charts at the top and offers bar and line views for sales, adjustments, VAT, customer and item rankings, transaction counts, and authorized audit activity. The PostgreSQL report test verified monthly audit aggregation against filtered audit rows and rejected an invalid branch and a vendor caller. The frontend fixture verified address saving, chart ordering and controls, and the audit drill-down. No migration is required.

The supplied eFiscal logo replaces the shared mark in the site and portals, supplies the browser icon, and appears on the vendor’s built-in B1–B5 sample invoice PDFs. Company document artwork still comes from the company's uploaded logo.

The shared header symbol clips out the wordmark below the supplied artwork. The frontend build and Edge checks at desktop and mobile widths passed.

## Super Admin company, request and user administration

Companies and Connection Requests have active and Deleted views. The company register opens the existing company wizard and editor. Connection Requests accepts manually entered inquiries and edits before or after review, while preserving the confirmed contact email. Delete and Restore write audit events. Archived companies retain issued documents and stop accepting new document commits until restored. Archived requests pause new onboarding actions. Apply `20261223055626_VendorRegisterArchive` before releasing the API.

Client User Access opens from the company directory. Eligible verified users on the same client account can be reused on another company, with profile editing for assigned administrators and operators and removal of individual company access. Development BIR identities can be reused through explicit read-only company grants. Platform Administration opens Official Email directly when it is the only available tool. The frontend build, local Edge fixture workflows, focused PostgreSQL tests, and EF model comparison passed.

## Local workspace and document wording

Updated client portal, invoice viewer, practice offer, and simulated connector wording without changing access rules or connector identifiers. Newly generated local document PDFs retain the “Not for tax use” notice, and previews retain their unissued status. Previously issued documents, files, and pinned email templates remain intact.

The frontend and API builds passed. Three isolated PostgreSQL document delivery and immutability checks passed, and text extraction verified the notice in a newly generated PDF. The local company email templates were updated through company administration and verified through the email preview API. New numbering revisions preserve the company’s sequence counters. No schema migration is required.

Newly committed PDFs now have no environment stamp. The local client workspace displays the production authorization disclosure. Draft PDF previews still identify themselves as unissued. The frontend and API builds and three isolated PostgreSQL document checks passed. Verified the workspace and committed invoice viewer in Edge, the unstamped text in a newly generated attachment, and the unchanged hash of the existing invoice attachment. No schema migration is required.

## Platform-managed posting and matching invoice totals

An authorized user can Save & Send a Sales Invoice or linked Credit Memo for a configured production company while PTI setup is pending. Super Admin keeps control of existing permit setup, and platform-managed commitments are audited. Deployment configuration can opt back into automated issuance approval. Credits, numbering, company access, and verified SMTP delivery still apply.

The transaction summary, Sales Register, Sales Invoice PDF, and Credit Memo PDF now use the same gross sales basis including applicable VAT before discounts. Regular and statutory discounts remain separate. A VAT-exclusive PHP 34,995.00 line with a 20% commercial discount and 1% withholding shows PHP 38,354.52 gross, PHP 31,355.52 document total, and PHP 31,075.56 due for both a full invoice and its full credit. Unit price uses the existing item or price-list default and can be overridden on orders and invoices. VAT pricing can be selected for VAT lines and displays Exclusive for the other VAT codes. Four focused PostgreSQL tests passed, covering the financial examples, approved and pending-permit posting, and both PDF attachments through the SMTP test adapter. The Edge test verified price editing, VAT selection, the figures in both issued PDFs, and the report rows. No migration is required.

The production rollout exposed a worker registration gap. The API committed documents and queued rendering, but only Development started the document outbox worker. Register the worker when a database is configured in Production or Development, and scope its job claims to the matching document environment. The existing renderer, immutable attachments, and verified SMTP sender checks apply in both environments. No migration is required.

The posted Sales Invoice viewer shows Create linked Credit Memo only when the user can create Credit Memos and at least one eligible line still has a creditable amount. Fully credited invoices show their status and keep the existing memos in Related documents. The commit path continues to reject duplicate or excess credits. No migration is required.

The Sales Order viewer now shows Fully invoiced and hides Create invoice from order after all line quantities are allocated. Related invoices remain visible, and a Credit Memo does not reopen the original order. The PostgreSQL integration test verified concurrent over-allocation rejection, a successful invoice for the remaining quantity, and rejection of a new duplicate commit after full invoicing. The frontend production build passed. No migration is required.

The public integration catalog and homepage now list the ten accounting and Philippine e-commerce connections with their documented pilot or review status. Production authorization and company approval still apply. Active public navigation links use a visible blue underline on the white header. The production frontend build and six Edge Playwright checks passed across desktop, tablet and mobile. No API or schema changes are required.

The signed-in client workspace now uses bottom navigation on phones and a More sheet for permitted workspace tools. Sales Order, Sales Invoice and Credit Memo registers show tappable cards with the existing search, filters, sorting and Excel export. Mobile document entry uses larger controls and reserves the bottom edge for totals and the final action. The production build and nine Edge checks passed across desktop, tablet and mobile with synthetic workspace responses. No API or schema changes are required.

The public homepage shows full-size desktop and mobile screenshots captured from the actual Sales Invoice register using local synthetic records. The signed-in header displays the company’s uploaded PNG alongside its registered name when a logo is available. The frontend build and six Edge checks passed across desktop, tablet and mobile, including screenshot loading and company logo rendering. No API or schema changes are required.

The homepage showcase presents the original desktop and mobile screenshots in responsive laptop and phone frames. Each device opens the corresponding full-size screenshot. The frontend build and three Edge homepage checks passed across desktop, tablet and mobile.

Portal startup now shows a centered eFiscal logo with a reduced-motion option. Signed-in portals recheck their session while visible so an idle workspace responds to revocation. The PostgreSQL identity test verified that a successful second sign-in replaces the first session, while a failed sign-in leaves it active. Three Edge checks verified the loading screen and return to client sign-in after revocation at desktop, tablet, and mobile sizes. No migration is required.

Client sign-in now resumes a valid session on the same browser and explains that Remember Me lasts up to seven days. The PostgreSQL test verified the persistent cookie, use from a fresh client, revocation after a new sign-in, and the session-only cookie when Remember Me is unchecked. The frontend build and six Edge browser checks passed across desktop, tablet, and mobile. No migration is required.

The client dashboard places the chart chooser above the charts. Desktop shows the company name and uploaded logo together in the sidebar. On phones they appear in the header. The frontend build and three Edge browser checks verified responsive placement and that chart choices persist across reloads.

Company audit entries now record selected previous and new settings values at the time of the update. The client audit trail exposes those values to company managers in the event details and Excel export. Customer password changes and resets are company-scoped security events with no credential values. The new `CompanyAuditSettingChanges` migration adds a nullable audit column so existing events keep their original details. Five focused PostgreSQL tests and three Edge checks passed, including permission and tenant isolation, settings differences, password redaction, and client and BIR exports.

Production b8e3722 applied CompanyAuditSettingChanges. Live test company checks verified template name changes and restoration, password actor and timestamp, empty password differences and the audit screen.

Customer recovery now requires an emailed code before showing the password form. Two PostgreSQL integration tests and the frontend build passed. Desktop, tablet and mobile Playwright recovery passed using a synthetic development mailbox. Next release requires PasswordRecoveryCodes and a real delivery check through the approved platform relay.
Recovery now explains that only registered, verified customer accounts receive codes and offers Change email address. The PostgreSQL recovery test confirmed zero extra messages for an unknown address and one for a verified account. The frontend build and desktop, tablet and mobile recovery tests passed. Next check is production delivery and sign-in after reset.
Password recovery messages now include a direct code-entry link in both official SMTP and development mail. The build, PostgreSQL recovery test and desktop, tablet and mobile browser tests passed, including reopening after Change email address, no new code request, reset and sign-in with the original code. Next check is delivery through the production relay after deployment.

Verified the five live invoice layout previews and reconciled the tax bases, VAT, discounts, withholding, amount due and credit allocations for 14 existing test-company documents across Sales Orders, Sales Invoices and Credit Memos. No production records were written. The linked Sales Order test now explicitly selects the built-in VAT code on the line whose persisted selection it asserts. All 33 focused calculation and layout tests passed.

Refined responsive client entry for Sales Orders, Sales Invoices and Credit Memos. Compact desktop grids and labeled touch layouts share the same inputs. Phones use tappable source cards and preserve memo and dimension values while their controls are collapsed. Master data dialogs restore focus to their opening button, and user-facing errors give a field or a next step. The frontend build and six Playwright configurations passed across Edge, Android Chromium emulation, iPhone WebKit emulation and Firefox. Next check is validation on physical phones after deployment.
