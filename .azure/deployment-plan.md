# Parallel Linux deployment

Status: Ready for Validation

Application, configuration, Bicep and manual workflow files are implemented.
No Azure changes have been performed or authorized against concrete targets.

The approved modernization plan is implemented in stages:

1. Remove Azure Functions features while preserving original content and legacy URL redirects.
2. Keep .NET 10 and Razor Pages; modernize hosting, dependency injection and async calls.
3. Add config.example.ps1 and setup.ps1 for local secrets, app-specific Key Vault secrets,
   GitHub configuration and local Bicep parameters.
4. Reference the existing central Linux plan, Key Vault and Application Insights.
   Create a separate Linux web app with dev and staging slots.
5. Reference the existing Cosmos account, database and container in the old subscription
   (same tenant). Add container-scoped data roles for each new managed identity only.
6. Add separate manual GitHub OIDC workflows. Validate before any deployment.

Constraints:

- No Cosmos data migration, provisioning, throughput/index/TTL changes or account changes.
- Preserve explicit key authentication for the existing Windows deployment.
- Keep current user authentication; no mandatory certificate migration.
- No modifications to existing Windows workflows, domains or DNS; no automatic swap.
- Confirm actual subscription IDs, resource groups, region, plan capacity and permissions
  before running setup against cloud targets or applying infrastructure.
- Production data is shared: public requests write activity logs. Write tests require
  separate approval and targeted cleanup.

## Validation checks (cloud target confirmation pending)

Recipe: standalone Bicep, subscription scope, existing shared resources.

1. Core validation: CLI/authentication, Bicep build, Azure deployment validate and
   what-if using the confirmed target subscription and region. Local Bicep build
   passed; authenticated target validation and what-if remain blocked.
2. Optional linting: Bicep compilation produced no template diagnostics.
3. Azure Policy validation: pending confirmed target subscriptions.
4. Build and static role verification: local application build/tests passed;
   native container-scoped Cosmos roles and minimal Key Vault roles implemented.
5. Node.js runtime check: not applicable. The application and all slots use .NET 10;
   there is no Node.js application/runtime to provision.

- .NET build, focused tests and publish.
- PowerShell syntax, WhatIf and native-command failure tests without cloud writes.
- Bicep build and manual workflow validation.
- Azure validation and what-if after target confirmation; deploy only after approval.
- Health endpoint, authentication, Key Vault resolution, Cosmos access and telemetry
  must be verified separately after deployment.

## Validation proof (local only)

- Release build without warnings; 34 focused application tests passed on Windows.
- Linux SDK container: all 34 final tests and publish passed without warnings.
- Bicep template and example parameter compilation passed without template diagnostics.
- Isolated PowerShell setup safety tests passed.
- All five Python deployment safety tests passed.
- Publish output excludes local configuration, scripts, infrastructure and test sources.
- Existing Windows deployment workflow files are unchanged.
- A real application process started successfully with synthetic credentials and
  local-only telemetry endpoints. HTTP health and static CSS probes returned 200;
  no database operation was performed and the helper process was stopped.
- The validation workflow was started. Its PowerShell helper is incompatible
  with Windows PowerShell 5.1; the supplied Bash workflow was used successfully
  in the local Linux SDK container instead.

The user will fill in config.ps1 before the next Azure target/what-if review.
Cloud validation is blocked until config.ps1 is filled in and the actual subscriptions,
resource groups, app name, region and deployment identities are confirmed. No cloud
validation or deployment success is implied by these local checks.
