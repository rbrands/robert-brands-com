[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [switch]$Secrets,
    [switch]$GitHub,
    [switch]$KeyVault,
    [switch]$Bicep,
    [switch]$All
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = $PSScriptRoot
$configPath = Join-Path $root 'config.ps1'
if (-not (Test-Path -LiteralPath $configPath -PathType Leaf)) {
    throw 'Copy config.example.ps1 to config.ps1 and complete the selected target settings.'
}
. $configPath
if ($config -isnot [System.Collections.IDictionary]) { throw 'config.ps1 must define a $config hashtable.' }
if ($All) { $Secrets = $GitHub = $KeyVault = $Bicep = $true }
if (-not ($Secrets -or $GitHub -or $KeyVault -or $Bicep)) {
    throw 'Select -Secrets, -KeyVault, -GitHub, -Bicep, or -All.'
}

$infraKeys = @(
    'SubscriptionId', 'CentralResourceGroupName', 'AppResourceGroupName', 'Location',
    'AppName', 'SiteHostName', 'PlanName', 'KeyVaultName', 'AppInsightsName', 'CosmosSubscriptionId',
    'CosmosResourceGroupName', 'CosmosAccountName', 'CosmosDatabaseName',
    'CosmosContainerName', 'CosmosEndpoint', 'TenantId', 'AzureAdClientId',
    'AzureAdDomain', 'AzureAdInstance', 'AzureAdCallbackPath', 'RecaptchaSiteKey',
    'MarkdownStorageAccountName', 'MarkdownStorageContainerName'
)
$runtimeKeys = @('CosmosEndpoint', 'CosmosDatabaseName', 'CosmosContainerName', 'TenantId',
    'AzureAdClientId', 'AzureAdDomain', 'AzureAdInstance', 'AzureAdCallbackPath',
    'RecaptchaSiteKey', 'RecaptchaSecretKey', 'TinyMceApiKey', 'MarkdownStorageAccountName', 'MarkdownStorageContainerName')
$secretKeys = @('RecaptchaSecretKey', 'TinyMceApiKey', 'AzureAdClientSecret', 'LocalInsightsConnectionString')
$required = @()
if ($Secrets) { $required += $runtimeKeys }
if ($KeyVault) { $required += @('SubscriptionId', 'CentralResourceGroupName', 'KeyVaultName', 'RecaptchaSecretKey', 'TinyMceApiKey') }
if ($Bicep -or $GitHub) { $required += $infraKeys }
if ($GitHub) { $required += @('GitHubRepository', 'AzureDeploymentClientId') }
foreach ($key in ($required | Select-Object -Unique)) {
    if (-not $config.Contains($key) -or [string]::IsNullOrWhiteSpace([string]$config[$key]) -or
        [string]$config[$key] -match '__[A-Za-z0-9_]+__|<[^>]+>|\r|\n') {
        throw "Missing or placeholder configuration: $key"
    }
}
foreach ($key in @('AzureAdClientSecret', 'LocalInsightsConnectionString')) {
    if (-not $config.Contains($key)) { $config[$key] = '' }
    if ([string]$config[$key] -match '__[A-Za-z0-9_]+__|<[^>]+>|\r|\n') { throw "Invalid optional configuration: $key" }
}
foreach ($key in ($required | Select-Object -Unique)) {
    if ($key -notin $secretKeys -and ([string]$config[$key]).StartsWith('op://', [StringComparison]::OrdinalIgnoreCase)) {
        throw "1Password references are not supported for configuration: $key"
    }
}
foreach ($key in @('SubscriptionId', 'CosmosSubscriptionId', 'TenantId', 'AzureAdClientId', 'AzureDeploymentClientId')) {
    if ($required -contains $key) {
        $id = [guid]::Empty
        if (-not [guid]::TryParse([string]$config[$key], [ref]$id) -or $id -eq [guid]::Empty) { throw "Invalid GUID: $key" }
    }
}
foreach ($key in @('CosmosEndpoint', 'AzureAdInstance')) {
    if ($required -contains $key) {
        $uri = $null
        if (-not [uri]::TryCreate([string]$config[$key], [UriKind]::Absolute, [ref]$uri) -or $uri.Scheme -ne 'https') {
            throw "$key must be an absolute HTTPS URI."
        }
    }
}
if (($required -contains 'AzureAdCallbackPath') -and -not ([string]$config.AzureAdCallbackPath).StartsWith('/')) {
    throw 'AzureAdCallbackPath must start with /.'
}
if ($GitHub -and [string]$config.GitHubRepository -notmatch '^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$') {
    throw 'GitHubRepository must be owner/repository.'
}
if ($required -contains 'MarkdownStorageAccountName' -and [string]$config.MarkdownStorageAccountName -cnotmatch '^[a-z0-9]{3,24}$') {
    throw 'MarkdownStorageAccountName must contain 3 to 24 lowercase letters or digits.'
}
if ($required -contains 'SiteHostName' -and
    [string]$config.SiteHostName -notmatch '^(?=.{1,253}$)([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$') {
    throw 'SiteHostName must be a DNS hostname without a scheme, port or path.'
}
if ($required -contains 'MarkdownStorageContainerName' -and
    ([string]$config.MarkdownStorageContainerName -cnotmatch '^[a-z0-9]([a-z0-9-]{1,61}[a-z0-9])$' -or
     [string]$config.MarkdownStorageContainerName -match '--' -or
     [string]$config.MarkdownStorageContainerName -cin @('images', 'downloads'))) {
    throw 'MarkdownStorageContainerName must be a valid lowercase Azure container name other than images or downloads.'
}

if ($Bicep -or $GitHub) {
$parameters = [ordered]@{
    location = $config.Location
    centralResourceGroupName = $config.CentralResourceGroupName
    appResourceGroupName = $config.AppResourceGroupName
    appName = $config.AppName
    siteHostName = $config.SiteHostName
    planName = $config.PlanName
    keyVaultName = $config.KeyVaultName
    appInsightsName = $config.AppInsightsName
    cosmosSubscriptionId = $config.CosmosSubscriptionId
    cosmosResourceGroupName = $config.CosmosResourceGroupName
    cosmosAccountName = $config.CosmosAccountName
    cosmosDatabaseName = $config.CosmosDatabaseName
    cosmosContainerName = $config.CosmosContainerName
    cosmosEndpoint = $config.CosmosEndpoint
    markdownStorageAccountName = $config.MarkdownStorageAccountName
    markdownStorageContainerName = $config.MarkdownStorageContainerName
    tenantId = $config.TenantId
    azureAdClientId = $config.AzureAdClientId
    azureAdDomain = $config.AzureAdDomain
    azureAdInstance = $config.AzureAdInstance
    azureAdCallbackPath = $config.AzureAdCallbackPath
    recaptchaSiteKey = $config.RecaptchaSiteKey
    useAzureAdClientSecret = -not [string]::IsNullOrWhiteSpace([string]$config.AzureAdClientSecret)
}
}

function Invoke-InputCommand([string]$label, [string]$inputText, [string]$executable, [string[]]$commandArgs) {
    # Capture both streams: some native failures echo their input or command line.
    try { $null = $inputText | & $executable @commandArgs 2>&1 }
    catch { throw "$label failed; no native output displayed." }
    if ($LASTEXITCODE -ne 0) { throw "$label failed (exit $LASTEXITCODE); no native output displayed." }
}
function Invoke-QuietCommand([string]$label, [string]$executable, [string[]]$commandArgs) {
    try { $null = & $executable @commandArgs 2>&1 }
    catch { throw "$label failed; no native output displayed." }
    if ($LASTEXITCODE -ne 0) { throw "$label failed (exit $LASTEXITCODE); no native output displayed." }
}
function Invoke-ReadJsonCommand([string]$label, [string]$executable, [string[]]$commandArgs) {
    try { $result = & $executable @commandArgs 2>&1 }
    catch { throw "$label failed; no native output displayed." }
    if ($LASTEXITCODE -ne 0) { throw "$label failed (exit $LASTEXITCODE); no native output displayed." }
    try { return ($result | Out-String | ConvertFrom-Json) }
    catch { throw "$label returned invalid output." }
}

$resolveKeys = @()
if ($Secrets -or $KeyVault) { $resolveKeys += @('RecaptchaSecretKey', 'TinyMceApiKey', 'AzureAdClientSecret') }
if ($Secrets) { $resolveKeys += 'LocalInsightsConnectionString' }
$referenceKeys = @($resolveKeys | Where-Object {
    ([string]$config[$_]).StartsWith('op://', [StringComparison]::OrdinalIgnoreCase)
})
if ($Secrets -and -not (Test-Path -LiteralPath (Join-Path $root 'robert-brands-com.csproj') -PathType Leaf)) {
    throw 'The application project required for user secrets was not found.'
}
foreach ($tool in @(@{ selected = $Secrets; name = 'dotnet' }, @{ selected = $KeyVault; name = 'az' }, @{ selected = $GitHub; name = 'gh' })) {
    if ($tool.selected -and -not (Get-Command $tool.name -ErrorAction SilentlyContinue)) {
        throw "Required command not found: $($tool.name)"
    }
}
if ($referenceKeys.Count -gt 0 -and -not (Get-Command op -ErrorAction SilentlyContinue)) {
    throw 'Required command not found: op'
}
if (-not $WhatIfPreference) {
    if ($KeyVault) {
        $vault = Invoke-ReadJsonCommand 'Key Vault target validation' 'az' @('keyvault', 'show', '--subscription', $config.SubscriptionId, '--name', $config.KeyVaultName, '--output', 'json', '--only-show-errors')
        $expectedId = "/subscriptions/$($config.SubscriptionId)/resourceGroups/$($config.CentralResourceGroupName)/providers/Microsoft.KeyVault/vaults/$($config.KeyVaultName)"
        if ([string]$vault.id -ine $expectedId) { throw 'Key Vault does not belong to the configured subscription and central resource group.' }
    }
    if ($GitHub) {
        $repository = Invoke-ReadJsonCommand 'GitHub target validation' 'gh' @('repo', 'view', $config.GitHubRepository, '--json', 'nameWithOwner')
        if ([string]$repository.nameWithOwner -ine [string]$config.GitHubRepository) { throw 'GitHub repository does not match the configured target.' }
    }
    foreach ($key in $referenceKeys) {
        try { $result = @(& op read ([string]$config[$key]) --no-newline 2>$null) }
        catch { throw "1Password could not read configuration: $key. Check the reference and sign in to 1Password." }
        if ($LASTEXITCODE -ne 0 -or $result.Count -ne 1 -or
            [string]::IsNullOrWhiteSpace([string]$result[0]) -or
            [string]$result[0] -match '__[A-Za-z0-9_]+__|<[^>]+>|\r|\n' -or
            ([string]$result[0]).StartsWith('op://', [StringComparison]::OrdinalIgnoreCase)) {
            throw "1Password returned an invalid value for configuration: $key. Check the reference and sign in to 1Password."
        }
        $config[$key] = [string]$result[0]
    }
}

# All selected targets were validated above; -WhatIf performs no writes.
if ($Secrets -and $PSCmdlet.ShouldProcess('local .NET user secrets', 'Merge application configuration')) {
    $values = [ordered]@{
        'SiteDB:EndPointUrl' = $config.CosmosEndpoint
        'SiteDB:DatabaseName' = $config.CosmosDatabaseName
        'SiteDB:CollectionName' = $config.CosmosContainerName
        'SiteDB:CreateIfNotExists' = 'false'
        'MarkdownStorage:Endpoint' = "https://$($config.MarkdownStorageAccountName).blob.core.windows.net"
        'MarkdownStorage:ContainerName' = $config.MarkdownStorageContainerName
        'AzureAd:Instance' = $config.AzureAdInstance
        'AzureAd:Domain' = $config.AzureAdDomain
        'AzureAd:TenantId' = $config.TenantId
        'AzureAd:ClientId' = $config.AzureAdClientId
        'AzureAd:CallbackPath' = $config.AzureAdCallbackPath
        'RecaptchaSettings:SiteKey' = $config.RecaptchaSiteKey
        'RecaptchaSettings:SecretKey' = $config.RecaptchaSecretKey
        'TinyMCE:ApiKey' = $config.TinyMceApiKey
    }
    if ($config.AzureAdClientSecret) { $values['AzureAd:ClientSecret'] = $config.AzureAdClientSecret }
    if ($config.LocalInsightsConnectionString) { $values['ApplicationInsights:ConnectionString'] = $config.LocalInsightsConnectionString }
    Invoke-InputCommand 'Setting user secrets' ($values | ConvertTo-Json -Compress) 'dotnet' @('user-secrets', 'set', '--project', (Join-Path $root 'robert-brands-com.csproj'))
}
if ($KeyVault -and $PSCmdlet.ShouldProcess("vault $($config.KeyVaultName)", 'Set app-specific runtime secrets')) {
    # Restrict a fresh directory before any secret file is created.
    $directory = Join-Path $root ('.setup-secrets-' + [guid]::NewGuid().ToString('N'))
    try {
        $null = New-Item -ItemType Directory -Path $directory
        if ($env:OS -eq 'Windows_NT') {
            $acl = Get-Acl -LiteralPath $directory
            $acl.SetAccessRuleProtection($true, $false)
            $identity = [System.Security.Principal.WindowsIdentity]::GetCurrent().User
            $rule = New-Object System.Security.AccessControl.FileSystemAccessRule($identity, 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow')
            $acl.SetAccessRule($rule)
            Set-Acl -LiteralPath $directory -AclObject $acl
        } else {
            Invoke-QuietCommand 'Protecting secret directory' 'chmod' @('700', $directory)
        }
        $secretsToWrite = [ordered]@{
            'robert-brands-recaptcha-secret' = $config.RecaptchaSecretKey
            'robert-brands-tinymce-api-key' = $config.TinyMceApiKey
        }
        if ($config.AzureAdClientSecret) { $secretsToWrite['robert-brands-azuread-client-secret'] = $config.AzureAdClientSecret }
        foreach ($entry in $secretsToWrite.GetEnumerator()) {
            $file = Join-Path $directory 'value'
            [IO.File]::WriteAllText($file, [string]$entry.Value, (New-Object System.Text.UTF8Encoding($false)))
            Invoke-QuietCommand "Setting Key Vault secret $($entry.Key)" 'az' @('keyvault', 'secret', 'set', '--subscription', $config.SubscriptionId, '--vault-name', $config.KeyVaultName, '--name', $entry.Key, '--file', $file, '--encoding', 'utf-8', '--output', 'none', '--only-show-errors')
            Remove-Item -LiteralPath $file -Force
        }
    } finally {
        if (Test-Path -LiteralPath $directory) { Remove-Item -LiteralPath $directory -Recurse -Force }
    }
}
if ($Bicep -and $PSCmdlet.ShouldProcess('infra/main.local.bicepparam', 'Generate local parameters')) {
    $lines = @("using './main.bicep'", '')
    foreach ($entry in $parameters.GetEnumerator()) {
        if ($entry.Value -is [bool]) { $value = $entry.Value.ToString().ToLowerInvariant() }
        else { $value = "'" + ([string]$entry.Value).Replace('\', '\\').Replace("'", "\'") + "'" }
        $lines += "param $($entry.Key) = $value"
    }
    [IO.File]::WriteAllLines((Join-Path $root 'infra\main.local.bicepparam'), $lines, (New-Object System.Text.UTF8Encoding($false)))
}
if ($GitHub -and $PSCmdlet.ShouldProcess("repository $($config.GitHubRepository)", 'Set Actions and Dependabot Linux OIDC and deployment configuration')) {
    $githubValues = [ordered]@{
        LINUX_AZURE_CLIENT_ID = $config.AzureDeploymentClientId
        LINUX_AZURE_TENANT_ID = $config.TenantId
        LINUX_AZURE_SUBSCRIPTION_ID = $config.SubscriptionId
        LINUX_DEPLOYMENT_CONFIG = ($parameters | ConvertTo-Json -Compress)
    }
    foreach ($entry in $githubValues.GetEnumerator()) {
        foreach ($app in @('actions', 'dependabot')) {
            Invoke-InputCommand "Setting GitHub $app secret $($entry.Key)" ([string]$entry.Value) 'gh' @('secret', 'set', $entry.Key, '--repo', $config.GitHubRepository, '--app', $app)
        }
    }
}
