$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$sandbox = Join-Path $PSScriptRoot ('.setup-test-' + [guid]::NewGuid().ToString('N'))
$oldPath = $env:PATH
$oldMarker = $env:SETUP_TEST_MARKER
$oldGhArgs = $env:SETUP_TEST_GH_ARGS
$oldGhValues = $env:SETUP_TEST_GH_VALUES
$oldGhFailDependabot = $env:SETUP_TEST_GH_FAIL_DEPENDABOT
$engine = (Get-Process -Id $PID).Path
try {
    $null = New-Item -ItemType Directory -Path $sandbox
    $null = New-Item -ItemType Directory -Path (Join-Path $sandbox 'infra')
    $null = New-Item -ItemType Directory -Path (Join-Path $sandbox 'bin')
    Set-Content -LiteralPath (Join-Path $sandbox 'robert-brands-com.csproj') -Value '<Project />'
    Copy-Item (Join-Path $root 'setup.ps1') $sandbox
    $marker = Join-Path $sandbox 'native-was-called'
    $env:SETUP_TEST_MARKER = $marker
    $env:PATH = (Join-Path $sandbox 'bin') + [IO.Path]::PathSeparator + $oldPath
    if ($env:OS -ne 'Windows_NT') { throw 'This standalone test currently requires Windows PowerShell or pwsh on Windows.' }
    @'
@echo off
echo called > "%SETUP_TEST_MARKER%"
echo synthetic-secret-marker
exit /b 9
'@ | Set-Content -LiteralPath (Join-Path $sandbox 'bin\dotnet.cmd')
    @'
@echo off
    if "%1 %2"=="keyvault show" (
      echo {"id":"/subscriptions/11111111-1111-1111-1111-111111111111/resourceGroups/central/providers/Microsoft.KeyVault/vaults/example-vault"}
  exit /b 0
)
echo called > "%SETUP_TEST_MARKER%"
echo synthetic-secret-marker
exit /b 9
'@ | Set-Content -LiteralPath (Join-Path $sandbox 'bin\az.cmd')
    @'
@echo off
    if "%1 %2"=="repo view" (
      echo {"nameWithOwner":"owner/repo"}
      exit /b 0
    )
echo called > "%SETUP_TEST_MARKER%"
echo synthetic-secret-marker
exit /b 9
'@ | Set-Content -LiteralPath (Join-Path $sandbox 'bin\gh.cmd')
    $config = @'
$config = @{
 SubscriptionId = '11111111-1111-1111-1111-111111111111'
 CentralResourceGroupName = 'central'
 AppResourceGroupName = 'app-rg'
 Location = 'westeurope'
 AppName = 'new-linux-app'
 PlanName = 'linux-plan'
 KeyVaultName = 'example-vault'
 AppInsightsName = 'insights'
 CosmosSubscriptionId = '22222222-2222-2222-2222-222222222222'
 CosmosResourceGroupName = 'cosmos-rg'
 CosmosAccountName = 'cosmos-account'
 CosmosDatabaseName = 'existing-db'
 CosmosContainerName = 'existing-container'
 CosmosEndpoint = 'https://example.documents.azure.com/'
 MarkdownStorageAccountName = 'markdownstorage123'
 MarkdownStorageContainerName = 'markdown'
 TenantId = '33333333-3333-3333-3333-333333333333'
 AzureAdClientId = '44444444-4444-4444-4444-444444444444'
 AzureAdDomain = 'example.test'
 AzureAdInstance = 'https://login.microsoftonline.com/'
 AzureAdCallbackPath = '/signin-oidc'
 AzureAdClientSecret = ''
 RecaptchaSiteKey = 'site-key'
 RecaptchaSecretKey = 'synthetic-secret-marker'
 TinyMceApiKey = 'synthetic-tinymce-marker'
 LocalInsightsConnectionString = ''
 GitHubRepository = 'owner/repo'
 AzureDeploymentClientId = '55555555-5555-5555-5555-555555555555'
}
'@
    $configFile = Join-Path $sandbox 'config.ps1'
    Set-Content -LiteralPath $configFile -Value $config
    $setup = Join-Path $sandbox 'setup.ps1'

    $output = & $engine -NoProfile -File $setup -All -WhatIf 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0 -or $output -match 'synthetic-secret-marker' -or
        (Test-Path $marker) -or (Test-Path (Join-Path $sandbox 'infra\main.local.bicepparam'))) {
        throw 'WhatIf must not write, run native tools, or reveal secrets.'
    }

    foreach ($publicContainer in @('images', 'downloads')) {
        Set-Content -LiteralPath $configFile -Value ($config.Replace("MarkdownStorageContainerName = 'markdown'", "MarkdownStorageContainerName = '$publicContainer'"))
        $ErrorActionPreference = 'Continue'
        $output = & $engine -NoProfile -File $setup -All -WhatIf 2>&1 | Out-String
        $ErrorActionPreference = 'Stop'
        if ($LASTEXITCODE -eq 0 -or (Test-Path $marker)) {
            throw 'The Markdown container must not collide with a public container.'
        }
    }

    Set-Content -LiteralPath $configFile -Value ($config.Replace("GitHubRepository = 'owner/repo'", "GitHubRepository = '__OWNER__/__REPO__'"))
    $ErrorActionPreference = 'Continue'
    $output = & $engine -NoProfile -File $setup -All 2>&1 | Out-String
    $ErrorActionPreference = 'Stop'
    if ($LASTEXITCODE -eq 0 -or (Test-Path $marker) -or $output -match 'synthetic-secret-marker') {
        throw 'All selected targets must be validated before any write.'
    }

    Set-Content -LiteralPath $configFile -Value ($config.Replace("AppName = 'new-linux-app'", "AppName = '__NEW_LINUX_APP_NAME__'"))
    $ErrorActionPreference = 'Continue'
    $output = & $engine -NoProfile -File $setup -Secrets -Bicep 2>&1 | Out-String
    $ErrorActionPreference = 'Stop'
    if ($LASTEXITCODE -eq 0 -or (Test-Path $marker)) {
        throw 'Underscored placeholders must be rejected before writes.'
    }

    Set-Content -LiteralPath $configFile -Value $config
    $ErrorActionPreference = 'Continue'
    $output = & $engine -NoProfile -File $setup -Secrets 2>&1 | Out-String
    $ErrorActionPreference = 'Stop'
    if ($LASTEXITCODE -eq 0 -or -not (Test-Path $marker) -or $output -match 'synthetic-secret-marker') {
        throw 'Native errors must fail without exposing their output.'
    }

    Remove-Item -LiteralPath $marker
    $ErrorActionPreference = 'Continue'
    $output = & $engine -NoProfile -File $setup -KeyVault 2>&1 | Out-String
    $ErrorActionPreference = 'Stop'
    if ($LASTEXITCODE -eq 0 -or -not (Test-Path $marker) -or
        $output -match 'synthetic-secret-marker' -or
        (Get-ChildItem -LiteralPath $sandbox -Filter '.setup-secrets-*' -Force)) {
        throw 'Key Vault failure must suppress native output and remove the protected secret directory.'
    }

    Remove-Item -LiteralPath $marker
    $ErrorActionPreference = 'Continue'
    $output = & $engine -NoProfile -File $setup -GitHub 2>&1 | Out-String
    $ErrorActionPreference = 'Stop'
    if ($LASTEXITCODE -eq 0 -or -not (Test-Path $marker) -or $output -match 'synthetic-secret-marker') {
        throw 'GitHub failure must suppress native output.'
    }

    $env:SETUP_TEST_GH_ARGS = Join-Path $sandbox 'gh-args'
    $env:SETUP_TEST_GH_VALUES = Join-Path $sandbox 'gh-values'
    @'
