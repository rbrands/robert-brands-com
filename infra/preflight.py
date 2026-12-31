"""Read-only checks before any Linux infrastructure deployment."""
import json
import os
import re
import subprocess
import sys
import uuid

WORKBOOK_NAME = "b6fbf3ee-5baa-4e51-8442-f57e6eb3f2a0"


def az(*args):
    result = subprocess.run(
        ["az", *args, "--output", "json", "--only-show-errors"],
        text=True, capture_output=True, check=False,
    )
    if result.returncode:
        raise RuntimeError(f"Azure read failed: {' '.join(args[:3])}")
    return json.loads(result.stdout)


def is_linux_plan(plan):
    return (plan.get("properties") or {}).get("reserved", plan.get("reserved")) is True


def plan_id(site):
    value = (site.get("properties") or {}).get(
        "serverFarmId", site.get("serverFarmId") or site.get("appServicePlanId", ""))
    return value if isinstance(value, str) else ""


def deployment_principals(config, subscription):
    common = ["--name", config["appName"], "--resource-group", config["appResourceGroupName"],
              "--subscription", subscription]
    plan = az("appservice", "plan", "show", "--name", config["planName"],
              "--resource-group", config["centralResourceGroupName"], "--subscription", subscription)
    if not is_linux_plan(plan):
        raise RuntimeError("The configured plan is not Linux.")
    principals = []
    for slot in (None, "dev", "staging"):
        site = az("webapp", "show", *common, *(["--slot", slot] if slot else []))
        expected_id = (f"/subscriptions/{subscription}/resourceGroups/{config['appResourceGroupName']}"
                       f"/providers/Microsoft.Web/sites/{config['appName']}")
        if slot:
            expected_id += f"/slots/{slot}"
        if (site.get("id", "").lower() != expected_id.lower()
                or (site.get("tags") or {}).get("managed-by") != "robert-brands-linux-bicep"
                or "linux" not in site.get("kind", "").lower()
                or plan_id(site).lower() != plan["id"].lower()):
            raise RuntimeError(f"Unexpected app or plan for {slot or 'production'}.")
        identity = site.get("identity") or {}
        if identity.get("type") != "SystemAssigned":
            raise RuntimeError(f"System-assigned identity is missing for {slot or 'production'}.")
        principal_id = identity.get("principalId")
        if not isinstance(principal_id, str):
            raise RuntimeError(f"Principal ID is missing for {slot or 'production'}.")
        principal = str(uuid.UUID(principal_id))
        if principal == str(uuid.UUID(int=0)):
            raise ValueError("An app identity has an empty principal ID.")
        principals.append(principal)
    if len(set(principals)) != 3:
        raise ValueError("The app and slots must have distinct managed identities.")
    return principals


def check_container_partition_key(container):
    resource = container.get("resource", container.get("properties", {}).get("resource", container))
    partition = resource.get("partitionKey") or {}
    if partition.get("paths") != ["/partitionKey"] or partition.get("kind", "Hash") != "Hash":
        raise RuntimeError(
            "Existing Cosmos container has incompatible partition metadata; "
            "expected one Hash partition path /partitionKey. No changes were made."
        )


def check_markdown_storage(config, subscription):
    storage_name = config["markdownStorageAccountName"]
    container_name = config["markdownStorageContainerName"]
    if (not re.fullmatch(r"[a-z0-9]{3,24}", storage_name)
            or not re.fullmatch(r"[a-z0-9][a-z0-9-]{1,61}[a-z0-9]", container_name)
            or "--" in container_name or container_name in {"images", "downloads"}):
        raise ValueError("Invalid Markdown storage account or container name.")
    common = ["--subscription", subscription]
    accounts = az("storage", "account", "list", "--resource-group", config["appResourceGroupName"], *common)
    storage = [account for account in accounts if account["name"].lower() == storage_name]
    if storage:
        if (storage[0].get("tags") or {}).get("managed-by") != "robert-brands-linux-bicep":
            raise RuntimeError("Existing Markdown storage is not owned by this deployment.")
    elif not az("storage", "account", "check-name", "--name", storage_name, *common).get("nameAvailable"):
        raise RuntimeError("Markdown storage account name is not available.")


