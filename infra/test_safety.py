import contextlib
import io
import json
import os
import runpy
import unittest
from types import SimpleNamespace
from unittest.mock import mock_open, patch

import preflight

verify = runpy.run_path(os.path.join(os.path.dirname(__file__), "verify-whatif.py"))["verify"]

CONFIG = {
    "location": "westus",
    "centralResourceGroupName": "central",
    "appResourceGroupName": "app-rg",
    "appName": "new-app",
    "planName": "plan",
    "keyVaultName": "vault",
    "appInsightsName": "insights",
    "cosmosSubscriptionId": "old-sub",
    "cosmosResourceGroupName": "old-rg",
    "cosmosAccountName": "account",
    "cosmosDatabaseName": "database",
    "cosmosContainerName": "container",
    "cosmosEndpoint": "https://example.documents.azure.com/",
    "useAzureAdClientSecret": False,
}
ROOT = "/subscriptions/new-sub/resourcegroups/"
APP = ROOT + "app-rg/providers/microsoft.web/sites/new-app"
VAULT = ROOT + "central/providers/microsoft.keyvault/vaults/vault"
COSMOS = "/subscriptions/old-sub/resourcegroups/old-rg/providers/microsoft.documentdb/databaseaccounts/account"
ID = "11111111-1111-1111-1111-111111111111"
PRINCIPALS = [ID, "22222222-2222-2222-2222-222222222222", "33333333-3333-3333-3333-333333333333"]
COSMOS_ROLE = COSMOS + "/sqlroleassignments/" + ID
VAULT_ROLE = VAULT + "/secrets/robert-brands-recaptcha-secret/providers/microsoft.authorization/roleassignments/" + ID
COSMOS_PROPERTIES = {
    "scope": COSMOS + "/dbs/database/colls/container",
    "roleDefinitionId": COSMOS + "/sqlroledefinitions/00000000-0000-0000-0000-000000000002",
    "principalId": ID,
}
VAULT_PROPERTIES = {
    "roleDefinitionId": "/subscriptions/new-sub/providers/microsoft.authorization/roledefinitions/4633458b-17de-408a-b874-0445c86b69e6",
    "principalId": ID,
}


def change(resource, kind="Create", properties=None):
    return {"resourceId": resource, "changeType": kind, "after": {"properties": properties or {}}}


