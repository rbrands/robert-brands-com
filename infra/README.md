# Linux deployment

The infrastructure workflow runs a preview for pushes to `master` that change
`infra/` or the infrastructure workflow itself, and applies changes only when started manually.
The application workflow is manual or runs for pushes to `master` and pull
requests targeting `master`. A separate workflow swaps staging and production
only when started manually. These workflows do not change DNS or modify Cosmos accounts.

The web app and its slots receive the deployment tags defined in `main.bicep`:
`project=robert-brands-com`, `tier=application`, and `environment=prod` for the
production app. The `dev` and `staging` slots override `environment` with their
slot names. The ownership tag `managed-by=robert-brands-linux-bicep` is enforced
even when custom tags are supplied, because deployment safety checks require it.
Existing shared resources and the app resource group are not tagged.
Session affinity is disabled for the app and both slots.
Like training-architect, the app accepts forwarded scheme and host headers from
any proxy (one hop), but does not use forwarded client-IP headers. Restrict
origin access to trusted proxies when placing another proxy in front of it.

The app phase also manages a shared Azure Monitor usage workbook in the app
resource group, displayed as `workbook-overview-<SiteHostName>`. Azure requires
a GUID as the workbook's underlying resource name; the friendly display name
does not change that ID. It queries the existing central Application Insights resource
and uses `SiteHostName` from `config.ps1` to filter page-view URLs. The filter
matches URLs containing that hostname, including `www` subdomains, as in the
original workbook. The three KPIs share one compact table row; the daily
average counts only days with recorded page views. Workbook viewers need read
access to both the workbook and the central Application Insights telemetry.
Preflight refuses to overwrite an existing workbook with the same resource ID
unless it carries this deployment's ownership tag.

## Prerequisites

- Create the app-specific resource group before deployment. The existing shared
  Linux plan, vault and Application Insights must be in the configured central
  resource group in the target subscription. The plan must be in the same
  region as the new app, have at least Standard SKU and two available slots,
  and sufficient capacity. Check quota and capacity independently.
- The target and existing Cosmos subscriptions must share an Entra tenant. The
  existing SQL database and container must already exist. Check their names,
  metadata and network reachability from the plan; this deployment neither
  changes Cosmos firewall rules nor provisions or alters data resources.
  Preflight reads container metadata and refuses any partition key other than
  the single Hash path `/partitionKey`; the actual existing path is not yet
  known and must be confirmed before deployment.
  Production and both slots share that data and may write to it.
- Before deploying, compare the existing site's timezone and culture behavior
  with Linux defaults, especially date displays and calendar exports. These
  templates do not override the platform timezone or culture.
- The production app uses `Production`; both preview slots use `Staging` to
  retain noindex markup without enabling the developer exception page.
- The vault must use Azure RBAC. Provision only this app's secrets first; each
  site identity gets Key Vault Secrets User at each named secret, not the vault.
  The deployment principal needs permission to write role assignments in the
  shared vault and native Cosmos SQL role assignments in the other subscription,
  and deployment/resource read and write permissions at all relevant scopes.
  Allow for identity and role propagation. Developers using identity locally
  need their own Cosmos data role.
- Supply a globally unique `MarkdownStorageAccountName` and a valid
  `MarkdownStorageContainerName` other than `images` or `downloads`. The deployment creates a
  StorageV2 account in the app resource group with HTTPS, TLS 1.2 and no
  shared-key access. The Markdown container is private; the separate `images`
  and `downloads` containers permit anonymous blob reads but not listing. All slots share the Markdown
  container. Each managed identity receives Storage Blob Data Reader scoped to
  the container in the roles phase. Local developers need their own reader role;
  trusted content authors need separate write access through Entra ID. Raw HTML
  is permitted, so write access is equivalent to publishing executable content.
  The deployment principal needs permission to create the account and assign
  and read container-scoped roles.
- Before enabling account-level anonymous access, inspect **all existing
  containers**: any already configured for public access can become reachable,
  even though the Markdown container remains private. Azure Policy may block
  anonymous access. Verify a known image and download are accessible anonymously
  and the Markdown container is not after deployment.
- Configure GitHub Actions OIDC federation for the explicit repository and
  trusted branch/ref, with rights in both subscriptions; no publish profile or
  client secret is used for deployment. Restrict who can run these workflows and
  protect the deployment branch. Check that the selected app name is new:
  preflight refuses an existing site lacking this deployment's ownership tag.
