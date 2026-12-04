#Requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [uri] $ServiceRoot,

    [PSCredential] $Credential,

    [switch] $PromptForCredential,

    [string] $ReportPath = 'accountingsuite-odata-metadata.json'
)

$ErrorActionPreference = 'Stop'
if ($ServiceRoot.Scheme -ne 'https' -and -not ($ServiceRoot.Scheme -eq 'http' -and $ServiceRoot.IsLoopback)) {
    throw 'Use HTTPS, or HTTP on the Windows computer hosting OData via a loopback address.'
}
if ($ServiceRoot.UserInfo -or $ServiceRoot.Query -or $ServiceRoot.Fragment) {
    throw 'Enter the OData service root without credentials, query parameters, or a fragment.'
}
if ($Credential -and $PromptForCredential) {
    throw 'Choose either a supplied credential or an interactive credential prompt.'
}

$serviceAddress = $ServiceRoot.AbsoluteUri.TrimEnd('/')
if ($serviceAddress.EndsWith('/$metadata', [StringComparison]::OrdinalIgnoreCase)) {
    $metadataAddress = $serviceAddress
} else {
    $metadataAddress = $serviceAddress + '/$metadata'
}

Add-Type -AssemblyName System.Net.Http
$handler = [System.Net.Http.HttpClientHandler]::new()
$handler.AllowAutoRedirect = $false
$handler.UseCookies = $false
$handler.UseProxy = -not $ServiceRoot.IsLoopback
$client = [System.Net.Http.HttpClient]::new($handler)
try {
    if ($PromptForCredential) {
        $Credential = Get-Credential -Message 'Enter your approved AccountingSuite OData account.'
        if (-not $Credential) { throw 'The credential prompt was cancelled.' }
    }
    if ($Credential) { $handler.Credentials = $Credential.GetNetworkCredential() }
    $client.Timeout = [TimeSpan]::FromSeconds(25)
    $client.MaxResponseContentBufferSize = 8388608
    $client.DefaultRequestHeaders.Accept.ParseAdd('application/xml')

    $response = $client.GetAsync($metadataAddress).GetAwaiter().GetResult()
    try {
        if (-not $response.IsSuccessStatusCode) {
            $status = [int] $response.StatusCode
            throw "OData metadata returned HTTP $status. Check the publication URL and the account's metadata access."
        }
        $xmlSettings = [System.Xml.XmlReaderSettings]::new()
        $xmlSettings.DtdProcessing = [System.Xml.DtdProcessing]::Prohibit
        $xmlSettings.XmlResolver = $null
        $xmlSettings.MaxCharactersInDocument = 8388608
        $stream = $response.Content.ReadAsStreamAsync().GetAwaiter().GetResult()
        $reader = [System.Xml.XmlReader]::Create($stream, $xmlSettings)
        try {
            $metadata = [System.Xml.XmlDocument]::new()
            $metadata.XmlResolver = $null
            $metadata.Load($reader)
        } finally {
            $reader.Dispose()
        }
    } finally {
        $response.Dispose()
    }
} finally {
    $client.Dispose()
}

$schemas = $metadata.SelectNodes("/*[local-name()='Edmx']/*[local-name()='DataServices']/*[local-name()='Schema']")
if ($schemas.Count -eq 0) { throw 'The response does not contain an OData EDMX schema.' }

function Get-EdmMember($Node) {
    $member = [ordered]@{
        name = $Node.GetAttribute('Name')
        type = $Node.GetAttribute('Type')
    }
    foreach ($attribute in @('Nullable', 'Precision', 'Scale', 'MaxLength', 'Relationship', 'FromRole', 'ToRole')) {
        if ($Node.HasAttribute($attribute)) { $member[$attribute] = $Node.GetAttribute($attribute) }
    }
    $member
}

$resourceSets = @(
    foreach ($schema in $schemas) {
        foreach ($set in $schema.SelectNodes("./*[local-name()='EntityContainer']/*[local-name()='EntitySet']")) {
            [ordered]@{
                name = $set.GetAttribute('Name')
                type = $set.GetAttribute('EntityType')
            }
        }
    }
)
$types = @(
    foreach ($schema in $schemas) {
        $namespace = $schema.GetAttribute('Namespace')
        foreach ($type in $schema.SelectNodes("./*[local-name()='EntityType' or local-name()='ComplexType']")) {
            [ordered]@{
                name = $namespace + '.' + $type.GetAttribute('Name')
                baseType = $type.GetAttribute('BaseType')
                keys = @($type.SelectNodes("./*[local-name()='Key']/*[local-name()='PropertyRef']") | ForEach-Object { $_.GetAttribute('Name') })
                properties = @($type.SelectNodes("./*[local-name()='Property' or local-name()='NavigationProperty']") | ForEach-Object { Get-EdmMember $_ })
            }
        }
    }
)
$associations = @(
    foreach ($schema in $schemas) {
        $namespace = $schema.GetAttribute('Namespace')
        foreach ($association in $schema.SelectNodes("./*[local-name()='Association']")) {
            [ordered]@{
                name = $namespace + '.' + $association.GetAttribute('Name')
                ends = @(
                    foreach ($end in $association.SelectNodes("./*[local-name()='End']")) {
                        [ordered]@{
                            role = $end.GetAttribute('Role')
                            type = $end.GetAttribute('Type')
                            multiplicity = $end.GetAttribute('Multiplicity')
                        }
                    }
                )
            }
        }
    }
)
$operations = @(
    foreach ($schema in $schemas) {
        foreach ($operation in $schema.SelectNodes("./*[local-name()='Action' or local-name()='Function'] | ./*[local-name()='EntityContainer']/*[local-name()='FunctionImport' or local-name()='ActionImport']")) {
            [ordered]@{
                name = $operation.GetAttribute('Name')
                kind = $operation.LocalName
                action = $operation.GetAttribute('Action')
                function = $operation.GetAttribute('Function')
                isBound = $operation.GetAttribute('IsBound')
                httpMethod = $operation.SelectSingleNode("@*[local-name()='HttpMethod']") | ForEach-Object { $_.Value }
                parameters = @($operation.SelectNodes("./*[local-name()='Parameter']") | ForEach-Object { Get-EdmMember $_ })
            }
        }
    }
)

$report = [ordered]@{
    edmVersion = $metadata.DocumentElement.GetAttribute('Version')
    entitySets = $resourceSets
    types = $types
    associations = $associations
    operations = $operations
}
$report | ConvertTo-Json -Depth 12 | Out-File -LiteralPath $ReportPath -Encoding utf8 -NoClobber
Write-Output "Saved $($resourceSets.Count) entity sets and $($operations.Count) declared operations to $ReportPath."
