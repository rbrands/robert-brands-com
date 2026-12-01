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


def verify(config, subscription, result):
    subscription = subscription.lower()
    root = f"/subscriptions/{subscription}/resourcegroups/"
    app = (root + config["appResourceGroupName"] + "/providers/Microsoft.Web/sites/" + config["appName"]).lower()
    vault = (root + config["centralResourceGroupName"] + "/providers/Microsoft.KeyVault/vaults/" + config["keyVaultName"]).lower()
    cosmos = (f"/subscriptions/{config['cosmosSubscriptionId']}/resourcegroups/{config['cosmosResourceGroupName']}"
              f"/providers/Microsoft.DocumentDB/databaseAccounts/{config['cosmosAccountName']}").lower()
    secret_names = {"robert-brands-recaptcha-secret", "robert-brands-tinymce-api-key"}
    if config["useAzureAdClientSecret"]:
        secret_names.add("robert-brands-azuread-client-secret")
    changes = result.get("changes")
    if not isinstance(changes, list):
        raise ValueError("What-if output has no changes array")
    allowed_sites = {app, app + "/slots/dev", app + "/slots/staging", app + "/config/slotconfignames"}
    for change in changes:
        kind = change["changeType"].lower()
        if kind == "nochange":
            continue
        if kind not in {"create", "modify"}:
            raise ValueError(f"Unsafe change type: {kind}")
        resource = change["resourceId"].lower()
        allowed_app = resource in allowed_sites
        allowed_cosmos = bool(re.fullmatch(re.escape(cosmos + "/sqlroleassignments/") + GUID, resource))
        allowed_vault = any(re.fullmatch(re.escape(vault + "/secrets/" + name + "/providers/microsoft.authorization/roleassignments/") + GUID, resource)
                            for name in secret_names)
        if not (allowed_app or allowed_cosmos or allowed_vault):
            raise ValueError(f"Unexpected resource change: {resource}")
        if allowed_cosmos:
            properties = (change.get("after") or {}).get("properties") or {}
            expected_scope = f"{cosmos}/dbs/{config['cosmosDatabaseName']}/colls/{config['cosmosContainerName']}".lower()
            expected_role = cosmos + "/sqlroledefinitions/00000000-0000-0000-0000-000000000002"
            if (str(properties.get("scope", "")).lower() != expected_scope or
                    str(properties.get("roleDefinitionId", "")).lower() != expected_role):
                raise ValueError("Cosmos role scope or definition is unexpected or unresolved")
        if allowed_vault:
            properties = (change.get("after") or {}).get("properties") or {}
            expected_role = f"/subscriptions/{subscription}/providers/microsoft.authorization/roledefinitions/4633458b-17de-408a-b874-0445c86b69e6"
            if str(properties.get("roleDefinitionId", "")).lower() != expected_role:
                raise ValueError("Key Vault role definition is unexpected or unresolved")
        print(f"{kind}: {resource}")
        print_delta(change.get("delta"))
    print("What-if contains no deletes or changes outside approved resources.")


if __name__ == "__main__":
    try:
        with open(sys.argv[1], encoding="utf-8") as file:
            verify(json.loads(os.environ["LINUX_DEPLOYMENT_CONFIG"]), os.environ["AZURE_SUBSCRIPTION_ID"], json.load(file))
    except (OSError, KeyError, ValueError, json.JSONDecodeError) as error:
        print(f"Unsafe or invalid what-if: {error}", file=sys.stderr)
        sys.exit(1)