- Keep the existing Entra application registration and its old redirect/logout
  URIs, credentials and roles. Add the configured callback path and appropriate
  logout callback URI for each new production, dev and staging host; check
  reCAPTCHA and TinyMCE domain allowlists too. The optional existing user-login
  client secret is not an OIDC deployment secret.

## Bootstrap

Copy `config.example.ps1` to ignored `config.ps1`. Fill in the placeholders,
including the independent Cosmos subscription/resource group, explicit GitHub
repository and the new Linux app name. No secret is read from existing Azure services.
Sign in to Azure CLI and GitHub CLI with appropriate permissions. Preview all
selected operations first:

```powershell
.\setup.ps1 -All -WhatIf
.\setup.ps1 -Secrets
.\setup.ps1 -KeyVault
.\setup.ps1 -Bicep
.\setup.ps1 -GitHub
```

`-All` executes the same order. Validation of all selected targets happens
before any writes, but native failures can still leave earlier targets updated;
rerun after fixing the reported failure. Individual updates preserve other user
secrets and GitHub secrets. `-WhatIf` is offline and checks configuration and
local tools only; an actual run also verifies the specified vault and repository
before writes. If local user secrets already contain the legacy
`SiteDB:AuthorizationKey`, explicitly remove that entry yourself to exercise
managed identity; setup never deletes unmanaged keys. `-Secrets` uses the
existing project UserSecretsId. Optional `LocalInsightsConnectionString` is
local only. Optional `AzureAdClientSecret` is stored in this app's vault secret
and referenced only if configured; omit it if the existing login needs no secret.
To remove an obsolete optional secret from a previously configured local setup,
remove that specific user-secret manually.

For `RecaptchaSecretKey`, `TinyMceApiKey`, `AzureAdClientSecret`, and
`LocalInsightsConnectionString`, a local `config.ps1` may alternatively contain
1Password secret references such as `op://Developer/robert-brands.com/RecaptchaSecretKey`.
Install the 1Password CLI and sign in before running setup. References are read
only when needed by `-Secrets` or `-KeyVault`, before any selected writes;
`-WhatIf` checks for the CLI without reading secrets. Literal values remain
supported. `-Secrets` still stores resolved values unencrypted in .NET user
secrets; `-KeyVault` writes them to the configured vault.

`-GitHub` sets exactly `LINUX_AZURE_CLIENT_ID`, `LINUX_AZURE_TENANT_ID`,
`LINUX_AZURE_SUBSCRIPTION_ID`, and `LINUX_DEPLOYMENT_CONFIG` as both Actions and
Dependabot repository secrets; the latter holds non-confidential deployment
parameters, not runtime secrets. Dependabot pull requests still require `dev`
environment approval. `-Bicep` writes
ignored `infra/main.local.bicepparam`. The committed `main.bicepparam` is a
placeholder-only example. Neither contains a Cosmos key or raw vault secret.
For an existing deployment, update the local configuration with the Markdown
storage names and the public DNS hostname in `SiteHostName` (without scheme,
port or path), and rerun `-Bicep` and `-GitHub` before using the updated
infrastructure workflow. Review the GitHub secret update before enabling the
workflow; the account, container and workbook are created only by an approved
app-phase apply.

On a matching push to `master`, **Linux infrastructure** runs validation and
what-if for both `app` and `roles`, without applying changes. Each phase previews
the current Azure state independently; the roles preview requires the app and
slot identities to exist already. Review both job logs. Automatic and manual
infrastructure runs share a concurrency group; GitHub replaces an existing
pending run when a new run enters the group.

Run **Linux infrastructure** in two phases, selecting the trusted feature
branch for each run. Applying remains a separate manual run; it repeats
validation and what-if rather than applying a saved preview:

1. Select `phase=app`, `apply=false`; review the app and slot changes. Only
   after approval run `phase=app`, `apply=true`. This creates the apps and their
   system-assigned identities and the usage workbook, but does not deploy the
   application package or grant access to Key Vault, Cosmos or Markdown blobs.
2. Select `phase=roles`, `apply=false`; this reads and verifies the three
   existing owned apps and their identities and previews their secret-scoped
   vault, container-scoped Cosmos and Markdown Blob reader roles. After reviewing and approving that
   preview, run `phase=roles`, `apply=true`. The app and slots are not ready
   for use until these role assignments propagate.

The **Report and verify role assignments** step lists each app identity, role,
and scope without reading secret values. In preview it reports assignments that
are present or missing; missing assignments are expected before the first
apply. After apply it retries briefly for propagation and fails if any
assignment is still missing or cannot be read. This verifies role assignments,
not actual Key Vault, Cosmos or Blob Storage data access.

