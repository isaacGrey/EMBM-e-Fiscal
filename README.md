# EMBM eFiscal

Invoice. Integrate. Comply.

EMBM eFiscal is a dedicated Philippine electronic invoicing SaaS developed by EMBM Services OPC. Its scope covers electronic invoice issuance and delivery, Philippine tax configuration, secure invoice records, and BIR e-Invoicing readiness. Field mapping, accounting synchronization, invoice reconciliation, and Save & Send credit subscriptions support electronic invoicing alongside the accounting software a business already uses.

The public site accepts connection requests and includes a separate sample workspace. The vendor reviews requests, creates company files and assigns access. The customer workspace uses PostgreSQL records for eligible subscribers. AccountingSuite posting and reconciliation are available for the [verified Development profile](docs/ACCOUNTINGSUITE_LOCAL_SETUP.md#approve-a-development-posting-mapping). Live BIR transmission is disabled pending formal authorization.

Requires Node.js 24, the .NET 10 SDK, and a dedicated PostgreSQL 15+ development database. Check ports 5173 and 5108 before starting services.

Configure a local PostgreSQL role and an empty database named `efiscal_development`. Set the connection string and simulated mailbox in the API terminal from the repository root. Use operator-supplied local credentials.

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:ConnectionStrings__Efiscal = 'Host=127.0.0.1;Port=15432;Database=efiscal_development;Username=<local-role>;Password=<local-password>'
$env:Identity__DevelopmentMailbox = Join-Path $env:LOCALAPPDATA 'EMBM-eFiscal/identity-mail'
dotnet tool restore
dotnet ef database update --project backend/Embm.EFiscal.Api --configuration Release
dotnet run --project backend/Embm.EFiscal.Api --configuration Release -- --import-rdos (Resolve-Path infrastructure/dev-rdos.json).Path
```

The RDO import supplies fictional local references for onboarding. It is optional for registration. Use a verified official export and source provenance before production use. Review generated migration SQL before applying changes to a persistent environment. [EF Core migration guidance](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying?tabs=vs)

If the API and frontend are not already running, start them in separate PowerShell terminals. Use the configured environment in the API terminal.

```powershell
dotnet run --project backend/Embm.EFiscal.Api --configuration Release
```

```powershell
Set-Location frontend
npm.cmd ci # Initial setup only. Skip while Vite is active or dependencies are installed.
npm.cmd run dev
```

Open [the homepage](http://127.0.0.1:5173). [API health](http://127.0.0.1:5108/api/health) and [development OpenAPI](http://127.0.0.1:5108/openapi/v1.json) run on port 5108. The frontend proxies API requests.

Use [Request a connection](http://127.0.0.1:5173/request-connection) with a synthetic `.test` address in Development. In the Vendor Portal, open **Connection Requests**, use **Reply by email**, and choose **Mark contacted** after following up. Set the client user limit, approve setup and create the company file. Send the account owner invitation and open the invitation link from the private identity mailbox for local testing. In **Client Credits**, record an allocation with an approval reference and reason. A new wallet starts at zero.

An isolated trial can accept regular email addresses by setting `Identity__AllowRealTrialEmails=true` with a private `Identity__DevelopmentMailbox`. Set `Identity__PublicOrigin` and `ClientIntake__PublicOrigin` to the exact HTTPS trial origin for confirmation and activation links. Trial approval and invitations use the private local mailbox by default. Use development numbering and PDFs for rehearsal.

Company creation requires two dedicated PostgreSQL connections to the same company-storage cluster. Supply `ConnectionStrings__CompanyProvisioning` with a nonsuperuser `CREATEDB` login and a maintenance database. Supply `ConnectionStrings__CompanyStorage` with a distinct login without superuser, database creation, role creation, replication or row-level-security bypass authority. The app assigns the runtime login access to the registration evidence schema at provisioning. Keep both connection strings in the deployment's secret store. Apply the platform migrations before starting onboarding. The existing single-database test fixtures explicitly set `CompanyStorage__Required=false`; existing company bindings continue to route to their own database regardless of that setting.

For a failed setup, retry from the same wizard. PostgreSQL creates databases outside the platform transaction. The app verifies and reuses a database left by the interrupted operation. For recovery after a lost wizard session, infrastructure operators can reconcile company databases against the platform binding table and their internal workspace markers.

In the Vendor Portal, open **Platform Administration → Official Email** to save the eFiscal mailbox, manage SMTP credentials, and send a test. Existing synthetic vendor administrators can receive this permission with `--grant-local-official-email-admin`. Development delivery uses a private local mailbox. Set `ClientIntake__Mailbox` to a synthetic `.test` address, `ClientIntake__DevelopmentMailbox` to a private local directory, and `ClientIntake__PublicOrigin` to the loopback site origin.

For live delivery, set the verified `ClientIntake__Mailbox`, the HTTPS `ClientIntake__PublicOrigin`, and the approved `Host`, `Port`, and verified `Sender` under `ClientIntake__Smtp__` on the server. Additional approved combinations can be configured as `ClientIntake__Smtp__ApprovedRelays__0__Host`, `ClientIntake__Smtp__ApprovedRelays__0__Port`, and `ClientIntake__Smtp__ApprovedRelays__0__Sender`, with increasing indexes for additional entries. Port 465 uses TLS from connection start. Other approved ports require STARTTLS. The Vendor Portal accepts only an approved combination and stores the username and password. Configure a persistent ASP.NET Core Data Protection key ring accessible to the API instances before saving SMTP credentials. Enter the password again after changing the relay or username. Notifications contain the request reference and portal link. Identity invitations use a separate email provider.

An isolated HTTPS trial with `Identity__AllowRealTrialEmails=true` can set `ClientIntake__Smtp__EnableDevelopmentTest=true` to send a manual authenticated test to the single approved official mailbox. The official address and approved sender must match `ClientIntake__Mailbox` for verification delivery. Enter the mailbox password through Official Email. Enable `ClientIntake__Smtp__EnableOnboardingDelivery=true` to route onboarding codes and activation invitations through that authenticated relay. The Companies page shows queue and relay status. Confirm receipt separately and use the resend action if a code expires or delivery needs review.

Open **Companies → Client users** to invite staff, edit company access, or remove a user's assignment. A role shared across company files stays the same when editing access for an individual file. The **Audit activity** link in the company register opens the vendor audit view filtered to that company.

For test automation that needs a synthetic onboarding account without a paid subscription, run this after verifying its email.

```powershell
dotnet run --project backend/Embm.EFiscal.Api --configuration Release --no-build -- --provision-dev test-owner@example.test
```

Set `Billing__EnableSelfServiceCheckout=true` only when running Development checkout and public registration regression tests. The fixture command operates only in Development against a dedicated loopback eFiscal database. It grants a development subscriber membership without issuing credits. For vendor testing, explicitly set `Identity__EnableLocalVendorLogin=true` for the API and bootstrap process. Supply an operator-selected password as `Identity__LocalVendorPassword` in that bootstrap process. Run the same command with `--bootstrap-local-vendor` and your chosen local admin email, then remove the password variable. [Super Admin Sign In](http://127.0.0.1:5173/admin/sign-in) is separate from [Client Sign In](http://127.0.0.1:5173/sign-in). [BIR Sign In](http://127.0.0.1:5173/bir/sign-in) stays disabled.

Use **Companies → Create Company** to enter the contact and start without a public request. Company Details provides legal profile, branches, and initial master-data imports, with links to permits, numbering, user access, and credits. For existing subscribed accounts, find the subscriber by the verified owner's email. Existing synthetic vendor administrators can receive the onboarding grant with `--grant-local-onboarding-admin` and the credit management grant with `--grant-local-billing-admin`. Browser scenarios use `EFISCAL_PHASE7_VENDOR_EMAIL` and `EFISCAL_PHASE7_VENDOR_PASSWORD`. The client workspace opens an authorized company after sign-in.

From the root, run `dotnet build` and `dotnet test`. Set `EFISCAL_TEST_DB` to a separate loopback PostgreSQL database named `efiscal_test` to run the PostgreSQL integration tests. The tests apply the migration and use uniquely named synthetic records. For Playwright identity tests, set `EFISCAL_DEV_MAILBOX` to the API mailbox directory and set `ConnectionStrings__Efiscal` in the test process to the same development connection. They require a Release API build for the fixture command. From `frontend`, run `npm.cmd run build` for TypeScript and the production build. With both services running and Microsoft Edge installed, run `npm.cmd run test:e2e`. Set `EFISCAL_PREVIEW=1` in the test environment to run against the Vite build preview. Set `EFISCAL_SCREENSHOTS` to an absolute output directory to save browser screenshots. Run `graphify extract . --code-only` from the root to update the local source graph.

In a paid synthetic company, add customers, items, authorized company tax settings and an effective numbering series for each supported document type. Save a platform sender with a `.test` address before using local Save & Send. The Documents workstations calculate and preview in memory. Sales Order Save uses zero credits. A successful development Sales Invoice or Credit Memo Save & Send uses one credit and queues PDF rendering and a private local mailbox delivery. The original PDF is available in the permanent document viewer. Production issuance, live email, accounting connections and BIR submission remain gated.

For authorized company relay testing, configure `CompanySmtp__ApprovedRelays__0__Company`, `__Host`, `__Port`, and `__Sender` under the same indexed prefix, with a separate entry for each permitted tuple. The company administrator enters their SMTP username and password in **Settings → SMTP / Email Configuration**, then tests authentication and sends a test to the configured sender. A successful submission verifies the current SMTP revision. An eligible issued invoice or memo uses that pinned revision and the original PDF. Use a persistent Data Protection key ring and the deployment's outbound network controls.

In the company sender form, choose **Custom SMTP** and select the approved relay for that company. Port 465 uses implicit TLS and port 587 requires STARTTLS. Enter the mailbox credential in the form and save before testing. **Test SMTP connection** checks authentication. **Send SMTP test email** verifies the saved sender after relay acceptance. Use an authorized customer email for Save & Send and check **Email Delivery History** for the outcome. The document remains committed if delivery requires review.

In a paid synthetic company, select Integration Marketplace. Authorize a demo account, bind a company file or store, test the connection and map its fictional customer and item to active company master records. An active connection can retrieve source orders for the Sales Invoice workstation. In the local vendor portal, Universal API Connector Builder can review a specification and publish an approved mock version.

The Connector Builder browser test uses a bootstrapped local vendor account. Set `EFISCAL_PHASE7_VENDOR_EMAIL` and `EFISCAL_PHASE7_VENDOR_PASSWORD` in the test process alongside the existing mailbox and database settings. Use a dedicated synthetic account.

For development synchronization, use a company binding to Development Accounting v2. Create an outbound field mapping, activate its version, and choose it under Synchronization Center for the required document type and branch. The permanent viewer displays confirmed mock identities and attempt history. The vendor workspace exposes published mapping templates, the isolated API sandbox and aggregate monitoring.

See [the master requirements](MASTER_SPEC.md), [progress](PROJECT_PROGRESS.md), and [the API contract](docs/FRONTEND_BACKEND_CONTRACT.md).

## Local continuation on the official checkout

### Production platform administrator

Apply the database migrations and configure HTTPS before enabling `Identity__EnableProductionVendorMfa`. From a private interactive terminal on the API host, run the published API with `--enroll-platform-admin <administrator-email>`. Use the same service account, persistent Data Protection key ring, and local database configuration as the API service. The command asks for a new administrator password, presents the setup key for the operator's authenticator, and verifies an authenticator code before creating the account. Sign in at `/admin/sign-in` with the next code.

After an operator revokes an existing production vendor's authenticator and sessions, run the same command to re-enroll. The command verifies the current eFiscal administrator password and a code from the replacement key. The existing password, account and grants carry forward.

The official local directory is `D:\Projects\EMBM-eFiscal\EMBM-e-Fiscal`. Use this checkout for all commands. An unrelated or unverified server may already occupy 5173; explicitly start this frontend with `npm.cmd run dev -- --port 5174` in that case. Its API proxy still targets 5108. Do not stop an unknown process to free a port.

For PostgreSQL tests, set both `EFISCAL_TEST_DB` and `ConnectionStrings__Efiscal` to the same dedicated loopback `efiscal_test` connection in the test process. This ensures optional database workers are registered during host construction, before fixture configuration overrides. Keep development and test database connections distinct. Run the full browser suite sequentially (`npm.cmd run test:e2e -- --workers=1`) against a fixed build to avoid exhausting shared loopback rate limits. Do not rebuild preview assets while browser tests are running.

The company workspace now includes BIR Reporting Preparation. Authorized administrators can prepare internal evidence for committed invoices/credit memos and validate its integrity with a Development-only synthetic simulation. This is not an official BIR payload, submission or acceptance. Preparation and simulation consume no credits. The forthcoming BIR API, production issuance and live government transmission remain unavailable.

### Phase 10.3 development workspaces

Use BIR Compliance in the client portal to manage company and branch authorization evidence. Owners assign the Regulatory Reviewer role to a different account and select its covered companies. Open a committed Sales Invoice or Credit Memo to view or download its internal structured invoice. Older documents can generate internal JSON from their committed snapshot. Use the Development vendor portal to manage provider evidence, review regulatory sources, and inspect published internal schema versions.

### Free demo and ₱1 checkout test

Set `Billing__EnableSelfServiceCheckout=true` and `Billing__EnableTestOffers=true` in the local Development API process. Apply the database migrations, then open `/pricing`. **Free Demo** activates after synthetic email verification and sign-in. **₱1 Payment Test** opens a PayMongo-hosted sandbox with GCash and card. Both offers include 5,000 Save & Send Credits for one year. The vendor creates the company file after activation.

To enable the hosted checkout, open a local PowerShell prompt and enter the PayMongo test secret for the API process. The credential is entered through the secure prompt.

```powershell
$payMongoTestSecret = Read-Host 'PayMongo test secret key' -AsSecureString
$env:Billing__PayMongo__TestSecretKey = [System.Net.NetworkCredential]::new('', $payMongoTestSecret).Password
$env:Billing__EnableTestOffers = 'true'
$env:Billing__EnableSelfServiceCheckout = 'true'
```

Start the local API from that PowerShell process with the normal Development settings. Use a new `.test` account for each offer. After returning from PayMongo, select **Check payment status**. The API verifies the checkout session and its payment with PayMongo before provisioning the account. Test mode uses simulated funds. [PayMongo hosted checkout](https://docs.paymongo.com/docs/payment-channels-hosted-checkout) · [PayMongo test payment methods](https://docs.paymongo.com/docs/payment-acceptance-testing)

## Codex Cloud development

Use the existing checkout at `/workspace/EMBM-e-Fiscal`. The cloud environment configuration prepares .NET, PostgreSQL, repository dependencies, and local development tools under `/workspace/.efiscal`. On a restored task, source the environment and restart the services. Run the saved install script when the prepared files are missing or dependencies or migrations change. The script uses the npm manifest and lockfile to decide when to run `npm ci`. The .NET SDK handles incremental NuGet restore from project inputs. Stop your API and Vite processes before refreshing build outputs.

From the repository root, start the dedicated loopback PostgreSQL server and API:

```bash
cd /workspace/EMBM-e-Fiscal
bash /workspace/.efiscal/start-postgres.sh
source /workspace/.efiscal/env.sh
dotnet run --project backend/Embm.EFiscal.Api -c Release
```

Use a separate terminal to start Vite:

```bash
cd /workspace/EMBM-e-Fiscal/frontend
source /workspace/.efiscal/env.sh
npm run dev
```

Check the API at `127.0.0.1:5108/api/health` and check that the frontend proxy returns the database-backed catalog at `127.0.0.1:5173/api/billing/catalog`. Run the following from the repository root with PostgreSQL running:

```bash
source /workspace/.efiscal/env.sh
dotnet build Embm.EFiscal.slnx -c Release
dotnet ef migrations has-pending-model-changes --project backend/Embm.EFiscal.Api -c Release --no-build
ConnectionStrings__Efiscal="$EFISCAL_TEST_DB" dotnet test Embm.EFiscal.slnx -c Release --no-build
graphify extract . --code-only
```

The generated Playwright configuration uses system Chromium. For the complete regression, bootstrap a synthetic vendor in the browser test terminal from the repository root after building the Release API:

```bash
source /workspace/.efiscal/env.sh
export EFISCAL_PHASE7_VENDOR_EMAIL="cloud-vendor-$(openssl rand -hex 6)@example.test"
export EFISCAL_PHASE7_VENDOR_PASSWORD="$(openssl rand -hex 32)Aa1!"
Identity__EnableLocalVendorLogin=true Identity__LocalVendorPassword="$EFISCAL_PHASE7_VENDOR_PASSWORD" \
  dotnet run --project backend/Embm.EFiscal.Api -c Release --no-build -- --bootstrap-local-vendor "$EFISCAL_PHASE7_VENDOR_EMAIL"
```

Start the API with `Identity__EnableLocalVendorLogin=true` for the regression. With both services running, continue in the browser test terminal:

```bash
cd frontend
npm run build
npm run test:e2e -- --config TestResults/playwright.cloud.config.ts --workers=1
unset EFISCAL_PHASE7_VENDOR_EMAIL EFISCAL_PHASE7_VENDOR_PASSWORD
```

Restart the API without the local vendor login setting for routine development. Keep fixture credentials out of Git and keep production services disconnected.

Use local Graphify queries for cross-module discovery and direct RTK commands for routine output. Native Git, Playwright, Chromium CDP, and the existing components support the workflow when hosted integrations are unavailable.

For the regulatory presentation, use the isolated fictional workflows in [the BIR development demonstration guide](docs/BIR_DEMONSTRATION.md). A work branch with a different applied EF history needs separate development and test databases. Keep prior database volumes and records available for recovery.
