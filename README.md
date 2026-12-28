![Linux application](https://github.com/rbrands/robert-brands-com/actions/workflows/linux-app.yml/badge.svg)

# Personal CMS for robert-brands.com

This site is my personal website and provides a very simple CMS. I use it to share photos, roadbike tracks, travel tips, etc. But first of all, it demonstrates some features around development with:

- .NET 10 / ASP.NET Core with server-rendered Razor Pages
- Authentication with Microsoft Entra ID
- NoSQL database Azure Cosmos DB
- Markdown content in private Azure Blob Storage, rendered with Markdig
- Azure App Service on Linux with deployment slots
- Responsive Design with Bootstrap
- GitHub Actions

Feel free to use it as a start for your own development or to understand and see examples of the mentioned technologies.

For further documentation see the Wiki https://github.com/rbrands/robert-brands-com/wiki

## Architecture Diagram


```mermaid
graph TD;
    A[Browser<br>Client] --> B[Web Server<br>Azure Web App]
    B --> C[Application Server<br>ASP.NET Razor Pages]
    C --> E[Authentication Service<br>Auth]
    E --> F[Microsoft Entra ID<br>Identity]
    C --> H[Cosmos DB<br>Database]
    C --> S[Blob Storage<br>Markdown]
    C --> K[Application Insights<br>Monitoring]
    B --> V[Key Vault<br>Linux runtime secrets]
```

## Local development

The application targets .NET 10. Razor Pages and the existing Entra ID roles and
authentication flow are retained.

1. Copy `config.example.ps1` to `config.ps1` and fill in the values. Both
   subscriptions belong to the same Entra tenant; Cosmos DB remains in its
   existing subscription, database and container.
2. Sign in with `az login`. Your developer identity needs Cosmos DB data-plane
   access to the existing container.
3. Apply local configuration:

   ```powershell
   .\setup.ps1 -Secrets -WhatIf
   .\setup.ps1 -Secrets
   dotnet run --project .\robert-brands-com.csproj
   ```

`config.ps1` is an executable local configuration file: only use a trusted copy.
It is ignored by Git and excluded from publish output. .NET User Secrets are a
local development convenience, not an encrypted vault. Never commit secrets.
Add the local callback URL to the existing Entra app registration if needed.

Configuration keeps the existing `SiteDB`, `AzureAd`, `RecaptchaSettings` and
`TinyMCE` sections. Environment variables override nested keys with `__`, for
example `SiteDB__DatabaseName`. Safe application defaults and the existing
`NewsConfig` access rules remain in `appsettings.json`.

CosmosClient is shared through dependency injection. With no
`SiteDB:AuthorizationKey`, it uses `DefaultAzureCredential` (local developer login
or the Linux app/slot managed identity). An explicitly configured
`SiteDB:AuthorizationKey` is also supported.
There is no fallback to a key after an identity failure. The application never
creates databases or containers; `SiteDB:CreateIfNotExists=true` is rejected at
startup.

## Markdown pages

The public route `/cms/freelancer` reads `freelancer.md` from the configured
private Blob Storage container. Nested routes map to blob paths, so
`/cms/training/einfuehrung` reads `training/einfuehrung.md`. Path segments
allow letters, digits, hyphens and underscores.

The preferred `Accept-Language` value selects the base language first: for
`en-US`, the app tries `freelancer.en.md`, then `freelancer.md` if that blob
does not exist. The `lang` query parameter overrides the browser language:
`/cms/freelancer?lang=en` selects English, and regional values such as `en-US`
use the base language. If the requested language file is missing, the default
file is used; invalid, empty or repeated `lang` values return HTTP 400. Storage
access failures are errors, not language fallbacks. An unsupported preferred
browser language uses the default file.
As an alternative to `lang`, append a language to the path, for example
`/cms/freelancer/en` or `/cms/training/einfuehrung/en-US`. A language in the
path takes precedence over `lang` and the browser language. To preserve
existing nested URLs, an existing article at the full path takes precedence
over interpreting its final segment as a language.
Add `?raw=true` to view the original Markdown as plain text without the site
layout, for example `/cms/freelancer?lang=en&raw=true`. Language selection and
fallback work the same way. `raw=false` retains the HTML view; invalid, empty
or repeated `raw` values return HTTP 400. Alternatively, use
`/cms/freelancer.md` or `/cms/freelancer.md/en` for raw Markdown. The `.md`
suffix requests raw output even when `raw=false` is present.
CMS HTML pages use their `https://robert-brands.com/cms/...` URL without query
parameters as their canonical link, including for localized variants. URL path
case is preserved because blob names are case-sensitive.
Successful CMS HTML and raw requests are recorded in the existing activity log
under category `CMS`, using the article path without language suffix, `.md`, or
query parameters.
Markdig's advanced extensions are enabled, single line breaks render as HTML
line breaks, blockquotes appear as cards, and
wide tables scroll horizontally on small screens. Table rows whose cells are
all empty are hidden, as is a header with no non-empty header cells.
Mermaid fenced code blocks render as diagrams in the browser; the Mermaid
library is served locally and loaded only when a CMS page contains a diagram.
For example:

````markdown
```mermaid
graph TD
    A[Start] --> B[End]
```
````

An optional YAML front matter block at the start of a Markdown file supplies
page metadata:

```yaml
---
title: Robert Brands – Freelancer
description: Cloud architecture, security and GenAI
image: https://strbrandswebcms.blob.core.windows.net/images/robert-brands.jpg
---
```

`title` sets the page title (with the site's usual suffix) and social title;
`description` sets the HTML and social description, and `image` the social image.
Omitted or empty fields retain the site's defaults. Metadata belongs to the
selected language file. Malformed front matter or non-scalar metadata values
cause an error on the HTML page; the raw Markdown remains available.
Links and image URLs use normal browser resolution; the CMS does not serve
other blobs as assets. The separate `images` and `downloads` containers allow
anonymous reads of individual blobs, but not container listing. Reference them
by their full URLs, for example
`https://<account>.blob.core.windows.net/images/photo.jpg` and
`https://<account>.blob.core.windows.net/downloads/document.pdf`.
Only publish files intended for everyone; uploading requires an appropriate
Entra data role.

Set `MarkdownStorage:Endpoint` to the account's HTTPS blob endpoint and
`MarkdownStorage:ContainerName` to the private container name (not `images` or
`downloads`). The setup script derives
both from `MarkdownStorageAccountName` and `MarkdownStorageContainerName`.
Use `az login` and grant the local developer **Storage Blob Data Reader** on
the container. The Azure app and slots use their own managed identities.
Production, dev and staging share the same content.

Markdown can contain raw HTML, which is rendered without sanitization. Only
trusted authors must have permission to upload or modify blobs; an upload can
execute scripts in visitors' browsers. Grant authors an appropriate separate
write role, and use Entra authentication (for example `az storage blob upload
--auth-mode login`). The application itself has read-only access. Account keys,
anonymous access to Markdown blobs, uploads and editing through the website are not enabled.
Changing a blob affects every slot.

Application Insights uses `APPLICATIONINSIGHTS_CONNECTION_STRING` or
`ApplicationInsights:ConnectionString`. Without a connection string it is
disabled with an explicit startup warning. Cloud configuration supplies the
existing Insights resource; no additional agent instrumentation is needed.

## Removed features and compatibility

Azure Functions clients, translation controls and editor options, unused image
analysis, and the unimplemented event mail page have been removed. No Functions
keys, queue connection strings or Functions Core Tools are needed.

Legacy language **paths** redirect permanently to the original page, preserving
category/permalink and unrelated query parameters. For example,
`/Blog/Artikel/my-article/en` redirects to `/Blog/Artikel/my-article`.
Old `language` query parameters no longer trigger any translation.

The stored `translationIsEnabled` and `enableTranslations` fields are retained
only for compatibility with existing data. They are not
editable or used by the application. Other document IDs, partition keys and
Newtonsoft JSON names are unchanged.

## Validation

```powershell
dotnet build .\robert-brands-com.csproj -c Release
dotnet test .\tests\robert-brands-com.Tests.csproj -c Release
dotnet publish .\robert-brands-com.csproj -c Release -o .\publish
.\tests\Setup.Tests.ps1
python -m unittest discover -s .\infra -p test_safety.py -v
```

The focused tests use in-memory repositories and test authentication; they do not
read User Secrets or access live Cosmos data. They cover redirects, original
content, role restrictions, startup validation, data compatibility and awaited
tag writes. Tests are excluded from the web project's source/publish globs and
are run explicitly.
The standalone setup checks require Windows. The Python safety tests verify
read-only Cosmos partition metadata checks and the fail-closed deployment
preview guard without contacting Azure.

`/health` is anonymous, returns HTTP 200 without activity logging, and also
supports App Service's internal HTTP probes. It is a process health check, not a
Cosmos DB connectivity check. Verify real database access separately.

## Linux deployment

The Linux app has a production slot and `dev` and `staging` deployment slots.
It uses the central Linux App Service plan, Key Vault and Application Insights,
and the existing Cosmos database and container in a separate subscription.
Both subscriptions must be in the same Entra tenant.

**All instances use the same live Cosmos data.** Editing content and
registrations affects the shared site, and public page requests write activity
logs. Do not run write tests without explicit approval.

The Linux workflows do not automatically swap slots or change DNS.

### Application deployments

| Trigger | Target | Approval |
|---|---|---|
| Pull request to `master` from a branch in this repository | `dev` | Required before build and deployment |
| Push to `master` | `staging` | Automatic |
| Manual **Linux application** run | `dev`, `staging` or `production` | Required for `dev` |

For a pull request, open its workflow run in **Actions**, select **Review
deployments**, then **Approve and deploy**. The workflow builds the PR merge
commit after approval. Fork PRs are rejected. All PRs share one dev slot;
pending runs in the same concurrency group can be replaced by newer runs.

To deploy manually, open **Actions → Linux application → Run workflow**, select
the branch and target, and start the run. A manual `dev` run also waits for
approval. Manual `staging` and `production` runs require a federated credential
for the selected branch. A manual run deploys that branch, not the PR merge
commit. Workflows and dispatch inputs must be available on the default branch.

The GitHub `dev` environment is a workflow approval gate, not a separate Azure
slot. Its reviewer and the matching Azure credential must be configured before
enabling the workflow; see [OIDC setup](#3-trust-the-github-workflow-with-oidc).
Infrastructure changes on `master` trigger an automatic preview; applying
infrastructure remains manual.

### Swap staging to production

Staging has been successfully swapped to production using the Azure portal.
Domain configuration and DNS cutover are separate from the swap.

After testing staging, select **Actions → Swap staging to production → Run
workflow**, choose a trusted branch and start the run. The workflow must exist
on the default branch before it can be started manually. It uses the existing
Linux deployment secrets and the selected branch's OIDC credential; `master`
already has a credential. No separate GitHub environment approval is configured.

The workflow verifies the Linux app and staging slot, checks staging `/health`,
swaps staging with production, and checks production `/health`. It does not
change DNS. A health check only verifies that the process responds, not sign-in
or database access; test these separately. After a successful swap, the previous
production version is in staging. Starting the same workflow again swaps the
slots back to their then-current contents; verify staging before doing so.
If the swap command fails or its status is unclear, check the slots in Azure
before retrying. A failed post-swap health check does not automatically undo
the swap.

Staging deployments, production deployments and swaps share one concurrency
group, so they cannot run simultaneously. GitHub may replace an existing
pending run when a newer run enters that group. Dev deployments remain separate.

### Initial setup

The following steps describe setup; they are not performed automatically by
copying the configuration. Confirm the target subscriptions, resource groups
and identity before making changes.

#### 1. Check existing resources and tools

- Install .NET 10 SDK, Azure CLI with Bicep, GitHub CLI and Python. Sign in
  with `az login` and `gh auth login`; the GitHub account must be allowed to
  set repository secrets and run the workflows.
- The [cloud-admin-toolkit](https://github.com/rbrands/cloud-admin-toolkit)
  scripts below also require PowerShell 7 and the toolkit's Az and Microsoft
  Graph modules. See its [prerequisites](https://github.com/rbrands/cloud-admin-toolkit#getting-started).
  An Azure CLI login alone does not establish PowerShell Az or Graph sessions.
- Create the new app-specific resource group separately if it does not exist.
  The shared Linux plan, Key Vault and Application Insights must already exist
  in the configured central resource group. The Linux plan must be in the
  app's region, support two slots and have sufficient capacity.
- Check the existing Cosmos container, its network access and partition key.
  Preflight requires the single Hash path `/partitionKey`; it does not change
  an incompatible container. Check slot quota, timezone and culture separately.
- The shared Key Vault must use Azure RBAC. The person running
  `.\setup.ps1 -KeyVault` needs permission to write its app-specific secrets.
  The toolkit includes [Key Vault](https://github.com/rbrands/cloud-admin-toolkit/blob/main/azure/iam/Assign-KeyVaultSecretsOfficerToUser.ps1)
  and [Cosmos data access](https://github.com/rbrands/cloud-admin-toolkit/blob/main/azure/iam/Assign-CosmosDbAccess.ps1)
  scripts for authorized administrators; review their target and scope first.

#### 2. Create the deployment identity

Use a **separate Entra app registration and service principal** for this
repository's GitHub Actions deployment. It is not the existing registration
used for website sign-in. From the root of a trusted clone of
[cloud-admin-toolkit](https://github.com/rbrands/cloud-admin-toolkit), an
administrator can run the following after replacing the placeholders:

```powershell
.\entra\Create-ServicePrincipalForDeployment.ps1 `
  -AppRegistrationName 'sp-robert-brands-com-github' `
  -TenantId '<TENANT_ID>' `
  -SubscriptionId '<TARGET_SUBSCRIPTION_ID>' `
  -ResourceGroupName '<APP_RESOURCE_GROUP>' `
  -Roles 'Contributor' `
  -OutputPath (Join-Path $env:USERPROFILE 'CloudAdminCredentials') `
  -ConnectGraph -ConnectAzure
```

The operator needs permission to create Entra applications and service
principals, grant the requested Graph consent, and create the selected Azure
role assignment.

The script creates or reuses the registration and service principal and grants
the specified role on the app resource group. Check the name and target before
running it: matching existing registrations are reused. It writes an OIDC
credentials JSON file outside this repository; do not commit it. The script's
`ClientId` / JSON `clientId` is the **application (client) ID** to enter as
`AzureDeploymentClientId` in `config.ps1`. The service principal's **object ID**
is different and is used for Azure role assignments. No deployment client
secret is created.

The app-resource-group role alone is **not sufficient** for this project's
cross-resource-group Bicep deployment. Have an authorized administrator review
and grant the additional permissions at the appropriate scopes:

| Scope | Deployment identity needs |
|---|---|
| App resource group | Validate and create resource-group deployments, and read and deploy the app and slots. |
| Central resource group / existing resources | Read the plan, Key Vault and Application Insights; use the existing plan; deploy the nested Key Vault role module. Create Azure RBAC role assignments at the relevant secret scopes. |
| Cosmos resource group / account in the separate subscription | Read account and container metadata, create the nested resource-group deployment, and manage native Cosmos SQL role assignments on the existing account. |

These are control-plane permissions for the deployment identity. They are
separate from the container-scoped **Cosmos data-plane** roles that Bicep
assigns to the app and slot managed identities. `Contributor` does not grant
Azure RBAC role-assignment write permission; use an appropriately scoped role
such as User Access Administrator or an approved custom role for that operation.
Do not grant broad subscription or shared-resource roles without reviewing
their effect; account for Azure Policy and role propagation as well.

#### 3. Trust the GitHub workflow with OIDC

From the toolkit root, add a federated credential to the deployment app:

```powershell
.\entra\Add-FederatedCredentialForGitHub.ps1 `
  -AppRegistrationName 'sp-robert-brands-com-github' `
  -AppId '<DEPLOYMENT_CLIENT_ID>' `
  -TenantId '<TENANT_ID>' `
  -GitHubOrganization 'rbrands' `
  -GitHubRepository 'robert-brands-com' `
  -GitHubEntity branch `
  -GitHubEntityValue '<TRUSTED_BRANCH>' `
  -ConnectGraph
```

Use `master` for automatic staging deployments and infrastructure previews.
Manual infrastructure, staging and production runs from another branch require
an explicit credential for that branch. Their branch subject is:

```text
Issuer:   https://token.actions.githubusercontent.com
Subject:  repo:rbrands/robert-brands-com:ref:refs/heads/<TRUSTED_BRANCH>
Audience: api://AzureADTokenExchange
```

PR and manual `dev` deployments instead use the GitHub environment `dev`. In
GitHub repository settings, configure this environment with a required reviewer.
Leave **Prevent self-review** disabled if the reviewer also starts deployments;
disable administrator bypass where available. Required-reviewer availability
depends on the repository's visibility and GitHub plan. Configure the environment
before enabling the workflow: GitHub can otherwise create it without protection.

Add a federated credential to the deployment app with:

```text
Issuer:   https://token.actions.githubusercontent.com
Subject:  repo:rbrands/robert-brands-com:environment:dev
Audience: api://AzureADTokenExchange
```

Remove any credential for `repo:rbrands/robert-brands-com:pull_request` and
review temporary branch credentials that could bypass the environment approval.
Keep the `master` credential. Restrict workflow execution and protect every
trusted branch. The toolkit skips an
existing credential with the same name; verify its issuer, subject and
audience instead of assuming it was updated. Consult the toolkit's
[federation instructions](https://github.com/rbrands/cloud-admin-toolkit/tree/main/entra#add-federatedcredentialforgithub)
for configuration-file alternatives.

#### 4. Configure this project

Copy `config.example.ps1` to `config.ps1` only if you have not already created
it, and fill in the values. Never commit or share the completed file. Important
fields include:

| Field | Value |
|---|---|
| `SubscriptionId` / `Location` | Target subscription and region of the existing Linux plan, e.g. `germanywestcentral`. |
| `CentralResourceGroupName` / `AppResourceGroupName` | Existing shared-resource group and separate app group. |
| `CosmosSubscriptionId` / `CosmosResourceGroupName` | Subscription and resource group of the existing Cosmos account. |
| `CosmosDatabaseName` / `CosmosContainerName` | Existing database and container; the container corresponds to `SiteDB:CollectionName`. |
| `AzureAdClientId` | Existing website user-login app registration's client ID. Keep its credentials and roles. |
| `GitHubRepository` | `rbrands/robert-brands-com`. |
| `AzureDeploymentClientId` | The GitHub deployment registration's client ID from step 2. |

Preview first, then execute only the operations approved for your targets:

```powershell
.\setup.ps1 -All -WhatIf
.\setup.ps1 -Secrets
.\setup.ps1 -KeyVault
.\setup.ps1 -Bicep
.\setup.ps1 -GitHub
```

`-WhatIf` checks configuration and local tools only; it does not contact Azure
or GitHub and is **not** an Azure deployment what-if. The real commands write
respectively .NET User Secrets, the app-specific Key Vault secrets, an ignored
local Bicep parameter file, and GitHub repository secrets. `-All` runs all four;
a failure can leave earlier writes in place. See
[setup details and secret names](infra/README.md#bootstrap) before running.

`-GitHub` sets `LINUX_AZURE_CLIENT_ID`, `LINUX_AZURE_TENANT_ID`,
`LINUX_AZURE_SUBSCRIPTION_ID` and `LINUX_DEPLOYMENT_CONFIG` as both Actions and
Dependabot repository secrets. The latter contains non-confidential deployment
parameters, not the runtime secrets. Dependabot pull requests still require
approval in the `dev` environment before deployment.

#### 5. Preview and deploy

1. Confirm Azure targets, cross-subscription permissions, network access and
   policies. Run **Linux infrastructure** with `phase=app` and `apply=false`.
   Review the full Azure what-if through an authorized secure channel, then
   run `phase=app` with `apply=true` only after approving the changes.
2. After the new managed identities exist, run the workflow with `phase=roles`
   and `apply=false`; review the identity-specific Key Vault and Cosmos roles.
   Only after approval run `phase=roles` with `apply=true`. Each apply repeats
   validation and what-if. The app is not ready to use until roles propagate.
3. Allow identity and role assignments to propagate. Configure the app, slot
   and custom-domain callback/logout URIs in the user-login registration.
   Check reCAPTCHA and TinyMCE domain allowlists.
4. Run **Linux application** for `dev` and approve it, then verify the result.
   Deploy and test `staging` before swapping it to production. See
   [application deployments](#application-deployments) and
   [swap instructions](#swap-staging-to-production).
5. `/health` confirms process health only. Separately verify Key Vault
   references, telemetry, Entra sign-in and permitted Cosmos reads. Do not
   assume a successful health check proves database connectivity.

For detailed preflight, RBAC, safety guard and troubleshooting notes, see
[infrastructure and configuration instructions](infra/README.md).
