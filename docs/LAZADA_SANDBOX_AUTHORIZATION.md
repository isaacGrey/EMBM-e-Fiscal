# Lazada Philippines seller authorization pilot

The Lazada marketplace card has a Development-only authorization workflow for assigned Philippine test sellers. The backend exchanges the one-time code at Lazada's `/auth/token/create` endpoint and stores the access and refresh credentials in the existing company credential store with ASP.NET Core Data Protection. The portal shows the seller ID, expiry, and whether refresh is available. This checkpoint covers authorization. Orders, refunds, and Credit Memos require separate provider operations and verification. [Lazada token creation](https://open.lazada.com/apps/doc/api?path=%2Fauth%2Ftoken%2Fcreate) · [Lazada token refresh](https://open.lazada.com/apps/doc/api?path=%2Fauth%2Ftoken%2Frefresh)

## Configure a local Development host

1. Create or select a Lazada Open Platform app in **Testing** status and obtain access to a Philippine test seller. Register an HTTPS callback address you control in the app settings. For the manual pilot, the callback only needs to receive the redirect and leave its address visible in the browser. Use a page without third-party scripts or query-string logging. [Lazada app setup](https://open.lazada.com/apps/doc/doc?docId=108055&nodeId=10433)
2. Set the following configuration in a local secret store or through process environment variables. Use local fixture subscriber and company IDs. The seller ID is Lazada's numeric `seller_id` for the Philippine store. Assign each seller ID once.

| Key | Value |
| --- | --- |
| `LazadaSandbox__Enabled` | `true` to opt in |
| `LazadaSandbox__AppKey` | Lazada Testing app key |
| `LazadaSandbox__AppSecret` | Lazada Testing app secret |
| `LazadaSandbox__CallbackUri` | Exact registered HTTPS callback address without query or fragment |
| `LazadaSandbox__Shops__0__SubscriberId` | Fixture subscriber ID |
| `LazadaSandbox__Shops__0__CompanyId` | Fixture company ID |
| `LazadaSandbox__Shops__0__SellerId` | Assigned Philippine test seller ID |

Use consecutive indexes for additional sellers. Keep the app secret, callback URL returned by Lazada, and tokens in the local workflow. Preserve the local Data Protection key store across app restarts to reopen stored credentials.

## Authorize a seller

1. Sign in to the assigned fixture company and open **Integrations → Marketplace → Lazada Philippines**.
2. Choose your assigned seller and click **Open Lazada authorization**. Sign in and consent on Lazada's site. The portal issues a 30-minute state tied to your user, company, and selected seller. [Lazada seller authorization](https://open.lazada.com/apps/doc/doc?docId=108260&nodeId=10777)
3. Copy the full callback URL from the address bar into the masked **Lazada callback URL** field and click **Exchange code**. eFiscal validates the callback, state, Philippine market and expected seller ID before retaining the authorization. Lazada codes are single-use and expire after 30 minutes.
4. Use **Refresh authorization** when the app supplies a valid refresh token. If refresh expires, authorize again. **Remove local authorization** clears the stored credentials. Revoke app consent in Lazada when provider-side revocation is required.

The pilot requires a Philippine-only token and uses the fixed Lazada authorization host. Live seller onboarding requires separate provider and deployment approval. Never use a production seller account to validate the Development pilot.