class SafetyTests(unittest.TestCase):
    def run_guard(self, changes, phase="app", principals=None):
        with contextlib.redirect_stdout(io.StringIO()):
            verify(CONFIG, "new-sub", {"changes": changes}, phase, principals)

    def test_allowed_resources_and_scoped_roles(self):
        changes = [change(path) for path in (APP, APP + "/slots/dev", APP + "/slots/staging", APP + "/config/slotconfignames")]
        self.run_guard(changes)
        self.run_guard([change(COSMOS_ROLE, properties=COSMOS_PROPERTIES),
                        change(VAULT_ROLE, properties=VAULT_PROPERTIES)], "roles", PRINCIPALS)

    def test_rejects_changes_to_existing_resources_and_extra_slots(self):
        paths = [
            COSMOS, COSMOS + "/sqldatabases/database",
            COSMOS + "/sqldatabases/database/containers/container",
            ROOT + "central/providers/microsoft.web/serverfarms/plan", VAULT,
            ROOT + "central/providers/microsoft.insights/components/insights",
            ROOT + "app-rg/providers/microsoft.web/sites/windows-app",
            APP + "/slots/other", APP + "/slots/dev/config/web",
            ROOT + "app-rg/providers/microsoft.resources/deployments/linux-site",
        ]
        for path in paths:
            for kind in ("Create", "Modify", "Delete"):
                with self.subTest(path=path, kind=kind), self.assertRaises(ValueError):
                    self.run_guard([change(path, kind)])

    def test_rejects_deletes_unresolved_changes_and_wrong_role_scopes(self):
        for item in [change(APP, kind) for kind in ("Delete", "Ignore", "Unsupported", "Deploy")]:
            with self.subTest(item=item), self.assertRaises(ValueError):
                self.run_guard([item])
        invalid = [
            change(COSMOS_ROLE),
            change(COSMOS_ROLE, properties={**COSMOS_PROPERTIES, "scope": COSMOS}),
            change(VAULT_ROLE),
            change(VAULT_ROLE, properties={"roleDefinitionId": "wrong"}),
            change(COSMOS_ROLE, properties={**COSMOS_PROPERTIES, "principalId": "44444444-4444-4444-4444-444444444444"}),
            change(VAULT_ROLE, properties={**VAULT_PROPERTIES, "principalId": "44444444-4444-4444-4444-444444444444"}),
            change(APP),
        ]
        for item in invalid:
            with self.subTest(item=item), self.assertRaises(ValueError):
                self.run_guard([item], "roles", PRINCIPALS)
        with self.assertRaises(ValueError):
            self.run_guard([change(COSMOS_ROLE, properties=COSMOS_PROPERTIES)])
        with self.assertRaises(ValueError):
            self.run_guard([], "roles", [ID, ID, ID])
        self.run_guard([change(APP, "Ignore"), change(APP + "/slots/dev", "Ignore")], "roles", PRINCIPALS)
        with self.assertRaises(ValueError):
            self.run_guard([change(ROOT + "app-rg/providers/microsoft.web/sites/other", "Ignore")], "roles", PRINCIPALS)

    def test_role_phase_requires_owned_sites_and_distinct_system_identities(self):
        def fake_az(*args):
            if args[:3] == ("appservice", "plan", "show"):
                return {"id": "plan-id", "properties": {"reserved": True}}
            slot = args[args.index("--slot") + 1] if "--slot" in args else None
            index = {None: 0, "dev": 1, "staging": 2}[slot]
            return {"id": APP + ("/slots/" + slot if slot else ""),
                    "tags": {"managed-by": "robert-brands-linux-bicep"}, "kind": "app,linux",
                    "appServicePlanId": "plan-id",
                    "identity": {"type": "SystemAssigned", "principalId": PRINCIPALS[index]}}

        with patch.object(preflight, "az", side_effect=fake_az):
            self.assertEqual(preflight.deployment_principals(CONFIG, "new-sub"), PRINCIPALS)

        def wrong_site(*args):
            result = fake_az(*args)
            if args[:2] == ("webapp", "show"):
                result["tags"] = {}
            return result

        with patch.object(preflight, "az", side_effect=wrong_site), self.assertRaises(RuntimeError):
            preflight.deployment_principals(CONFIG, "new-sub")

        def duplicate_identity(*args):
            result = fake_az(*args)
            if args[:2] == ("webapp", "show"):
                result["identity"]["principalId"] = ID
            return result

        with patch.object(preflight, "az", side_effect=duplicate_identity), self.assertRaises(ValueError):
            preflight.deployment_principals(CONFIG, "new-sub")

        def missing_identity(*args):
            result = fake_az(*args)
            if args[:2] == ("webapp", "show"):
                result["identity"]["principalId"] = None
            return result

        with patch.object(preflight, "az", side_effect=missing_identity), self.assertRaises(RuntimeError):
            preflight.deployment_principals(CONFIG, "new-sub")

    def test_preflight_reads_existing_container_and_rejects_bad_path(self):
        calls = []

        def fake_az(*args):
            calls.append(args)
            if args[:3] == ("appservice", "plan", "show"):
                return {"properties": {"reserved": True}, "location": "westus", "sku": {"tier": "Standard", "capacity": 1}}
            if args[:2] == ("keyvault", "show"):
                return {"id": ROOT + "central/providers/microsoft.keyvault/vaults/vault", "properties": {"enableRbacAuthorization": True}}
            if args[:2] == ("account", "show"):
                return {"tenantId": "tenant"}
            if args[:2] == ("cosmosdb", "show"):
                return {"documentEndpoint": CONFIG["cosmosEndpoint"]}
            if args[:4] == ("cosmosdb", "sql", "container", "show"):
                return {"resource": {"partitionKey": {"paths": ["/partionKey"], "kind": "Hash"}}}
            return {}

        with patch.dict(os.environ, {"LINUX_DEPLOYMENT_CONFIG": json.dumps(CONFIG), "AZURE_SUBSCRIPTION_ID": "new-sub"}):
            with patch.object(preflight, "az", side_effect=fake_az), self.assertRaisesRegex(RuntimeError, "/partitionKey"):
                preflight.preflight()
        container_call = next(call for call in calls if call[:4] == ("cosmosdb", "sql", "container", "show"))
        self.assertIn("old-sub", container_call)
        self.assertNotIn(("webapp", "list"), [call[:2] for call in calls])

    def test_linux_plan_requires_reserved_true_in_supported_response_shapes(self):
        self.assertTrue(preflight.is_linux_plan({"properties": {"reserved": True}}))
        self.assertTrue(preflight.is_linux_plan({"reserved": True}))
        self.assertFalse(preflight.is_linux_plan({"properties": {"reserved": False}}))
        self.assertFalse(preflight.is_linux_plan({}))
        self.assertFalse(preflight.is_linux_plan({"reserved": True, "properties": {"reserved": False}}))

    def test_application_deploy_requires_a_linux_plan(self):
        for reserved in (True, False):
            with self.subTest(reserved=reserved):
                calls = []

                def fake_run(args, **kwargs):
                    calls.append(args[1:3])
                    if args[1:3] == ["webapp", "show"]:
                        result = {"tags": {"managed-by": "robert-brands-linux-bicep"},
                                  "kind": "app,linux", "appServicePlanId": "plan-id",
                                  "defaultHostName": "example.azurewebsites.net"}
                    elif args[1:3] == ["appservice", "plan"]:
                        result = {"id": "plan-id", "properties": {"reserved": reserved}}
                    elif args[1:3] == ["webapp", "config"]:
                        result = {"linuxFxVersion": "DOTNETCORE|10.0"}
                    else:
                        result = {}
                    return SimpleNamespace(returncode=0, stdout=json.dumps(result))

                env = {"LINUX_DEPLOYMENT_CONFIG": json.dumps(CONFIG), "AZURE_SUBSCRIPTION_ID": "new-sub",
                       "TARGET": "dev", "GITHUB_OUTPUT": "output"}
                with patch.dict(os.environ, env), patch("subprocess.run", side_effect=fake_run), \
                        patch("builtins.open", mock_open()), contextlib.redirect_stdout(io.StringIO()), \
                        contextlib.redirect_stderr(io.StringIO()):
                    if reserved:
                        runpy.run_path(os.path.join(os.path.dirname(__file__), "deploy-app.py"))
                    else:
                        with self.assertRaises(SystemExit):
                            runpy.run_path(os.path.join(os.path.dirname(__file__), "deploy-app.py"))
                self.assertEqual(["webapp", "deploy"] in calls, reserved)

    def test_partition_key_metadata_shapes_and_hierarchical_rejection(self):
        preflight.check_container_partition_key({"resource": {"partitionKey": {"paths": ["/partitionKey"], "kind": "Hash"}}})
        preflight.check_container_partition_key({"properties": {"resource": {"partitionKey": {"paths": ["/partitionKey"]}}}})
        for partition in ({}, {"paths": ["/partitionKey", "/other"]}, {"paths": ["/partitionKey"], "kind": "MultiHash"}):
            with self.subTest(partition=partition), self.assertRaises(RuntimeError):
                preflight.check_container_partition_key({"resource": {"partitionKey": partition}})


if __name__ == "__main__":
    unittest.main()
