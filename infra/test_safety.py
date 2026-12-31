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
role_checks = runpy.run_path(os.path.join(os.path.dirname(__file__), "verify-role-assignments.py"))
swap_checks = runpy.run_path(os.path.join(os.path.dirname(__file__), "verify-swap-targets.py"))

CONFIG = {
    "location": "westus",
    "centralResourceGroupName": "central",
    "appResourceGroupName": "app-rg",
    "appName": "new-app",
    "siteHostName": "example.test",
    "planName": "plan",
    "keyVaultName": "vault",
    "appInsightsName": "insights",
    "cosmosSubscriptionId": "old-sub",
    "cosmosResourceGroupName": "old-rg",
    "cosmosAccountName": "account",
    "cosmosDatabaseName": "database",
    "cosmosContainerName": "container",
    "cosmosEndpoint": "https://example.documents.azure.com/",
    "markdownStorageAccountName": "markdownstorage123",
    "markdownStorageContainerName": "markdown",
    "useAzureAdClientSecret": False,
}
ROOT = "/subscriptions/new-sub/resourcegroups/"
APP = ROOT + "app-rg/providers/microsoft.web/sites/new-app"
VAULT = ROOT + "central/providers/microsoft.keyvault/vaults/vault"
COSMOS = "/subscriptions/old-sub/resourcegroups/old-rg/providers/microsoft.documentdb/databaseaccounts/account"
STORAGE = ROOT + "app-rg/providers/microsoft.storage/storageaccounts/markdownstorage123"
WORKBOOK = ROOT + "app-rg/providers/microsoft.insights/workbooks/" + preflight.WORKBOOK_NAME
STORAGE_CONTAINER = STORAGE + "/blobservices/default/containers/markdown"
IMAGES_CONTAINER = STORAGE + "/blobservices/default/containers/images"
DOWNLOADS_CONTAINER = STORAGE + "/blobservices/default/containers/downloads"
ID = "11111111-1111-1111-1111-111111111111"
PRINCIPALS = [ID, "22222222-2222-2222-2222-222222222222", "33333333-3333-3333-3333-333333333333"]
COSMOS_ROLE = COSMOS + "/sqlroleassignments/" + ID
VAULT_ROLE = VAULT + "/secrets/robert-brands-recaptcha-secret/providers/microsoft.authorization/roleassignments/" + ID
STORAGE_ASSIGNMENT = STORAGE_CONTAINER + "/providers/microsoft.authorization/roleassignments/" + ID
STORAGE_PROPERTIES = {
    "roleDefinitionId": "/subscriptions/new-sub/providers/microsoft.authorization/roledefinitions/2a2b9908-6ea1-4ae2-8e65-a410df84e7d1",
    "principalId": ID,
}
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
        self.run_guard([change(STORAGE), change(STORAGE + "/blobservices/default"),
                        change(STORAGE_CONTAINER), change(IMAGES_CONTAINER), change(DOWNLOADS_CONTAINER)])
        self.run_guard([change(WORKBOOK), change(WORKBOOK, "Modify")])
        self.run_guard([change(WORKBOOK, "Ignore")], "roles", PRINCIPALS)
        self.run_guard([change(IMAGES_CONTAINER, "Ignore"), change(DOWNLOADS_CONTAINER, "Ignore")], "roles", PRINCIPALS)
        self.run_guard([change(COSMOS_ROLE, properties=COSMOS_PROPERTIES),
                        change(VAULT_ROLE, properties=VAULT_PROPERTIES),
                        change(STORAGE_ASSIGNMENT, properties=STORAGE_PROPERTIES)], "roles", PRINCIPALS)

    def test_rejects_changes_to_existing_resources_and_extra_slots(self):
        paths = [
            COSMOS, COSMOS + "/sqldatabases/database",
            COSMOS + "/sqldatabases/database/containers/container",
            ROOT + "central/providers/microsoft.web/serverfarms/plan", VAULT,
            ROOT + "central/providers/microsoft.insights/components/insights",
            ROOT + "app-rg/providers/microsoft.web/sites/windows-app",
            APP + "/slots/other", APP + "/slots/dev/config/web",
            STORAGE + "/blobservices/default/containers/other",
            ROOT + "app-rg/providers/microsoft.resources/deployments/linux-site",
            ROOT + "app-rg/providers/microsoft.insights/workbooks/11111111-1111-1111-1111-111111111111",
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
            change(STORAGE_ASSIGNMENT, properties={**STORAGE_PROPERTIES, "principalId": "44444444-4444-4444-4444-444444444444"}),
            change(STORAGE_ASSIGNMENT, properties={**STORAGE_PROPERTIES, "roleDefinitionId": "wrong"}),
            change(STORAGE_ASSIGNMENT, properties={**STORAGE_PROPERTIES, "scope": STORAGE}),
            change(STORAGE + "/providers/microsoft.authorization/roleassignments/" + ID, properties=STORAGE_PROPERTIES),
            change(IMAGES_CONTAINER + "/providers/microsoft.authorization/roleassignments/" + ID, properties=STORAGE_PROPERTIES),
            change(DOWNLOADS_CONTAINER + "/providers/microsoft.authorization/roleassignments/" + ID, properties=STORAGE_PROPERTIES),
            change(APP),
        ]
        for item in invalid:
            with self.subTest(item=item), self.assertRaises(ValueError):
                self.run_guard([item], "roles", PRINCIPALS)
        with self.assertRaises(ValueError):
            self.run_guard([change(COSMOS_ROLE, properties=COSMOS_PROPERTIES)])
        with self.assertRaises(ValueError):
            self.run_guard([change(IMAGES_CONTAINER, "Delete")])
        with self.assertRaises(ValueError):
            self.run_guard([change(DOWNLOADS_CONTAINER, "Delete")])
        for kind in ("Delete", "Ignore"):
            with self.assertRaises(ValueError):
                self.run_guard([change(WORKBOOK, kind)])
        with self.assertRaises(ValueError):
            self.run_guard([change(WORKBOOK, "Modify")], "roles", PRINCIPALS)
        with self.assertRaises(ValueError):
            self.run_guard([], "roles", [ID, ID, ID])
        self.run_guard([change(APP, "Ignore"), change(APP + "/slots/dev", "Ignore")], "roles", PRINCIPALS)
        with self.assertRaises(ValueError):
            self.run_guard([change(ROOT + "app-rg/providers/microsoft.web/sites/other", "Ignore")], "roles", PRINCIPALS)

    def test_only_the_specified_app_certificates_may_be_ignored(self):
        prefix = ROOT + "app-rg/providers/microsoft.web/certificates/"
        certificates = [prefix + f"{domain}-new-app" for domain in
                        ("robert-brands.com", "www.robert-brands.com", "www.robert-brands.de")]
        for phase, principals in (("app", None), ("roles", PRINCIPALS)):
            self.run_guard([change(cert, "Ignore") for cert in certificates], phase, principals)
            for cert in certificates:
                for kind in ("Create", "Modify", "Delete"):
                    with self.subTest(phase=phase, cert=cert, kind=kind), self.assertRaises(ValueError):
                        self.run_guard([change(cert, kind)], phase, principals)
            for cert in (prefix + "other.example-new-app",
                         prefix + "robert-brands.de-new-app",
                         prefix + "robert-brands.com-other-app",
                         ROOT + "other-rg/providers/microsoft.web/certificates/robert-brands.com-new-app"):
                with self.subTest(phase=phase, cert=cert), self.assertRaises(ValueError):
                    self.run_guard([change(cert, "Ignore")], phase, principals)

    def test_unsafe_change_error_identifies_resource(self):
        unknown = ROOT + "app-rg/providers/microsoft.web/certificates/unknown-new-app"
        with self.assertRaisesRegex(ValueError, "Unsafe change type: ignore.*unknown-new-app"):
            self.run_guard([change(unknown, "Ignore")])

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
            if args[:2] == ("resource", "list"):
                return []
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
                output = io.StringIO()
                with patch.dict(os.environ, env), patch("subprocess.run", side_effect=fake_run), \
                        patch("builtins.open", mock_open()) as github_output, contextlib.redirect_stdout(output), \
                        contextlib.redirect_stderr(io.StringIO()):
                    if reserved:
                        runpy.run_path(os.path.join(os.path.dirname(__file__), "deploy-app.py"))
                    else:
                        with self.assertRaises(SystemExit):
                            runpy.run_path(os.path.join(os.path.dirname(__file__), "deploy-app.py"))
                self.assertEqual(["webapp", "deploy"] in calls, reserved)
                self.assertIn("Checking target: app=new-app, resource group=app-rg, slot=dev.", output.getvalue())
                if reserved:
                    self.assertIn("Target verified: owned Linux app, plan=plan, runtime=.NET 10.", output.getvalue())
                    self.assertIn("App URL: https://example.azurewebsites.net", output.getvalue())
                    self.assertIn("Azure CLI deployment to dev completed successfully.", output.getvalue())
                    github_output().write.assert_called_once_with("health_url=https://example.azurewebsites.net/health\n")
                else:
                    self.assertNotIn("Target verified", output.getvalue())

    def test_application_deploy_reports_azure_cli_error(self):
        error_message = ""

        def fake_run(args, **kwargs):
            if args[1:3] == ["webapp", "show"]:
                result = {"tags": {"managed-by": "robert-brands-linux-bicep"},
                          "kind": "app,linux", "appServicePlanId": "plan-id",
                          "defaultHostName": "example.azurewebsites.net"}
            elif args[1:3] == ["appservice", "plan"]:
                result = {"id": "plan-id", "properties": {"reserved": True}}
            elif args[1:3] == ["webapp", "config"]:
                result = {"linuxFxVersion": "DOTNETCORE|10.0"}
            else:
                return SimpleNamespace(returncode=1, stdout="not logged", stderr=error_message)
            return SimpleNamespace(returncode=0, stdout=json.dumps(result), stderr="")

        env = {"LINUX_DEPLOYMENT_CONFIG": json.dumps(CONFIG), "AZURE_SUBSCRIPTION_ID": "new-sub",
               "TARGET": "dev", "GITHUB_OUTPUT": "output"}
        for error_message, expected in (("ERROR: deployment timed out", "ERROR: deployment timed out"),
                                        ("", "Azure CLI did not provide an error message.")):
            with self.subTest(error_message=error_message):
                errors = io.StringIO()
                with patch.dict(os.environ, env), patch("subprocess.run", side_effect=fake_run), \
                        patch("builtins.open", mock_open()) as github_output, contextlib.redirect_stdout(io.StringIO()), \
                        contextlib.redirect_stderr(errors), self.assertRaises(SystemExit) as exit_error:
                    runpy.run_path(os.path.join(os.path.dirname(__file__), "deploy-app.py"))
                self.assertEqual(exit_error.exception.code, 1)
                self.assertIn(expected, errors.getvalue())
                self.assertNotIn("not logged", errors.getvalue())
                github_output.assert_not_called()

    def test_swap_verifies_both_owned_linux_targets(self):
        def fake_az(*args):
            if args[:3] == ("appservice", "plan", "show"):
                return {"id": "plan-id", "reserved": True}
            target = "staging" if "--slot" in args else "production"
            if args[:3] == ("webapp", "config", "show"):
                return {"linuxFxVersion": "DOTNETCORE|10.0"}
            return {"id": APP + ("/slots/staging" if target == "staging" else ""),
                    "tags": {"managed-by": "robert-brands-linux-bicep"}, "kind": "app,linux",
                    "appServicePlanId": "plan-id", "defaultHostName": target + ".azurewebsites.net"}

        verify_swap = swap_checks["verify"]
        with patch.dict(verify_swap.__globals__, {"az": fake_az}):
            app, group, urls = verify_swap(CONFIG, "new-sub")
        self.assertEqual((app, group), ("new-app", "app-rg"))
        self.assertEqual(urls, {"production": "https://production.azurewebsites.net/health",
                                "staging": "https://staging.azurewebsites.net/health"})

        for field, value in (("id", APP), ("tags", {}), ("appServicePlanId", "other-plan"),
                             ("defaultHostName", "invalid\nhost")):
            def invalid_staging(*args):
                result = fake_az(*args)
                if args[:2] == ("webapp", "show") and "--slot" in args:
                    result[field] = value
                return result
            with self.subTest(field=field), patch.dict(verify_swap.__globals__, {"az": invalid_staging}), \
                    self.assertRaises((ValueError, RuntimeError)):
                verify_swap(CONFIG, "new-sub")

        def invalid_production_runtime(*args):
            result = fake_az(*args)
            if args[:3] == ("webapp", "config", "show") and "--slot" not in args:
                result["linuxFxVersion"] = "DOTNETCORE|8.0"
            return result
        with patch.dict(verify_swap.__globals__, {"az": invalid_production_runtime}), \
                self.assertRaises(RuntimeError):
            verify_swap(CONFIG, "new-sub")

    def test_partition_key_metadata_shapes_and_hierarchical_rejection(self):
        preflight.check_container_partition_key({"resource": {"partitionKey": {"paths": ["/partitionKey"], "kind": "Hash"}}})
        preflight.check_container_partition_key({"properties": {"resource": {"partitionKey": {"paths": ["/partitionKey"]}}}})
        for partition in ({}, {"paths": ["/partitionKey", "/other"]}, {"paths": ["/partitionKey"], "kind": "MultiHash"}):
            with self.subTest(partition=partition), self.assertRaises(RuntimeError):
                preflight.check_container_partition_key({"resource": {"partitionKey": partition}})

    def test_markdown_storage_rejects_unowned_or_unavailable_accounts(self):
        for tags in ({}, {"managed-by": "other"}):
            with self.subTest(tags=tags), patch.object(preflight, "az", return_value=[
                    {"name": CONFIG["markdownStorageAccountName"], "tags": tags}]), self.assertRaises(RuntimeError):
                preflight.check_markdown_storage(CONFIG, "new-sub")
        with patch.object(preflight, "az", side_effect=[[], {"nameAvailable": False}]), self.assertRaises(RuntimeError):
            preflight.check_markdown_storage(CONFIG, "new-sub")
        with patch.object(preflight, "az", side_effect=[[], {"nameAvailable": True}]):
            preflight.check_markdown_storage(CONFIG, "new-sub")
        with patch.object(preflight, "az", return_value=[{
                "name": CONFIG["markdownStorageAccountName"], "tags": {"managed-by": "robert-brands-linux-bicep"}}]):
            preflight.check_markdown_storage(CONFIG, "new-sub")
        with self.assertRaises(ValueError):
            preflight.check_markdown_storage({**CONFIG, "markdownStorageContainerName": "bad--name"}, "new-sub")
        with self.assertRaises(ValueError):
            preflight.check_markdown_storage({**CONFIG, "markdownStorageContainerName": "images"}, "new-sub")
        with self.assertRaises(ValueError):
            verify({**CONFIG, "markdownStorageContainerName": "images"}, "new-sub", {"changes": []}, "app")
        with self.assertRaises(ValueError):
            preflight.check_markdown_storage({**CONFIG, "markdownStorageContainerName": "downloads"}, "new-sub")
        with self.assertRaises(ValueError):
            verify({**CONFIG, "markdownStorageContainerName": "downloads"}, "new-sub", {"changes": []}, "app")

    def test_workbook_preflight_checks_hostname_and_ownership(self):
        for host in ("https://example.test", "example.test/path", "example.test:443", "-bad.test", "example..test"):
            with self.subTest(host=host), self.assertRaises(ValueError):
                preflight.check_usage_workbook({**CONFIG, "siteHostName": host}, "new-sub")
        for tags in ({}, {"managed-by": "other"}):
            with self.subTest(tags=tags), patch.object(preflight, "az", return_value=[
                    {"name": preflight.WORKBOOK_NAME, "tags": tags}]), self.assertRaises(RuntimeError):
                preflight.check_usage_workbook(CONFIG, "new-sub")
        with patch.object(preflight, "az", return_value=[
                {"name": preflight.WORKBOOK_NAME, "tags": {"managed-by": "robert-brands-linux-bicep"}}]):
            preflight.check_usage_workbook(CONFIG, "new-sub")
        with patch.object(preflight, "az", return_value=[]):
            preflight.check_usage_workbook(CONFIG, "new-sub")
        with patch.object(preflight, "az", return_value={}), self.assertRaises(RuntimeError):
            preflight.check_usage_workbook(CONFIG, "new-sub")

    def test_role_report_checks_each_identity_role_and_scope(self):
        expected = role_checks["expected_assignments"](CONFIG, "new-sub", PRINCIPALS)
        assignments = {}
        for _, principal, _, role, scope, url in expected:
            assignments.setdefault(url, []).append({"properties": {
                "principalId": principal, "roleDefinitionId": role, "scope": scope,
            }})
        output = io.StringIO()
        with patch.dict(role_checks["verify"].__globals__, {"read_assignments": assignments.__getitem__}), \
                contextlib.redirect_stdout(output):
            role_checks["verify"](CONFIG, "new-sub", PRINCIPALS, True, attempts=1)
        self.assertEqual(output.getvalue().count("PRESENT |"), 12)
        for label in ("production", "dev", "staging"):
            self.assertIn(f"| {label} |", output.getvalue())
        self.assertIn("Verified all 12 expected role assignments.", output.getvalue())

        optional = {**CONFIG, "useAzureAdClientSecret": True}
        self.assertEqual(len(role_checks["expected_assignments"](optional, "new-sub", PRINCIPALS)), 15)

    def test_missing_or_conditional_role_is_not_reported_as_verified(self):
        expected = role_checks["expected_assignments"](CONFIG, "new-sub", PRINCIPALS)
        assignments = {}
        for index, (_, principal, _, role, scope, url) in enumerate(expected):
            properties = {"principalId": principal, "roleDefinitionId": role, "scope": scope}
            if index == 0:
                properties["condition"] = "restricted"
            assignments.setdefault(url, []).append({"properties": properties})
        output = io.StringIO()
        with patch.dict(role_checks["verify"].__globals__, {"read_assignments": assignments.__getitem__}), \
                contextlib.redirect_stdout(output):
            role_checks["verify"](CONFIG, "new-sub", PRINCIPALS, False)
            with self.assertRaisesRegex(RuntimeError, "1 expected role assignment"):
                role_checks["verify"](CONFIG, "new-sub", PRINCIPALS, True, attempts=1)
        self.assertIn("MISSING | production", output.getvalue())
        self.assertIn("Preview: 1 assignment(s) are not present yet", output.getvalue())

    def test_role_match_rejects_wrong_principal_role_or_scope(self):
        _, principal, _, role, scope, _ = role_checks["expected_assignments"](CONFIG, "new-sub", PRINCIPALS)[0]
        properties = {"principalId": principal, "roleDefinitionId": role, "scope": scope}
        for field in properties:
            with self.subTest(field=field):
                assignment = {"properties": {**properties, field: "wrong"}}
                self.assertFalse(role_checks["matches"]([assignment], principal, role, scope))
        self.assertTrue(role_checks["matches"]([{"properties": properties}], principal, role, scope))

    def test_role_verification_retries_until_assignments_are_visible(self):
        expected = role_checks["expected_assignments"](CONFIG, "new-sub", PRINCIPALS)
        assignments = {}
        for _, principal, _, role, scope, url in expected:
            assignments.setdefault(url, []).append({"properties": {
                "principalId": principal, "roleDefinitionId": role, "scope": scope,
            }})
        calls = []
        def read(url):
            calls.append(url)
            return [] if len(calls) <= len(assignments) else assignments[url]
        sleeps = []
        output = io.StringIO()
        with patch.dict(role_checks["verify"].__globals__,
                        {"read_assignments": read, "time": SimpleNamespace(sleep=sleeps.append)}), \
                contextlib.redirect_stdout(output):
            role_checks["verify"](CONFIG, "new-sub", PRINCIPALS, True, attempts=2, delay=1)
        self.assertEqual(sleeps, [1])
        self.assertIn("retrying", output.getvalue())
        self.assertEqual(output.getvalue().count("PRESENT |"), 12)

    def test_role_read_paginates_and_rejects_untrusted_continuations(self):
        first = "https://management.azure.com/first"
        second = "https://management.azure.com/second"
        pages = {first: {"value": [{"id": "first"}], "nextLink": second},
                 second: {"value": [{"id": "second"}]}}
        def fake_az(*args):
            return pages[args[-1]]
        with patch.dict(role_checks["read_assignments"].__globals__, {"az": fake_az}):
            self.assertEqual(len(role_checks["read_assignments"](first)), 2)
            pages[first]["nextLink"] = "https://example.com/next"
            with self.assertRaises(ValueError):
                role_checks["read_assignments"](first)
            pages[first] = {"value": "invalid"}
            with self.assertRaisesRegex(ValueError, "Invalid Azure role assignment response"):
                role_checks["read_assignments"](first)

    def test_whatif_reports_unchanged_resources(self):
        output = io.StringIO()
        with contextlib.redirect_stdout(output):
            verify(CONFIG, "new-sub", {"changes": [change(APP, "NoChange")]}, "app")
        self.assertIn(f"nochange: {APP}", output.getvalue())


if __name__ == "__main__":
    unittest.main()
