# Design system

The shared lockup is **EMBM EFiscal powered by AccountingSuite**. It uses the supplied eFiscal artwork in the browser icon and its symbol alongside the text attribution in site and portal headers. Use the independent blue and neutral palette from `frontend/src/styles.css`. Deep blue (#182B46) anchors footer surfaces. Action blue (#2458A5) and its tint (#EAF1FC) identify buttons and selected navigation. Working surfaces use white and #F5F7FA, with #E2E8F0 borders and #14243B text. Keep the self-hosted Plus Jakarta Sans and Inter. Use tabular PHP amounts.

`components/ui.tsx` provides the customized shadcn-style button, Radix dialog, card, badge, input, select, labeled field, responsive table, money display, and loading, error, and empty states. Cards and controls use an 8px radius. Use the shared focus indicator and semantic headings and landmarks. `components/public-layout.tsx` owns public navigation, brand, and footer. `components/public-content.tsx` shares the product sections between the homepage and dedicated public routes. `pages/portals.tsx` shares the sidebar and header between portal variants. The public homepage presents the invoicing workflow. Company dashboards require sign-in and display authorized company data.

`frontend/src/public-pages.css` extends the existing tokens for the public page intro, plan cards, comparison tables, billing radio group, and registration layout. The pricing estimator shares labeled fields and live result announcements across Home and Pricing. Registration uses inline field errors, a shared password visibility control, and the existing accessible dialog for development terms. The signed-in workspace uses the existing sidebar, shared inputs and selects, status indicators, and a responsive step indicator for company onboarding.

## Document workstations and records

Use the existing workspace shell and responsive grid for company-scoped forms and registers. Keep document lines, calculated totals and the final action in separate sections. Use a confirmation dialog for Save & Send and place the official number in the permanent viewer after commitment. Allow wide tables to scroll within their labelled regions. Keep source references, the original PDF and independent accounting, delivery and regulatory statuses visible in the record. Identify previews as not issued. Display production authorization status in the local workspace.

Place Document date at the trailing edge of the transaction header. Give shipping and billing addresses, remarks and adjustment reasons full-width rows below the shorter fields.

At phone widths, the client workspace uses a bottom bar for Dashboard, Sales and Master Data. More opens a dismissible sheet using the same permission checks as the desktop sidebar. The sales registers switch from tables to tappable cards and keep search, filters, sort and Excel export. Hide the bottom bar while entering a document so the sticky transaction total and posting controls have room. Keep the register link available throughout entry.

Keep the editable line grid compact on large screens. Use labeled line cards on smaller screens, with the item first and a disclosure for the optional memo and accounting dimensions. Use tappable source cards on phones so an encoder can choose an order or invoice without scrolling a table sideways. Give touch controls room, keep form text readable, and allow for phone safe areas. After a master data dialog closes, restore focus to the button that opened it, including on browsers that do not focus buttons on pointer taps.

Use field-level validation with the affected line or value. For session, access, connection, throttling and service failures, explain what happened and what the user can do. Keep raw status codes and server diagnostics out of the message. To exercise the responsive workspace on additional browser engines, install Chromium, Firefox and WebKit with Playwright and run the workspace test with `EFISCAL_PREVIEW=1` and `EFISCAL_CROSS_BROWSER=1` from the frontend directory.

## Connect workspace

The Integration Marketplace attaches its category tabs to the catalog panel, with search inside the active tab. Cards and connection guides share provider artwork bundled with the frontend. Keep provider names visible and preserve the original artwork proportions. Use generic marks for providers without cleared artwork and for custom connectors. Connector details keep provider requirements and configuration actions visible. Company and store bindings use the same scoped wizard and separate test, mapping and activation actions. Wide review tables scroll inside labelled regions.

Marketplace artwork sources are [AccountingSuite collateral](https://accountingsuite.io/collateral/), [AutoCount](https://www.autocountsoft.com/), [Intuit QuickBooks press assets](https://www.intuit.com/company/press-room/logos/), [Sea’s Shopee brand listing](https://www.sea.com/), and [Lazada Group](https://group.lazada.com/en/). MYOB and TikTok Shop use generic marks pending artwork clearance for this marketplace. See the [MYOB developer logo guidelines](https://developer.myob.com/program/myob-developer-logos/) and [TikTok Shop brand terms](https://seller-us.tiktok.com/university/essay?knowledge_id=879518449731341).


## Phase 8 mapping and synchronization

Mapping tables label the scope, type, required status and transformation for each field. Protected fiscal values have read-only rules. Wide tables scroll horizontally within a labelled region. Mapping previews and synchronization details use compact status labels, show validation before activation, and separate confirmed external identities from eFiscal document numbers.


### Client transaction workspace

The authenticated client shell shares the public palette. Group document registers under Sales. Keep Overview, Master Data and Reconciliation directly accessible. Integrations groups Accounting Software, BIR, E-commerce and Connection Activity with the existing catalog and mapping tools. BIR Compliance links to preparation, authorization and related evidence. Subscription and Settings retain commercial and company administration controls. Show links only when the corresponding workspace grants permit access. Frequent transactions remain available from the company header across viewport sizes.

Each Sales card opens its document list. Place the plus action for a new transaction on the list and show it when the active role can create that document. Use a table with search, filters, and sortable column headings. The document link covers the full row and remains keyboard accessible. Excel exports use the same filters and sort order as the list, with the existing export grant and row limit.

In the transaction registers, align searchable references and native dropdowns with the other filter inputs. Keep the customer filter searchable and label its unfiltered state All customers.

Master Data groups available file actions under Import & Export. The Import dialog lets the user generate the module’s Excel template or select a file for validation. CSV and Excel exports are available from the menu when authorized.

In the customer editor, let Billing and Shipping each follow the Registered address while the form is open. Save the resulting address text with the record.

Group Customer Groups under Customers, Item Categories under Items and Services, and Withholding references under EWT. Transaction entry puts the remove control first and includes Memo, Project, Department, Location, and Accounting account in the line grid. On narrow screens the same controls appear in labeled rows. Show eligibility evidence when the selected tax or discount needs it. Keep payment terms accessible and group optional source references and document-wide discounts under Terms & references.

The Dimensions & fields tab provides scoped dimension setup and custom field creation. Customers and Items can also define their own fields from Master Data. Detailed custom reports and Excel can include these fields using saved transaction snapshots. Line values are combined in line order in each document row. Customer values on older documents may be blank when the original snapshot did not capture them.

Dashboard chart choices are stored per signed-in user and company in the current browser. The dashboard supports Manila calendar quarters, custom dates and the branch filter. Chart and audit links carry their applicable filters into the report workspace.

Place the shared Company File and workspace Branch selectors at the top of the sidebar. The active company carries across modules. Show its name in the header when navigation is closed. Label the transaction's own posting branch Document branch.

The shared editor puts the customer, date, document branch, and currency in a compact header above the item grid. Show eligible Sales Order references for invoices and the original invoice and adjustment fields for Credit Memos. Start on Items and place optional Terms & references, Tax & discounts, and Delivery controls in nearby tabs when applicable. Keep entered values when switching tabs. On wide screens align the line number, item, quantity, unit, unit price, discount, tax group, and amount. Stack the same fields with visible labels on narrow screens.

Refresh server-calculated amounts after a short pause in input. Display the latest item amounts, applied discounts, VAT, withholding, and amount due. Use two decimal places for calculated screen values and preserve entered quantity and price precision. Keep the manual recalculation action available for a review after setup changes. Final Save or Save & Send requests a calculation if needed. Use the Save & Send confirmation for invoices and memos and give the user access to the PDF before commitment. Report drill-down opens the committed viewer with read-only controls. The workspace Appearance control sets the palette, font and text size for the signed-in account in the current browser. The default palette uses blue-gray surfaces and restrained blue accents.

Keep the transaction header and item grid full width. Place transaction totals below the entry tabs and align them to the right on wider workstations. Fiscal setup links open separately so the entry stays available. Show remaining quantity and creditable amount next to each source line. Put related committed documents directly above the stored line values so users can follow the order, invoice and memo.

In Sales Invoices and Credit Memos, place the customer selector before the source document selector. List eligible orders or invoices for the selected customer by number and date. Changing the customer clears a linked source and its lines. Keep the direct invoice workflow available and carry the selected source number into the permanent record.

Vendor onboarding starts each of the three document series at a minimum of six digits. Enter the approved invoice PTI in the same wizard when available. The vendor company register opens the PTI and numbering editors. The client transaction link opens a read-only view for the current document type, branch and date. Recheck numbering from the review panel after a vendor publishes a change. The server assigns the actual number at commitment and checks it against the configured permit.

Sales Invoices keep buyer-confirmed CWT, ID and signature in the Tax & discounts tab. Show the applied CWT in review totals. Use the separate tax group control on each line for VAT and related tax classification. The ID and signature appear together on the PDF.


## Platform and regulator navigation

Use a vendor workspace sidebar on desktop and a scrollable navigation strip on narrow screens. Lead with Dashboard, Connection Requests, Companies, Client User Access, and Client Credits. Give frequently used API and BIR tools their own entries, with secondary tools grouped within the active workspace. Dashboard totals come from server monitoring. Place company setup and owner invitations next to their company context. Use scoped company names in the BIR portal and keep technical evidence in labelled, scrollable details. Preserve the customer’s original branding in document PDFs and delivery.

In vendor company setup, use the branch checkbox to identify companies with additional locations. For a single-location company, capture the head office for transactions and omit the client’s Branches tab. Show Branches to authorized clients when the vendor selects the checkbox or adds a branch later.

In Super Admin, use Companies or Connection Requests to add and edit records. Delete moves records to the corresponding Deleted view, where Restore returns them to the active register. Deleting a company pauses new document posting and preserves its issued records. Client User Access opens directly from the company directory and lists existing eligible users on the same subscriber account for reuse. Removing a user revokes the company assignment and retains the identity for audit history. When Official Email is the only available platform tool, open it directly from Platform Administration.

Group platform VAT, withholding, discount, and shared invoice settings in Fiscal Defaults. Show the published revision, label the pending choices, and provide a fictional PDF preview before publishing.

In Client Credits, show each client's billing mode and allow billing administrators to set the PHP rate per posted Sales Invoice. Show invoice count and usage total by Philippine calendar month or year. Use the same review panel and confirmation dialog to show the charge before posting. In the client Company Audit Trail, support date, activity, user and transaction searches, link events to the original records and open request details on demand. The Excel action exports the filtered results across pages for authorized users, up to 1,000 events.

Use counts and document-type or currency-specific totals in the company dashboard. Recent document rows link to posted records. Charts have a scrollable data table, and the report builder keeps the filters, layout, and result actions in separate cards. Vendor dashboard charts summarize onboarding and connector status across the platform.

Place the chart chooser above the selected company dashboard charts, followed by the date and branch filters. Offer bar and line views and a data table. Use posted amounts for sales, discounts, credit memos, and VAT, with a reporting currency for monetary charts. The audit chart sums Manila-month activity under the same permissions, date range, and branch scope as the audit trail.

The client shell displays the fixed company name, current credit balance, and the signed-in user’s account menu. Sales links directly to the Sales Order, Sales Invoice, and Credit Memo entry and register choices. Keep the line grid dense, use searchable controls for permitted references, and place multiline remarks and adjustment explanations below the grid. Use the report workspace for named report categories, right-aligned numbers, per-currency grand totals, and drill-down to the committed viewer. Keep print and export actions in the results area. On small screens, scroll tables within their labelled regions and keep navigation collapsible.

Use the username menu for personal profile, password and security, appearance, and sign-out. Reuse the shared modal for profile and record forms, guide focus back to the opening control, and prioritize record identity and required fields before additional details. Expose connection tools in the company workspace as the applicable connector becomes available. Place date and branch filters above financial measures. Label currency and preserve the distinction between invoiced sales and Sales Orders. Make the Audit Trail show a readable action and open the allowlisted change values in the event dialog.

Keep the invoice's fixed fields in their shared layout. The vendor can insert approved variables in the note above the line table or the additional footer. Offer both dragging and click-to-insert. In Sales Invoice and Credit Memo delivery options, start a personalized email with the selected template body and show the rendered message through Preview email.

Use the eFiscal artwork on the vendor’s built-in invoice sample PDFs. Company previews and issued PDFs use the company’s own uploaded logo when present.
