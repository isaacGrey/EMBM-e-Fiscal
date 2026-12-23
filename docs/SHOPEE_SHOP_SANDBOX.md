# Shopee Philippines sandbox sales sync

eFiscal reads authorized Philippine shop orders and records them as marketplace source orders. The seller dashboard shows order counts, statuses, and paid order value in PHP. Paid order value uses Shopee's order total where Shopee reports a payment timestamp and the order is not cancelled. It is before refunds and marketplace fees. This pilot does not reconcile refunds, payouts or fees, issue fiscal documents, consume credits, or transmit to BIR.

The affiliate campaign endpoint lists promoted products. For seller sales, the adapter uses `v2.shop.get_shop_info` to confirm region and `v2.order.get_order_list` and `v2.order.get_order_detail` to read orders from Shopee's fixed sandbox host. [Affiliate campaign reference](https://open.shopee.com/documents/v2/v2.ams.get_open_campaign_added_product?module=127&type=1) · [Seller order API reference](https://pkg.go.dev/github.com/wjp-letgo/letgo/x/api/shopee/order)

## Configure a local pilot

Use an ASP.NET Core Development host with fixture companies and Shopee-authorized Philippine sandbox shops. Set these values in a local secret store or process environment. Keep tokens and the partner key out of chat, tracked files, and logs.

| Configuration key | Value |
| --- | --- |
| `ShopeeSandbox__Enabled` | `true` to opt in |
| `ShopeeSandbox__PartnerId` | Sandbox app partner ID |
| `ShopeeSandbox__PartnerKey` | Sandbox app partner key |
| `ShopeeSandbox__AutoSyncMinutes` | Defaults to `5`. Use `0` for manual sync only |
| `ShopeeSandbox__Shops__0__SubscriberId` | Active fixture subscriber |
| `ShopeeSandbox__Shops__0__CompanyId` | Authorized company within that subscriber |
| `ShopeeSandbox__Shops__0__ShopId` | Numeric sandbox shop ID |
| `ShopeeSandbox__Shops__0__Name` | Shop name for the dashboard |
| `ShopeeSandbox__Shops__0__AccessToken` | Access token issued for that shop |

Use successive indexes for additional shops. Assign each shop ID once. Replace expired tokens in the local secret store and restart the configured host. This pilot uses operator-provisioned tokens. Seller self-service authorization and automatic token renewal require a separate checkpoint.

From the local client portal, open **Integrations → Marketplace → Shopee → Seller sales dashboard**. Automatic sync checks orders created or updated in the last seven Manila calendar dates at startup and then at the configured interval. Use **Sync orders** for an earlier range of up to 15 days at a time. The dashboard can display a range of up to 31 days. Existing source orders retain their IDs and repeated unchanged reads create no new observations. One shop's IDs and results are scoped to its company and connection.

Production activation requires official Shopee Philippines authorization and verified seller order scopes. Before release, validate the adapter with authorized sandbox shops and verify seller consent, token renewal and revocation, and the supported payout and refund data.
