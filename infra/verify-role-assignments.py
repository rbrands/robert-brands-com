"""Read and report the app identities' actual Key Vault and Cosmos roles."""
import json
import os
import sys
import time
import uuid
from urllib.parse import urlsplit

from preflight import az

MANAGEMENT_URL = "https://management.azure.com"
VAULT_ROLE = "4633458b-17de-408a-b874-0445c86b69e6"
COSMOS_ROLE = "00000000-0000-0000-0000-000000000002"
STORAGE_ROLE = "2a2b9908-6ea1-4ae2-8e65-a410df84e7d1"


def read_assignments(url):
    assignments = []
    seen = set()
    while url:
        parsed = urlsplit(url)
        if parsed.scheme != "https" or parsed.netloc.lower() != "management.azure.com" or url in seen:
            raise ValueError("Invalid or repeated Azure role assignment page URL")
        seen.add(url)
        try:
            page = az("rest", "--method", "get", "--url", url)
        except RuntimeError as error:
            raise RuntimeError(f"Cannot read role assignments at {parsed.path}") from error
        if not isinstance(page, dict) or not isinstance(page.get("value"), list):
            raise ValueError("Invalid Azure role assignment response")
        assignments.extend(page["value"])
        url = page.get("nextLink")
        if url is not None and not isinstance(url, str):
            raise ValueError("Invalid Azure role assignment continuation")
    return assignments


def normalize(value):
    return str(value or "").rstrip("/").lower()


def matches(assignments, principal, role_id, scope):
    expected = (normalize(principal), normalize(role_id), normalize(scope))
    for assignment in assignments:
        properties = assignment.get("properties") or {}
        actual = (normalize(properties.get("principalId")),
                  normalize(properties.get("roleDefinitionId")),
                  normalize(properties.get("scope")))
        if actual == expected and not properties.get("condition"):
            return True
    return False


def expected_assignments(config, subscription, principal_ids):
    if (not isinstance(principal_ids, list) or len(principal_ids) != 3
            or any(not isinstance(principal, str) for principal in principal_ids)):
        raise ValueError("Expected three app identity IDs")
    principals = [str(uuid.UUID(principal)) for principal in principal_ids]
    if len(set(principals)) != 3 or str(uuid.UUID(int=0)) in principals:
        raise ValueError("App identity IDs must be distinct and nonempty")

    vault = (f"/subscriptions/{subscription}/resourceGroups/{config['centralResourceGroupName']}"
             f"/providers/Microsoft.KeyVault/vaults/{config['keyVaultName']}")
    cosmos = (f"/subscriptions/{config['cosmosSubscriptionId']}/resourceGroups/{config['cosmosResourceGroupName']}"
              f"/providers/Microsoft.DocumentDB/databaseAccounts/{config['cosmosAccountName']}")
    secrets = ["robert-brands-recaptcha-secret", "robert-brands-tinymce-api-key"]
    if config["useAzureAdClientSecret"]:
        secrets.append("robert-brands-azuread-client-secret")

    vault_role = f"/subscriptions/{subscription}/providers/Microsoft.Authorization/roleDefinitions/{VAULT_ROLE}"
    cosmos_role = f"{cosmos}/sqlRoleDefinitions/{COSMOS_ROLE}"
    cosmos_scope = f"{cosmos}/dbs/{config['cosmosDatabaseName']}/colls/{config['cosmosContainerName']}"
    storage_scope = (f"/subscriptions/{subscription}/resourceGroups/{config['appResourceGroupName']}"
                     f"/providers/Microsoft.Storage/storageAccounts/{config['markdownStorageAccountName']}"
                     f"/blobServices/default/containers/{config['markdownStorageContainerName']}")
    storage_role = f"/subscriptions/{subscription}/providers/Microsoft.Authorization/roleDefinitions/{STORAGE_ROLE}"
    expectations = []
    for name, principal in zip(("production", "dev", "staging"), principals):
        for secret in secrets:
            scope = f"{vault}/secrets/{secret}"
            url = f"{MANAGEMENT_URL}{scope}/providers/Microsoft.Authorization/roleAssignments?api-version=2022-04-01"
            expectations.append((name, principal, "Key Vault Secrets User", vault_role, scope, url))
        url = f"{MANAGEMENT_URL}{cosmos}/sqlRoleAssignments?api-version=2024-05-15"
        expectations.append((name, principal, "Cosmos DB Built-in Data Contributor", cosmos_role, cosmos_scope, url))
        url = f"{MANAGEMENT_URL}{storage_scope}/providers/Microsoft.Authorization/roleAssignments?api-version=2022-04-01"
        expectations.append((name, principal, "Storage Blob Data Reader", storage_role, storage_scope, url))
    return expectations


def verify(config, subscription, principal_ids, require_all, attempts=4, delay=10):
    expectations = expected_assignments(config, subscription, principal_ids)
    for attempt in range(attempts if require_all else 1):
        pages = {url: read_assignments(url) for url in dict.fromkeys(item[5] for item in expectations)}
        results = [(item, matches(pages[item[5]], item[1], item[3], item[4])) for item in expectations]
        if all(found for _, found in results) or not require_all or attempt == attempts - 1:
            break
        print(f"Some role assignments are not yet visible; retrying in {delay} seconds.")
        time.sleep(delay)

    for (name, principal, role, _, scope, _), found in results:
        print(f"{'PRESENT' if found else 'MISSING'} | {name} | principal {principal} | {role} | {scope}")
    missing = sum(not found for _, found in results)
    if missing and require_all:
        raise RuntimeError(f"{missing} expected role assignment(s) were not found after deployment")
    if missing:
        print(f"Preview: {missing} assignment(s) are not present yet; applying may create them.")
    else:
        print(f"Verified all {len(results)} expected role assignments.")


if __name__ == "__main__":
    try:
        with open("infra/main.ci.parameters.json", encoding="utf-8") as file:
            parameters = json.load(file)["parameters"]
        if parameters["phase"]["value"] != "roles":
            raise ValueError("Role verification requires the roles phase")
        require_all = os.environ["REQUIRE_ASSIGNMENTS"].lower()
        if require_all not in {"true", "false"}:
            raise ValueError("Invalid role verification mode")
        verify(json.loads(os.environ["LINUX_DEPLOYMENT_CONFIG"]), os.environ["AZURE_SUBSCRIPTION_ID"],
               parameters["principalIds"]["value"], require_all == "true")
    except (OSError, KeyError, ValueError, RuntimeError) as error:
        print(f"Role verification failed: {error}", file=sys.stderr)
        sys.exit(1)
