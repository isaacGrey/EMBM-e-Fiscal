# TikTok Shop Development Shop pilot

The pilot reads Philippine TikTok Development Shops from configured eFiscal development companies. Both the host and subscriber must be in Development. The production marketplace entry remains subject to partner approval. Use TikTok Partner Center to create or identify the sandbox SaaS app, authorize two Development Shops, and verify these app scopes:

- Shop Authorized Information
- Order Information
- Return & Refund Basic

Use the local secret provider for these settings. Never commit app secrets, tokens, shop identifiers or company identifiers.

| Configuration key | Value |
| --- | --- |
| TikTokSandbox:Enabled | true on the isolated Development host |
| TikTokSandbox:AutoSyncMinutes | Minutes between automatic runs, from 1 to 60. Defaults to 5. Set to 0 to use manual sync only. |
| TikTokSandbox:AppKey | Sandbox app key |
| TikTokSandbox:AppSecret | Sandbox app secret |
| TikTokSandbox:Shops:0:SubscriberId | eFiscal fixture subscriber ID |
| TikTokSandbox:Shops:0:CompanyId | eFiscal fixture company ID |
| TikTokSandbox:Shops:0:ShopId | ID returned by Get Authorized Shops for the Philippine sandbox seller |
| TikTokSandbox:Shops:0:Name | Label shown in the company dashboard |
| TikTokSandbox:Shops:0:AccessToken | Seller sandbox access token with the required scopes |

Repeat the shop settings at index 1 for the second seller. A shop ID can appear only once across these bindings. Use configuration keys separated by double underscores for environment variables. The sandbox uses operator-provisioned access tokens. Renew them in the secret provider when they expire. eFiscal verifies the authorized Philippine shop and obtains its shop cipher before every sync.

Sign into each company separately, then open **Integrations → TikTok Shop Philippines → Seller sales dashboard**. Select the shop and a Manila business date range of up to 31 days. Sync orders and refunds, then repeat the same sync. Confirm the second run counts existing orders, and check that a refund appears under its original order. Use a shorter range if TikTok exceeds the pilot page limit. Refunds for orders outside the selected range are fetched with their original order and appear in the report for that original order's date.

Automatic sync starts when the Development API starts and checks the last seven Manila business dates on each run, including order and refund updates. A failed shop is retried on the next run. The dashboard shows the cadence and the last successful sync. **Sync orders and refunds** stays available for immediate refreshes and for older date ranges after extended downtime. Automatic and manual sync share the same company-scoped import and never use Save & Send Credits.

The report separates paid order value from completed refund count. The pilot stores order identifiers, dates, status, PHP totals and refund identifiers and statuses. It does not store buyer contact details or issue documents. Consent callbacks, automatic token refresh, webhook processing, payout reconciliation, SKU mapping and invoice or Credit Memo issuance from TikTok data require additional sandbox and provider review before production activation.

The live sandbox check confirmed one order per shop, zero duplicate orders after repeat sync, a completed refund linked to Seller A's original order, and no refunds for Seller B. Each company was denied access to the other company's report and sync operation.

- [TikTok Development Shop testing](https://partner.tiktokshop.com/docv2/page/64f1998564ed2e0295f3d87d)
- [Get Authorized Shops](https://partner.tiktokshop.com/docv2/page/6507ead7b99d5302be949ba9)
- [Get Order List](https://partner.tiktokshop.com/docv2/page/get-order-list-202309)
- [Search Returns](https://partner.tiktokshop.com/docv2/page/search-returns-202610)
