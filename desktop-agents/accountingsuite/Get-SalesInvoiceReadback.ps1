#Requires -Version 5.1
[CmdletBinding(DefaultParameterSetName = 'ByNumber', SupportsShouldProcess)]
param(
    [Parameter(Mandatory)]
    [uri] $ServiceRoot,

    [Parameter(Mandatory, ParameterSetName = 'ByNumber')]
    [ValidateNotNullOrEmpty()]
    [string] $InvoiceNumber,

    [Parameter(Mandatory, ParameterSetName = 'Pilot')]
    [guid] $PilotReference,

    [Parameter(ParameterSetName = 'Pilot')]
    [switch] $PostPilot,

    [PSCredential] $Credential,

    [switch] $PromptForCredential,

    [string] $ReportPath = 'accountingsuite-invoice-readback.json'
)

$ErrorActionPreference = 'Stop'
$pilot = $PSCmdlet.ParameterSetName -eq 'Pilot'
if ($pilot -and $PilotReference -eq [guid]::Empty) {
    throw 'Supply the stable eFiscal reference for the synthetic pilot invoice.'
}
if ($PostPilot -and -not $ServiceRoot.IsLoopback) {
    throw 'Pilot posting requires a loopback test publication.'
}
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
    $response = $client.GetAsync("$root/${Entity}?${query}").GetAwaiter().GetResult()
    try {
        if (-not $response.IsSuccessStatusCode) { throw "OData read returned HTTP $([int] $response.StatusCode)." }
        $result = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult() | ConvertFrom-Json
    } finally {
        $response.Dispose()
    }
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

function Get-InvoiceSnapshot {
    $invoiceFields = @('Posted', 'PriceIncludesVAT', 'DiscountLineItems', 'DiscountPercent', 'Discount', 'VATTotal', 'DocumentTotal')
    $lookupFields = @('Ref_Key', 'Number') + $invoiceFields
    if ($pilot) {
        $externalReference = $PilotReference.ToString('N')
        $providerReference = $externalReference.Substring(0, 20)
        $lookupFields += @('RefNum', 'Memo', 'DeletionMark')
        $filter = "RefNum eq '$providerReference'"
    } else {
        $escapedNumber = $InvoiceNumber.Replace("'", "''")
        $filter = "Number eq '$escapedNumber'"
    }
    $invoices = @(Get-ODataRows 'Document_SalesInvoice' $filter $lookupFields 2)
    if ($invoices.Count -ne 1) {
        throw "Expected one matching Sales Invoice. Found $($invoices.Count)."
    }
    $invoice = $invoices[0]
    $reference = [guid]::Empty
    if (-not [guid]::TryParse($invoice.Ref_Key, [ref] $reference) -or $reference -eq [guid]::Empty) {
        throw 'The invoice response did not provide a usable reference key.'
    }
    if ($pilot -and ($invoice.RefNum -cne $providerReference -or $invoice.Memo -cne "EMBM eFiscal:${externalReference}" -or
        $invoice.DeletionMark -isnot [bool] -or
        $invoice.DeletionMark -or $invoice.Posted -isnot [bool] -or [string]::IsNullOrWhiteSpace($invoice.Number))) {
        throw 'The pilot invoice has an invalid reference, number, deletion flag, or posting state.'
    }

    $lineFields = @('LineNumber', 'QtyUnits', 'QtyUM', 'PriceUnits', 'Subtotal', 'DiscountType', 'Discount',
        'DiscountPercent', 'LineTotal', 'VAT', 'LineTotalWithTaxes')
    $lines = @(Get-ODataRows 'Document_SalesInvoice_LineItems' "Ref_Key eq guid'$reference'" ($lineFields + 'Ref_Key') 101)
    if ($lines.Count -lt 1 -or $lines.Count -gt 100) {
        throw 'Use a test Sales Invoice containing between 1 and 100 lines.'
    }
    if (@($lines | Where-Object { $_.Ref_Key -ne $reference.ToString() }).Count -gt 0) {
        throw 'The provider returned lines for another invoice.'
    }
    return @{
        Key = $reference
        Number = $invoice.Number
        Invoice = $invoice | Select-Object -Property $invoiceFields
        Lines = @($lines | Sort-Object -Property { [long] $_.LineNumber } | Select-Object -Property $lineFields)
    }
}

