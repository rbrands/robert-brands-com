"""Reject deletions and changes outside the explicitly owned deployment scopes."""
import json
import os
import re
import sys

GUID = r"[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}"


def print_delta(items):
    for item in items or []:
        path = item.get("path", "")
        kind = item.get("propertyChangeType", "")
        if path:
            print(f"  {kind}: {path}")
        print_delta(item.get("children"))


def verify(config, subscription, result, phase, principal_ids=None):
    if phase not in {"app", "roles"}:
        raise ValueError("Invalid deployment phase")
    principals = {str(principal).lower() for principal in (principal_ids or [])}
    if phase == "roles" and (len(principals) != 3 or any(not re.fullmatch(GUID, p) for p in principals)):
        raise ValueError("Expected three distinct managed identity IDs")
    subscription = subscription.lower()
    root = f"/subscriptions/{subscription}/resourcegroups/"
    app = (root + config["appResourceGroupName"] + "/providers/Microsoft.Web/sites/" + config["appName"]).lower()
    vault = (root + config["centralResourceGroupName"] + "/providers/Microsoft.KeyVault/vaults/" + config["keyVaultName"]).lower()
    cosmos = (f"/subscriptions/{config['cosmosSubscriptionId']}/resourcegroups/{config['cosmosResourceGroupName']}"
              f"/providers/Microsoft.DocumentDB/databaseAccounts/{config['cosmosAccountName']}").lower()
    storage = (root + config["appResourceGroupName"] + "/providers/Microsoft.Storage/storageAccounts/"
               + config["markdownStorageAccountName"]).lower()
    blob_service = storage + "/blobservices/default"
    container = blob_service + "/containers/" + config["markdownStorageContainerName"].lower()
    images = blob_service + "/containers/images"
    downloads = blob_service + "/containers/downloads"
    if container in {images, downloads}:
        raise ValueError("Markdown and public containers must be distinct")
    storage_resources = {storage, blob_service, container, images, downloads}
    workbook = (root + config["appResourceGroupName"] +
                "/providers/microsoft.insights/workbooks/b6fbf3ee-5baa-4e51-8442-f57e6eb3f2a0").lower()
    secret_names = {"robert-brands-recaptcha-secret", "robert-brands-tinymce-api-key"}
    if config["useAzureAdClientSecret"]:
        secret_names.add("robert-brands-azuread-client-secret")
    changes = result.get("changes")
    if not isinstance(changes, list):
        raise ValueError("What-if output has no changes array")
    allowed_sites = {app, app + "/slots/dev", app + "/slots/staging", app + "/config/slotconfignames"}
    certificate_root = (root + config["appResourceGroupName"] + "/providers/Microsoft.Web/certificates/").lower()
    ignored_certificates = {
        certificate_root + f"{domain}-{config['appName']}".lower()
        for domain in ("robert-brands.com", "www.robert-brands.com", "www.robert-brands.de")
    }
    for change in changes:
        kind = change["changeType"].lower()
        if kind == "nochange":
            print(f"nochange: {change['resourceId'].lower()}")
            continue
        resource = change["resourceId"].lower()
        if kind == "ignore" and resource in ignored_certificates:
            print(f"ignore existing domain certificate: {resource}")
            continue
        if phase == "roles" and kind == "ignore" and resource in allowed_sites | storage_resources | {workbook}:
            print(f"ignore existing app, storage or workbook resource: {resource}")
            continue
        if kind not in {"create", "modify"}:
            raise ValueError(f"Unsafe change type: {kind}: {resource}")
        allowed_app = phase == "app" and resource in allowed_sites
        allowed_storage = phase == "app" and resource in storage_resources
        allowed_workbook = phase == "app" and resource == workbook
        allowed_storage_role = phase == "roles" and bool(re.fullmatch(
            re.escape(container + "/providers/microsoft.authorization/roleassignments/") + GUID, resource))
        allowed_cosmos = phase == "roles" and bool(re.fullmatch(re.escape(cosmos + "/sqlroleassignments/") + GUID, resource))
        allowed_vault = phase == "roles" and any(
            re.fullmatch(re.escape(vault + "/secrets/" + name + "/providers/microsoft.authorization/roleassignments/") + GUID, resource)
            for name in secret_names)
        if not (allowed_app or allowed_storage or allowed_workbook or allowed_storage_role or allowed_cosmos or allowed_vault):
            raise ValueError(f"Unexpected resource change: {resource}")
        if allowed_storage_role:
            properties = (change.get("after") or {}).get("properties") or {}
            expected_role = f"/subscriptions/{subscription}/providers/microsoft.authorization/roledefinitions/2a2b9908-6ea1-4ae2-8e65-a410df84e7d1"
            if (str(properties.get("roleDefinitionId", "")).lower() != expected_role or
                    str(properties.get("principalId", "")).lower() not in principals or
                    str(properties.get("scope", container)).lower() != container):
                raise ValueError("Storage role scope, definition or principal is unexpected or unresolved")
        if allowed_cosmos:
            properties = (change.get("after") or {}).get("properties") or {}
            expected_scope = f"{cosmos}/dbs/{config['cosmosDatabaseName']}/colls/{config['cosmosContainerName']}".lower()
            expected_role = cosmos + "/sqlroledefinitions/00000000-0000-0000-0000-000000000002"
            if (str(properties.get("scope", "")).lower() != expected_scope or
                    str(properties.get("roleDefinitionId", "")).lower() != expected_role or
                    str(properties.get("principalId", "")).lower() not in principals):
                raise ValueError("Cosmos role scope or definition is unexpected or unresolved")
        if allowed_vault:
            properties = (change.get("after") or {}).get("properties") or {}
            expected_role = f"/subscriptions/{subscription}/providers/microsoft.authorization/roledefinitions/4633458b-17de-408a-b874-0445c86b69e6"
            if (str(properties.get("roleDefinitionId", "")).lower() != expected_role or
                    str(properties.get("principalId", "")).lower() not in principals):
                raise ValueError("Key Vault role definition is unexpected or unresolved")
        print(f"{kind}: {resource}")
        print_delta(change.get("delta"))
    print("What-if contains no deletes or changes outside approved resources.")


if __name__ == "__main__":
    try:
        with open("infra/main.ci.parameters.json", encoding="utf-8") as file:
            parameters = json.load(file)["parameters"]
        phase = os.environ["DEPLOYMENT_PHASE"]
        if parameters["phase"]["value"] != phase:
            raise ValueError("Deployment phase does not match parameters")
        with open(sys.argv[1], encoding="utf-8") as file:
            verify(json.loads(os.environ["LINUX_DEPLOYMENT_CONFIG"]), os.environ["AZURE_SUBSCRIPTION_ID"],
                   json.load(file), phase, parameters.get("principalIds", {}).get("value"))
    except (OSError, KeyError, ValueError, json.JSONDecodeError) as error:
        print(f"Unsafe or invalid what-if: {error}", file=sys.stderr)
        sys.exit(1)