def check_usage_workbook(config, subscription):
    host = config["siteHostName"]
    if (not isinstance(host, str) or len(host) > 253 or not re.fullmatch(
            r"(?i)(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+"
            r"[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?", host)):
        raise ValueError("Site hostname must be a DNS hostname without a scheme, port or path.")
    workbooks = az("resource", "list", "--resource-group", config["appResourceGroupName"],
                   "--resource-type", "Microsoft.Insights/workbooks", "--subscription", subscription)
    if not isinstance(workbooks, list):
        raise RuntimeError("Could not verify existing workbooks.")
    for workbook in workbooks:
        if (workbook.get("name", "").lower() == WORKBOOK_NAME
                and (workbook.get("tags") or {}).get("managed-by") != "robert-brands-linux-bicep"):
            raise RuntimeError("Existing usage workbook is not owned by this deployment.")


def preflight():
    config = json.loads(os.environ["LINUX_DEPLOYMENT_CONFIG"])
    subscription = os.environ["AZURE_SUBSCRIPTION_ID"]
    central = config["centralResourceGroupName"]
    app_rg = config["appResourceGroupName"]
    app_name = config["appName"]
    region = config["location"].replace(" ", "").lower()
    common = ["--subscription", subscription]
    az("group", "show", "--name", app_rg, *common)
    check_usage_workbook(config, subscription)
    plan = az("appservice", "plan", "show", "--name", config["planName"],
              "--resource-group", central, *common)
    if not is_linux_plan(plan) or plan["location"].replace(" ", "").lower() != region:
        raise RuntimeError("The existing plan must be Linux and in the configured region.")
    if plan.get("sku", {}).get("tier", "").lower() not in {
        "standard", "premium", "premiumv2", "premiumv3", "premiumv4", "isolated", "isolatedv2"
    }:
        raise RuntimeError("The existing plan must support at least two deployment slots (Standard or higher).")
    if int(plan.get("sku", {}).get("capacity") or 0) < 1:
        raise RuntimeError("The existing plan has no worker capacity.")
    vault = az("keyvault", "show", "--name", config["keyVaultName"], *common)
    if not vault.get("properties", {}).get("enableRbacAuthorization"):
        raise RuntimeError("The shared Key Vault must use Azure RBAC, not access policies.")
    if vault["id"].lower().split("/resourcegroups/")[1].split("/")[0] != central.lower():
        raise RuntimeError("The Key Vault is not in the configured central resource group.")
    insights_id = (f"/subscriptions/{subscription}/resourceGroups/{central}"
                   f"/providers/Microsoft.Insights/components/{config['appInsightsName']}")
    az("resource", "show", "--ids", insights_id, *common)
    cosmos_sub = config["cosmosSubscriptionId"]
    target_account = az("account", "show", "--subscription", subscription)
    cosmos_account = az("account", "show", "--subscription", cosmos_sub)
    if target_account["tenantId"].lower() != cosmos_account["tenantId"].lower():
        raise RuntimeError("Target and Cosmos subscriptions must share an Entra tenant.")
    cosmos = az("cosmosdb", "show", "--name", config["cosmosAccountName"],
                "--resource-group", config["cosmosResourceGroupName"], "--subscription", cosmos_sub)
    if cosmos["documentEndpoint"].rstrip("/").lower() != config["cosmosEndpoint"].rstrip("/").lower():
        raise RuntimeError("Configured Cosmos endpoint does not match the existing account.")
    container = az("cosmosdb", "sql", "container", "show", "--account-name", config["cosmosAccountName"],
                   "--resource-group", config["cosmosResourceGroupName"], "--database-name", config["cosmosDatabaseName"],
                   "--name", config["cosmosContainerName"], "--subscription", cosmos_sub)
    check_container_partition_key(container)
    check_markdown_storage(config, subscription)
    # Resource list avoids mistaking an authorization failure for a missing app.
    apps = az("webapp", "list", "--resource-group", app_rg, *common)
    existing = [app for app in apps if app["name"].lower() == app_name.lower()]
    if existing:
        site = existing[0]
        if (site.get("tags") or {}).get("managed-by") != "robert-brands-linux-bicep":
            raise RuntimeError("Existing app is not owned by this Linux deployment; refusing to modify it.")
        if "linux" not in site.get("kind", "").lower() or plan_id(site).lower() != plan["id"].lower():
            raise RuntimeError("Existing app is not Linux on the configured plan.")
    print("Read-only infrastructure preflight passed.")


if __name__ == "__main__":
    try:
        preflight()
    except (KeyError, ValueError, RuntimeError, json.JSONDecodeError) as error:
        print(f"Preflight failed: {error}", file=sys.stderr)
        sys.exit(1)