function Assert-PilotAmounts($Snapshot) {
    $invoice = $Snapshot.Invoice
    $line = $Snapshot.Lines[0]
    if ($Snapshot.Lines.Count -ne 1 -or $invoice.PriceIncludesVAT -isnot [bool] -or $invoice.PriceIncludesVAT -or
        $invoice.DiscountLineItems -isnot [bool] -or -not $invoice.DiscountLineItems -or
        [decimal] $invoice.VATTotal -ne 11.40 -or [decimal] $invoice.DocumentTotal -ne 106.40 -or
        [decimal] $line.QtyUnits -ne 1 -or [decimal] $line.QtyUM -ne 1 -or
        [decimal] $line.PriceUnits -ne 100 -or [decimal] $line.Subtotal -ne 100 -or
        $line.DiscountType -ne 'Percent' -or [decimal] $line.DiscountPercent -ne 5 -or [decimal] $line.Discount -ne 5 -or
        [decimal] $line.LineTotal -ne 95 -or [decimal] $line.VAT -ne 11.40 -or [decimal] $line.LineTotalWithTaxes -ne 106.40) {
        throw 'Readback does not match the synthetic one-line 5% discount pilot.'
    }
}

if (Test-Path -LiteralPath $ReportPath) { throw 'Choose a new report path.' }
Add-Type -AssemblyName System.Net.Http
$handler = [System.Net.Http.HttpClientHandler]::new()
$handler.AllowAutoRedirect = $false
$handler.UseCookies = $false
$handler.UseProxy = -not $ServiceRoot.IsLoopback
if ($Credential) { $handler.Credentials = $Credential.GetNetworkCredential() }
$client = [System.Net.Http.HttpClient]::new($handler)
try {
    $client.Timeout = [TimeSpan]::FromSeconds(25)
    $client.MaxResponseContentBufferSize = 8388608
    $client.DefaultRequestHeaders.Accept.ParseAdd('application/json')
    $snapshot = Get-InvoiceSnapshot
    if ($pilot) { Assert-PilotAmounts $snapshot }
    if ($PostPilot -and -not $snapshot.Invoice.Posted -and
        $PSCmdlet.ShouldProcess('the matching draft in the loopback test infobase', 'Post synthetic Sales Invoice')) {
        $postStatus = 'no HTTP response'
        try {
            $postAddress = "$root/Document_SalesInvoice(guid'$($snapshot.Key)')/Post?PostingModeOperational=false"
            $response = $client.PostAsync($postAddress, $null).GetAwaiter().GetResult()
            try { $postStatus = "HTTP $([int] $response.StatusCode)" } finally { $response.Dispose() }
        } catch [System.Net.Http.HttpRequestException], [System.OperationCanceledException] {
            Write-Verbose 'The posting response was unavailable. Checking the stored invoice.'
        }
        try { $readback = Get-InvoiceSnapshot } catch {
            throw "Posting returned $postStatus and independent readback failed. Run readback without posting before retrying."
        }
        if ($readback.Key -ne $snapshot.Key -or $readback.Number -cne $snapshot.Number -or -not $readback.Invoice.Posted) {
            throw "Posting returned $postStatus and the same posted invoice could not be verified. Review the draft and provider diagnostics."
        }
        Assert-PilotAmounts $readback
        $snapshot = $readback
    }
    $report = [ordered]@{ invoice = $snapshot.Invoice; lines = $snapshot.Lines }
    $report | ConvertTo-Json -Depth 6 | Out-File -LiteralPath $ReportPath -Encoding utf8 -NoClobber
    Write-Output "Saved $($snapshot.Lines.Count) line(s) and invoice totals to $ReportPath."
} finally {
    $client.Dispose()
}