Each phase uses a resource-group deployment, repeats validation and what-if
before applying, and rejects resource deletes, unexpected changes, unsupported
or unresolved results. Both phases allow `Ignore` only for the three existing
managed certificates named `robert-brands.com-<appName>` and
`www.robert-brands.com-<appName>` and `www.robert-brands.de-<appName>`
in the app resource group. Certificate
creation, modification and deletion remain blocked. During the roles phase,
`Ignore` is also allowed for the exact owned app, slot, workbook and Markdown storage
resource IDs, which that phase does not deploy; other ignored resources are rejected.

The app template preserves the app's and both slots' Application Insights
`hidden-link: /app-insights-resource-id` tag. Azure what-if can report property
changes even when the actual settings match, including properties not returned
by the resource provider. The guard checks resource-level change types and
scopes; it reports property changes but does not independently approve them.
Inspect the full preview through a secure authorized channel before applying,
especially for app settings, hostnames and bindings. Workflow logs include
resource IDs and property paths but not values. The deployment identity also
needs role-assignment read permissions at the listed secret and Cosmos scopes
for the verification step.

The workflow definition and its dispatch inputs must be available on the
default branch.

After role propagation, run **Linux application** for `dev`, then `staging`, then
`production` only after review. It builds and tests on Ubuntu, verifies the
managed Linux target and runtime, deploys the package and requires anonymous
`/health` to return exactly HTTP 200 without following redirects. Health is
deliberately independent of Cosmos; separately verify Key Vault reference
resolution, telemetry, real authentication callbacks and permitted Cosmos reads.
Before enabling the updated workflow, configure the GitHub environment `dev`
with the intended required reviewer, allow self-review if that reviewer starts
the run, and disable administrator bypass where available. In the Entra
deployment app, add a GitHub OIDC federated credential for the environment
subject `repo:rbrands/robert-brands-com:environment:dev`. Remove the old
`repo:rbrands/robert-brands-com:pull_request` credential, and review other
branch-specific credentials that could bypass the approval. Keep the `master`
credential for staging and infrastructure. Environment protection must be
available for the repository's GitHub plan and visibility. Create and protect
the environment before enabling the workflow: GitHub can otherwise create an
unprotected environment automatically.

Pull requests targeting `master` wait for approval in the `dev` environment
before building the pull request merge commit and deploying it to `dev`;
updates and reopened pull requests run again. Manual dev deployments use the
same approval. Only pull requests from branches in this repository can deploy:
fork pull requests fail with an explicit message. All PRs share the same dev
slot, and deployments to that slot cannot run at the same time as manual dev deployments.
The slot is not isolated per PR. Pushes to `master` automatically deploy that
commit to `staging`. Staging and production deployments and manual swaps share
one concurrency group; GitHub replaces an existing pending run when another run
enters the same group. Manual staging, production and swap runs need an OIDC
credential for their selected branch.
There is no automatic production deployment or slot swap. See the
[swap instructions](../README.md#swap-staging-to-production) for health checks,
rollback considerations and manual execution.
The deployment log shows the commit and package hash, verified app, slot, plan,
runtime, app URL, deployment progress, and each health-check status. A successful
health check confirms only that the endpoint responded at that moment.
If an Azure CLI deployment operation fails, its error output is included in
the workflow log; review log visibility before sharing it.
For temporary sign-in proxy diagnostics, set the slot app setting
`Logging__LogLevel__Microsoft.AspNetCore.HttpOverrides` to `Debug`. The
`Sign-in proxy diagnostics` log records the immediate peer IP and forwarded
scheme, but no credentials or query values. Remove the setting after diagnosis.
Only perform data writes when expressly approved. No cloud deployment is
performed by committing these files.

## Local checks

```powershell
az bicep version
az bicep build --file infra\main.bicep --stdout > $null
python -m unittest discover -s infra -p test_safety.py -v
.\tests\Setup.Tests.ps1
```

References: [App Service Key Vault references](https://learn.microsoft.com/azure/app-service/app-service-key-vault-references),
[Azure Monitor workbooks](https://learn.microsoft.com/azure/azure-monitor/visualize/workbooks-overview),
[Cosmos data-plane RBAC](https://learn.microsoft.com/azure/cosmos-db/nosql/security/how-to-grant-data-plane-role-based-access),
[GitHub OIDC in Azure](https://docs.github.com/actions/security-for-github-actions/security-hardening-your-deployments/configuring-openid-connect-in-azure).
