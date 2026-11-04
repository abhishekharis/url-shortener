# Deploying to Azure

What gets created (all in one resource group, defined in [`infra/main.bicep`](../infra/main.bicep)):

| Resource | Purpose |
|---|---|
| App Service plan + Web App (Linux, .NET 10) | Hosts the app. HTTPS only, TLS 1.2+, health check on `/health` |
| Azure SQL server + serverless database | Stores links and clicks. Pauses when idle |
| Application Insights + Log Analytics | Requests, dependencies, exceptions and logs |

The app applies its own EF Core migrations on startup, so there is no separate database step.

## Prerequisites

- An Azure subscription and the [Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli) (`az login`)
- The [GitHub CLI](https://cli.github.com) (`gh auth login`) if you want to use the commands below

## 1. Provision the infrastructure (once)

```bash
RG=rg-shorty
LOCATION=westeurope            # pick a region close to you

az group create --name $RG --location $LOCATION

# Secrets are read from the environment by infra/main.bicepparam; they are never committed.
export SQL_ADMIN_PASSWORD='<a strong password: 12+ chars, upper, lower, digit, symbol>'
export IP_HASH_SALT="$(openssl rand -base64 32)"

az deployment group create \
  --resource-group $RG \
  --template-file infra/main.bicep \
  --parameters infra/main.bicepparam \
  --query properties.outputs
```

Note the `siteName` and `siteUrl` outputs. The site exists now but is empty until the first deploy.

To pick a different size, pass e.g. `appServiceSku=F1` (free, but no Always On, so the first request after idle is slow).

## 2. Let GitHub deploy without stored secrets (OIDC)

GitHub Actions signs in with a short-lived token instead of a password. The federated credential below trusts only
this repository's `production` environment.

```bash
REPO=abhishekharis/url-shortener
SUB=$(az account show --query id -o tsv)
TENANT=$(az account show --query tenantId -o tsv)

APP_ID=$(az ad app create --display-name shorty-github-deploy --query appId -o tsv)
az ad sp create --id $APP_ID

# Allow it to deploy to this resource group only
az role assignment create --assignee $APP_ID --role Contributor \
  --scope /subscriptions/$SUB/resourceGroups/$RG

az ad app federated-credential create --id $APP_ID --parameters "{
  \"name\": \"github-production\",
  \"issuer\": \"https://token.actions.githubusercontent.com\",
  \"subject\": \"repo:$REPO:environment:production\",
  \"audiences\": [\"api://AzureADTokenExchange\"]
}"
```

## 3. Tell the repository about it

These are repository **variables**, not secrets: none of them is sensitive.

```bash
SITE_NAME=<siteName from step 1>

gh variable set AZURE_CLIENT_ID       --repo $REPO --body "$APP_ID"
gh variable set AZURE_TENANT_ID       --repo $REPO --body "$TENANT"
gh variable set AZURE_SUBSCRIPTION_ID --repo $REPO --body "$SUB"
gh variable set AZURE_WEBAPP_NAME     --repo $REPO --body "$SITE_NAME"
```

The `deploy` job in [`.github/workflows/ci.yml`](../.github/workflows/ci.yml) is skipped while `AZURE_WEBAPP_NAME` is
unset, so CI works before any of this is configured.

## 4. Deploy

Push to `main` (or re-run the workflow). The pipeline builds, runs the unit and integration tests, validates the
Dockerfile and Bicep, and then deploys. It finishes with a smoke test that waits for `/health` to return 200.

The first request after a deploy (or after the database was paused) can take 10-30 seconds.

## Operating it

- **Logs and metrics:** Application Insights -> Logs / Live Metrics / Failures.
- **Change a setting:** App Service -> Environment variables (e.g. `RateLimits__CreatePerMinute`).
- **Connect to the database** to inspect data: Azure portal -> SQL database -> Query editor. The server's firewall only
  allows Azure services; add your IP under Networking if you want to use a desktop client.
- **Tear everything down:** `az group delete --name $RG --yes` (deletes the data too).

## Known limitations of this setup

- The database login is a SQL admin password in an app setting. A stronger setup is Microsoft Entra authentication with
  the web app's managed identity (no password anywhere); it needs a one-time `CREATE USER ... FROM EXTERNAL PROVIDER`.
- Single region, single instance. The redirect cache and the data-protection keys are per instance; to scale out,
  keep keys on shared storage and accept up to 60 seconds of stale redirects after a deactivation.
- Swagger UI is left enabled in production because this is a portfolio project that wants to show its API.
