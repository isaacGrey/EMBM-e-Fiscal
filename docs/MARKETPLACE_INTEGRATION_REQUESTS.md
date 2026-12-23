# Request a marketplace integration

1. In the client workspace, open **Integrations → Marketplace** for the company using the integration.
2. Choose **Accounting** or **E-commerce**. Open **Connection guide** on the provider card to see prerequisites and setup steps.
3. Select **Request integration**. The status shows **Pending approval**. The request is for the selected company and connector. If EMBM declines it, the company can submit it again.
4. After approval, follow the guide for the available setup. Production use still depends on the provider, deployment and capability approvals for that connector.

## Review requests as Super Admin

Open **Integration Requests** from the Super Admin sidebar. Check the company and integration before choosing **Approve** or **Decline**. The **Request status** filter shows previous decisions. Review requires the company onboarding permission and follows the workspace’s development or production boundary.

The approval check applies to the company and connector at the API and runtime. It covers authorization, connection binding, AccountingSuite bridge access and marketplace sales workers. Requests and decisions are recorded in the audit trail. Public company onboarding requests are managed in **Connection Requests**.

Apply the `MarketplaceIntegrationApprovals` database migration before updating the application. Existing connection settings and records remain stored. Each existing company connection needs an approved marketplace request before resuming connector operations.