@echo off
if "%1 %2"=="repo view" (
  echo {"nameWithOwner":"owner/repo"}
  exit /b 0
)
if "%SETUP_TEST_GH_FAIL_DEPENDABOT% %7"=="1 dependabot" (
  echo synthetic-secret-marker
  exit /b 9
)
setlocal EnableDelayedExpansion
set /p "value="
echo %*>> "%SETUP_TEST_GH_ARGS%"
echo(!value!>> "%SETUP_TEST_GH_VALUES%"
exit /b 0
'@ | Set-Content -LiteralPath (Join-Path $sandbox 'bin\gh.cmd')
    $output = & $engine -NoProfile -File $setup -GitHub 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) { throw 'GitHub secret setup failed.' }
    $calls = @(Get-Content -LiteralPath $env:SETUP_TEST_GH_ARGS)
    $values = @(Get-Content -LiteralPath $env:SETUP_TEST_GH_VALUES)
    $names = @('LINUX_AZURE_CLIENT_ID', 'LINUX_AZURE_TENANT_ID', 'LINUX_AZURE_SUBSCRIPTION_ID', 'LINUX_DEPLOYMENT_CONFIG')
    if ($calls.Count -ne 8 -or $values.Count -ne 8) { throw 'Both secret stores must receive all four values.' }
    for ($i = 0; $i -lt $names.Count; $i++) {
        $index = 2 * $i
        if ($calls[$index] -ne "secret set $($names[$i]) --repo owner/repo --app actions" -or
            $calls[$index + 1] -ne "secret set $($names[$i]) --repo owner/repo --app dependabot" -or
            $values[$index] -ne $values[$index + 1]) {
            throw 'Actions and Dependabot must receive the same named values.'
        }
    }

    $env:SETUP_TEST_GH_FAIL_DEPENDABOT = '1'
    $ErrorActionPreference = 'Continue'
    $output = & $engine -NoProfile -File $setup -GitHub 2>&1 | Out-String
    $ErrorActionPreference = 'Stop'
    if ($LASTEXITCODE -eq 0 -or $output -notmatch 'dependabot' -or $output -match 'synthetic-secret-marker') {
        throw 'Dependabot secret failures must be reported without exposing native output.'
    }
    Remove-Item Env:\SETUP_TEST_GH_FAIL_DEPENDABOT

    $output = & $engine -NoProfile -File $setup -Bicep 2>&1 | Out-String
    $paramFile = Join-Path $sandbox 'infra\main.local.bicepparam'
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $paramFile)) { throw 'Bicep parameter generation failed.' }
    $params = Get-Content -LiteralPath $paramFile -Raw
    if ($params -match 'synthetic-secret-marker|synthetic-tinymce-marker|AuthorizationKey' -or
        $params -notmatch "param useAzureAdClientSecret = false") {
        throw 'Generated parameters must not contain runtime secrets.'
    }
    Write-Output 'Setup tests passed.'
} finally {
    $env:PATH = $oldPath
    $env:SETUP_TEST_MARKER = $oldMarker
    $env:SETUP_TEST_GH_ARGS = $oldGhArgs
    $env:SETUP_TEST_GH_VALUES = $oldGhValues
    $env:SETUP_TEST_GH_FAIL_DEPENDABOT = $oldGhFailDependabot
    if (Test-Path -LiteralPath $sandbox) { Remove-Item -LiteralPath $sandbox -Recurse -Force }
}
