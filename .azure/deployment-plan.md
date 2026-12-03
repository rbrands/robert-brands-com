# Parallel Linux deployment

Status: Dev deployed; functional validation in progress.

## Approved modernization scope

1. Remove Azure Functions dependencies and associated features, including
   article translation, while preserving original content and legacy URL redirects.
2. Keep .NET 10 and Razor Pages; modernize hosting, dependency injection and
   async calls.
3. Add `config.example.ps1` and `setup.ps1` for local secrets, app-specific
   Key Vault secrets, GitHub configuration and local Bicep parameters.
4. Reference the existing central Linux plan, Key Vault and Application Insights;
   create a separate Linux web app with dev and staging slots.
5. Reference the existing Cosmos account, database and container in the old
   subscription, in the same tenant. Assign container-scoped data roles only
   to the new managed identities.
6. Add separate GitHub OIDC workflows for infrastructure and the application,
   with validation before deployment.

## Completed

- Azure Functions dependencies and associated features, including article
  translation, were removed. The .NET 10 application was modernized while
  retaining Razor Pages.
- The separate Linux app and its `dev` and `staging` slots were created using
  the existing shared Linux plan, Key Vault and Application Insights.
- The infrastructure app and roles phases were applied successfully. The
  roles phase targets each app identity with secret-scoped Key Vault access
  and container-scoped Cosmos DB data access.
- GitHub Actions uses OIDC and separate infrastructure and application workflows.
  Infrastructure apply remains manual. The infrastructure workflow has been
  updated locally to preview both phases on relevant pushes to `master`.
  The application workflow has been updated locally to run for pull requests
  targeting `master` and pushes to `master`. The GitHub `dev` environment
  requires approval by the repository owner, and the matching Entra credential
  has been created; the old pull-request credential has been removed. The
  updated workflow and approval have not yet been verified in a live run.
- The application was deployed to `dev`; the health check and user sign-in
  succeeded.
- The application uses the same forwarded-header configuration as
  `training-architect`. The user decided to leave this configuration as it is;
  no further proxy or IP-address investigation is planned.

## Next steps

1. Validate the application in `dev`: pages and existing data, sign-out,
   Key Vault-dependent functionality and telemetry. A successful health check
   or sign-in alone does not establish that all dependencies work.
2. Verify that session affinity is disabled for the app and both slots. The
   Bicep template now specifies this, but application of the change in Azure
   has not been confirmed. Review the `Linux infrastructure` workflow with
   `phase=app` and `apply=false` before deciding whether to apply it.
3. After successful dev validation, deploy and test the application in
   `staging`. Confirm the staging authentication callback and other relevant
   service allowlists.
4. Deploy the application to the new Linux production app only after reviewing
   staging. After production works, move the domain and delete the old app.
5. Merge the branch through a PR after the domain cutover. Before merging,
   account for the existing Windows workflow that runs on `master` pushes.
6. Verify the locally configured automatic deployment from `master` to staging.
   Production should be promoted only by an explicitly initiated slot swap.
   The manual **Swap staging to production** workflow is prepared locally; its
   execution and live swap have not been verified.

## Constraints

- The existing Windows site and workflows remain separate until the planned
  cutover and deletion. No automatic slot swap is configured.
- All three Linux targets share the existing Cosmos container and can write to
  production data. Public requests can write activity logs. Explicit write
  tests require separate approval and targeted cleanup.
- The deployment does not migrate or provision Cosmos data resources or change
  their throughput, indexing, TTL or account configuration.
- Preserve explicit key authentication for the existing Windows deployment.
- Keep existing Entra application credentials, roles and redirect URIs; do not
  require a certificate migration.
- Confirm target subscription IDs, resource groups, region, plan capacity and
  permissions before setup against cloud targets or applying infrastructure.
- The role-assignment reporting step was tested locally; its live verification
  with the GitHub identity has not been confirmed.
- The local application workflow change deploys PR merge commits from this
  repository to `dev` after environment approval, rejects fork PRs and deploys
  `master` pushes to `staging`. The protected environment and OIDC credential
  are configured. The dev slot is shared; these triggers have not yet been
  verified in GitHub Actions.
- The temporary `feature/modernize` federated credential remains in place for
  existing manual workflows and should be removed after it is no longer needed.
- Relevant pushes to `master` are locally configured to preview both infrastructure
  phases without applying; the automatic preview has not yet been verified in GitHub.

## Validation checks

Recipe: standalone Bicep, subscription scope, existing shared resources.

1. Core validation: CLI/authentication, Bicep build, Azure deployment validation
   and what-if against the confirmed target. App and roles phases have since
   been applied; review a new what-if before any further infrastructure apply.
2. Optional linting: Bicep compilation previously produced no template diagnostics.
3. Azure Policy validation has not been confirmed.
4. Build and static role verification: local application build/tests passed;
   native container-scoped Cosmos roles and minimal Key Vault roles implemented.
5. Node.js runtime check: not applicable. The application and all slots use .NET 10;
   there is no Node.js application/runtime to provision.

- .NET build, focused tests and publish.
- PowerShell syntax, WhatIf and native-command failure tests without cloud writes.
- Bicep build and manual workflow validation.
- Azure validation and what-if against confirmed targets; apply only after approval.
- Health endpoint, authentication, Key Vault resolution, Cosmos access and telemetry
  must be verified separately after deployment.

## Validation proof (historical local checks)

- Release build without warnings; 34 focused application tests passed on Windows.
- Linux SDK container: all 34 final tests and publish passed without warnings.
- Bicep template and example parameter compilation passed without template diagnostics.
- Isolated PowerShell setup safety tests passed.
- All five Python deployment safety tests passed.
- Publish output excluded local configuration, scripts, infrastructure and test sources.
- Existing Windows deployment workflow files were unchanged at that point.
- A real application process started successfully with synthetic credentials and
  local-only telemetry endpoints. HTTP health and static CSS probes returned 200;
  no database operation was performed and the helper process was stopped.
- The validation workflow was started. Its PowerShell helper was incompatible
  with Windows PowerShell 5.1; the supplied Bash workflow was used successfully
  in the local Linux SDK container instead.

These earlier checks do not replace validation of later changes or live checks
of all dependencies.
