#Requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [uri] $ServiceRoot,

    [Parameter(Mandatory)]
    [ValidateNotNullOrEmpty()]
    [string] $InvoiceNumber,

    [PSCredential] $Credential,

    [switch] $PromptForCredential,

    [string] $ReportPath = 'accountingsuite-invoice-readback.json'
)

$ErrorActionPreference = 'Stop'
$localHttp = $ServiceRoot.Scheme -eq 'http' -and $ServiceRoot.IsLoopback
if ($ServiceRoot.Scheme -ne 'https' -and -not $localHttp) {
    throw 'Use HTTPS, or HTTP loopback on the Windows computer serving OData.'
}
if ($ServiceRoot.UserInfo -or $ServiceRoot.Query -or $ServiceRoot.Fragment) {
    throw 'Enter the OData service root without credentials, query parameters, or a fragment.'
}
if ($Credential -and $PromptForCredential) {
    throw 'Choose either a supplied credential or an interactive credential prompt.'
}
if ($PromptForCredential) {
    $Credential = Get-Credential -Message 'Enter an AccountingSuite OData account with invoice read access.'
    if (-not $Credential) { throw 'The credential prompt was cancelled.' }
}

$root = $ServiceRoot.AbsoluteUri.TrimEnd('/')
if ($root.EndsWith('/$metadata', [StringComparison]::OrdinalIgnoreCase)) {
    $root = $root.Substring(0, $root.Length - '/$metadata'.Length)
}

function Get-ODataRows([string] $Entity, [string] $Filter, [string[]] $Fields, [int] $Top) {
    $query = '$format=json&$filter=' + [uri]::EscapeDataString($Filter) +
        '&$select=' + [uri]::EscapeDataString(($Fields -join ',')) + '&$top=' + $Top
    $request = @{
        Uri = "$root/${Entity}?${query}"
        Method = 'Get'
        Headers = @{ Accept = 'application/json' }
        MaximumRedirection = 0
        TimeoutSec = 25
    }
    if ($Credential) {
        $request.Credential = $Credential
        if ($localHttp -and $PSVersionTable.PSVersion.Major -ge 7) {
            $request.AllowUnencryptedAuthentication = $true
        }
    }
    $result = Invoke-RestMethod @request
    if ($result.PSObject.Properties['value']) {
        if ($result.'odata.nextLink' -or $result.'@odata.nextLink') {
            throw 'The result spans pages. Use a smaller test invoice or restrict invoice visibility.'
        }
        return $result.value
    }
    if ($result.d -and $result.d.PSObject.Properties['results']) {
        if ($result.d.__next) { throw 'The result spans pages. Use a smaller test invoice or restrict invoice visibility.' }
        return $result.d.results
    }
    throw 'The endpoint did not return an OData collection.'
}

$escapedNumber = $InvoiceNumber.Replace("'", "''")
$invoices = @(Get-ODataRows 'Document_SalesInvoice' "Number eq '$escapedNumber'" @(
    'Ref_Key', 'Posted', 'PriceIncludesVAT', 'DiscountLineItems', 'DiscountPercent', 'Discount', 'VATTotal', 'DocumentTotal'
) 2)
if ($invoices.Count -ne 1) {
    throw "Expected one Sales Invoice for the supplied number. Found $($invoices.Count)."
}
$invoice = $invoices[0]
$reference = [guid]::Empty
if (-not [guid]::TryParse($invoice.Ref_Key, [ref] $reference) -or $reference -eq [guid]::Empty) {
    throw 'The invoice response did not provide a usable reference key.'
}

$lineFields = @('LineNumber', 'QtyUnits', 'QtyUM', 'PriceUnits', 'Subtotal', 'DiscountType', 'Discount',
    'DiscountPercent', 'LineTotal', 'VAT', 'LineTotalWithTaxes')
$lines = @(Get-ODataRows 'Document_SalesInvoice_LineItems' "Ref_Key eq guid'$reference'" $lineFields 101 |
    Sort-Object -Property { [long] $_.LineNumber } |
    Select-Object -Property $lineFields)
if ($lines.Count -lt 1 -or $lines.Count -gt 100) {
    throw 'Use a test Sales Invoice containing between 1 and 100 lines.'
}

$report = [ordered]@{
    invoice = $invoice | Select-Object -Property Posted, PriceIncludesVAT, DiscountLineItems, DiscountPercent, Discount,
        VATTotal, DocumentTotal
    lines = $lines
}
$report | ConvertTo-Json -Depth 6 | Out-File -LiteralPath $ReportPath -Encoding utf8 -NoClobber
Write-Output "Saved $($lines.Count) line(s) and invoice totals to $ReportPath."
