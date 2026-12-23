# Shopee Philippines sandbox sales sync

eFiscal reads authorized Philippine shop orders and refunds. The seller dashboard shows order counts, statuses, and paid order value in PHP before refunds and marketplace fees. Paid order value uses the Shopee order total where Shopee reports a payment timestamp and the order is still active. Import and review use zero credits. Credit Memo issuance uses the existing manual Save & Send flow and normal credit rules.

The affiliate campaign endpoint lists promoted products. For seller sales, the adapter uses `v2.shop.get_shop_info` to confirm region and `v2.order.get_order_list` and `v2.order.get_order_detail` to read orders from Shopee's fixed sandbox host. [Affiliate campaign reference](https://open.shopee.com/documents/v2/v2.ams.get_open_campaign_added_product?module=127&type=1) · [Seller order API reference](https://pkg.go.dev/github.com/wjp-letgo/letgo/x/api/shopee/order)

## Configure a local pilot

Use an ASP.NET Core Development host with fixture companies and Shopee-authorized Philippine sandbox shops. Set these values in a local secret store or process environment. Keep tokens and the partner key out of chat, tracked files, and logs.

| Configuration key | Value |
| --- | --- |
| `ShopeeSandbox__Enabled` | `true` to opt in |
| `ShopeeSandbox__PartnerId` | Sandbox app partner ID |
| `ShopeeSandbox__PartnerKey` | Sandbox app partner key |
| `ShopeeSandbox__AutoSyncMinutes` | Defaults to `5`. Use `0` for manual sync only |
| `ShopeeSandbox__SyncRefunds` | Defaults to `true`. Use `false` for order-only sync if the sandbox app lacks Returns access |
| `ShopeeSandbox__Shops__0__SubscriberId` | Active fixture subscriber |
| `ShopeeSandbox__Shops__0__CompanyId` | Authorized company within that subscriber |
| `ShopeeSandbox__Shops__0__ShopId` | Numeric sandbox shop ID |
| `ShopeeSandbox__Shops__0__Name` | Shop name for the dashboard |
| `ShopeeSandbox__Shops__0__AccessToken` | Access token issued for that shop |

Use successive indexes for additional shops. Assign each shop ID once. Replace expired tokens in the local secret store and restart the configured host. This pilot uses operator-provisioned tokens. Seller self-service authorization and automatic token renewal require a separate checkpoint.

From the local client portal, open **Integrations → Marketplace → Shopee → Seller sales dashboard**. Automatic sync checks new or updated orders and updated returns over the last seven Manila calendar dates. It runs at startup and then at the configured interval. Use **Sync orders and refunds** for an earlier range of up to 15 days at a time. Refund results use the return update date and include refunds for older orders. eFiscal retrieves the original order for each return and ignores repeated unchanged results. [Shopee Returns API guide](https://kgcang.com/library/doc/sources%2Fshopee%2Fprofile.shopee.developer_guide%2Fapi-guidelines-and-flows%2F%E9%80%80%E8%B4%A7%E9%80%80%E6%AC%BE%E7%AE%A1%E7%90%86)

## Review a refund and issue a Credit Memo

1. For a manually entered Shopee Sales Invoice, copy the order's **Invoice external reference** into the Sales Invoice's **Terms & references → Additional references → External reference** before posting. The reference includes both the Shopee shop ID and order number. An invoice already committed with the source order link matches directly.
2. In **Refunds**, open **Review Credit Memo** for a paid refund. eFiscal requires one matching posted invoice for the same company and shop. A missing or ambiguous match needs review before the refund can be used in this flow.
3. Review the returned SKUs and quantities. eFiscal prefills amount adjustments only when each returned SKU matches a distinct original invoice line and the line amounts add up to the Shopee refund. Otherwise, select the original lines and enter the adjustment amount or quantity. eFiscal uses the invoice's committed tax and discount terms. The Credit Memo's gross total must equal the refund and stay within the invoice's remaining creditable value. Review fees, vouchers, and other differences before issuing.
4. Choose **Save & Send** and confirm. The Credit Memo retains the original invoice link and the Shopee return number. Reopening that refund shows the existing Credit Memo.

Production activation requires official Shopee Philippines authorization and verified Orders and Returns scopes. Before release, validate the adapter with two authorized sandbox shops and verify seller consent, token renewal and revocation, and payout and refund data.
