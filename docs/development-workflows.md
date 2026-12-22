<em>Target: Senior engineers working on portal-servers-integration. Covers branch strategy, CI/CD triggers, nuget publishing, and typical development flows.</em>

# Development Workflows

## Branch Strategy & Triggers

### Feature Development (feature/*, bugfix/*, hotfix/*)
- **build-and-test.yml**: Runs on push to feature/bugfix/hotfix branches
  - Build and test `src/**` changes via `dotnet-ci` (.NET 10 and 11 SDKs); plan Development for `terraform/**` changes
  - No deployments
  - Purpose: Fast feedback loop for WIP changes

### Pull requests

`pr-verify.yml` validates source events (`opened`, `synchronize`, `reopened` and `ready_for_review`). `pr-controls.yml` handles label additions in a separate check suite and calls the same jobs only for an eligible control. The matrix covers same-repository PRs, including `copilot/*` branches. Forks still build on non-draft source events but cannot run controls or environment jobs.

| Event | Build and report | Development | Production |
| --- | --- | --- | --- |
| Non-draft source event | Required `build-and-test` via `dotnet-web-ci`, API artifact and test summary | Plan after successful build | Plan after successful build only if `run-prd-plan` is present |
| Non-draft source event with `deploy-dev` | Same source validation | Apply and deploy instead of plan only, except for Dependabot | Same `run-prd-plan` rule |
| Add `run-prd-plan` | Verify existing validation only; no build or report | None, even with `deploy-dev` present | Plan only if verification succeeds |
| Add `deploy-dev` | Separate same-run build and artifact, no source summary | Apply and deploy on success, except for Dependabot | None, even with `run-prd-plan` present |
| Draft, unrelated label addition, or any label removal | None | None | None |

Add `run-prd-plan` after source validation succeeds. A read-only job (`actions: read` only, no checkout or environment) checks the latest non-draft source `build-and-test` for this PR's exact tested merge. Keep the source run name `PR Verify #<number> <action> <merge SHA>` intact. Feature pushes and control builds use different check names and cannot supply that evidence.

Only the latest matching source run's latest attempt counts. The verifier waits up to 15 minutes for missing or pending validation. Stale, failed, cancelled or skipped validation cannot authorize a plan; there is no fallback to an earlier pass. Check the source run before retrying; reapply the label after valid evidence is available. A label is not a substitute for current checks or review.

To retry a label-requested Production plan, **re-run all PR Controls jobs**. Retrying only the plan reuses earlier outputs and fails because the verification attempt no longer matches. Once in the Production queue slot, both source and label plans check that the PR is still open, non-draft, labeled `run-prd-plan`, and on the same head and tested merge. Removing the label starts no work but invalidates plans still waiting for that check. If GitHub cannot confirm the request, Terraform does not run.

`deploy-dev` is ignored for Dependabot deployments, including the label-only build. App Service uses the artifact and `/info` version from the same run. Label controls cannot replace a running or pending source build.

PR Verify cancels only superseded source builds. Its environment jobs use `queue: max` in the existing shared Dev and Production groups. Other workflows, including deployments and teardown, retain the default single pending slot and can still displace pending PR jobs. Check the selected job and its downstream results rather than assuming a queued operation completed.

### Main Branch (on merge)
- **deploy-prd.yml**: Promotion pipeline
  - Pushes to `main` changing `src/**` or `terraform/**` promote through Development to Production. CI-only and documentation-only pushes do not enter deployment concurrency.
  - Standard manual dispatch also covers both environments. The `maps-bootstrap` dispatch is restricted to `main` and delivers the Production app without Dev, Terraform apply or APIM import.
  - Scheduled Production maintenance (Wednesday 06:00 UTC) skips Development, including its state check. It does not restore Dev.

### Scheduled & On-Demand
- **codequality.yml**: Monday 02:15 UTC, pushes to `main` and non-draft PR source events targeting `main`. Includes SonarCloud and DevOps Secure Scanning.
- **destroy-development.yml**: Daily at 23:15 UTC or by manual dispatch. Development is ephemeral; check the teardown run before interpreting an absent environment.
- **deploy-dev.yml**: Manual dispatch to restore or refresh Development, including APIM, without merging to `main`.
- **copilot-setup-steps.yml**: Validates agent setup on workflow changes; manual dispatch available

### NuGet Packaging
- **release-version-and-tag.yml**: Calculates semantic version with Nerdbank.GitVersioning on push to `main` (src changes) or manual dispatch; optionally tags release commits
- **release-publish-nuget.yml**: Runs after successful tagging workflow; publishes `nuget-packages` artifact to NuGet.org using OIDC Trusted Publishing and creates GitHub release when a `v*` tag is present

## Standard Developer Flow

### Local Development
```bash
# Standard validation sequence
dotnet clean src/XtremeIdiots.Portal.Integrations.Servers.Api.V1/XtremeIdiots.Portal.Integrations.Servers.Api.V1.csproj
dotnet build src/XtremeIdiots.Portal.Integrations.Servers.Api.V1/XtremeIdiots.Portal.Integrations.Servers.Api.V1.csproj
dotnet test src --filter "FullyQualifiedName!~IntegrationTests"
```

## Composite Actions (frasermolyneux/actions)

- **dotnet-web-ci**: Build, test, publish API artifact
- **verify-pr-validation**: Check the current PR's source validation before a label-only Production plan
- **terraform-plan** / **terraform-plan-and-apply**: Init, plan, and optionally apply
- **deploy-app-service**: Deploy web/API app to Azure App Service
- **dotnet-ci** and **publish-nuget-packages**: Used by NuGet tag/publish flow

## Environment Variables

OIDC authentication uses GitHub environment variables (not secrets):
- `AZURE_CLIENT_ID`: Service principal app ID
- `AZURE_TENANT_ID`: Azure AD tenant
- `AZURE_SUBSCRIPTION_ID`: Target subscription

Defined in **Development**, **Production**, and **NuGet** environments within GitHub repository settings. The **NuGet** environment must also define `NUGET_USER`, the NuGet.org username that created the trusted publishing policy. NuGet publishing uses the GitHub OIDC token (`id-token: write`) and requires a GitHub-hosted runner version of at least 2.327.1 for NuGet's Node 24 login action.
