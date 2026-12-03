"""Verify the explicitly selected Linux app and deploy the published zip."""
import json
import os
import subprocess
import sys

from preflight import is_linux_plan, plan_id


def az(*args):
    result = subprocess.run(["az", *args, "--output", "json", "--only-show-errors"],
                            capture_output=True, text=True, check=False)
    if result.returncode:
        details = result.stderr.strip() or "Azure CLI did not provide an error message."
        raise RuntimeError(f"Azure operation failed: {' '.join(args[:3])} "
                           f"(exit code {result.returncode}): {details}")
    return json.loads(result.stdout) if result.stdout.strip() else None


try:
    config = json.loads(os.environ["LINUX_DEPLOYMENT_CONFIG"])
    target = os.environ["TARGET"]
    if target not in {"dev", "staging", "production"}:
        raise ValueError("Invalid target")
    subscription = os.environ["AZURE_SUBSCRIPTION_ID"]
    group = config["appResourceGroupName"]
    app = config["appName"]
    base = ["--name", app, "--resource-group", group, "--subscription", subscription]
    slot = [] if target == "production" else ["--slot", target]
    print(f"Checking target: app={app}, resource group={group}, slot={target}.", flush=True)
    site = az("webapp", "show", *base, *slot)
    plan = az("appservice", "plan", "show", "--name", config["planName"],
              "--resource-group", config["centralResourceGroupName"], "--subscription", subscription)
    site_config = az("webapp", "config", "show", *base, *slot)
    if (site.get("tags") or {}).get("managed-by") != "robert-brands-linux-bicep":
        raise RuntimeError("The target is not owned by this Linux deployment.")
    if (not is_linux_plan(plan) or "linux" not in site.get("kind", "").lower()
            or plan_id(site).lower() != plan["id"].lower()
            or site_config.get("linuxFxVersion", "").upper() != "DOTNETCORE|10.0"):
        raise RuntimeError("Target must use the configured Linux plan and .NET 10 runtime.")
    host = site["defaultHostName"]
    if not host or any(c not in "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-." for c in host):
        raise ValueError("Invalid App Service host name")
    print(f"Target verified: owned Linux app, plan={config['planName']}, runtime=.NET 10.", flush=True)
    print(f"App URL: https://{host}", flush=True)
    print("Deploying linux-app.zip; waiting for Azure CLI to complete.", flush=True)
    az("webapp", "deploy", *base, *slot, "--src-path", "linux-app.zip", "--type", "zip")
    with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
        output.write(f"health_url=https://{host}/health\n")
    print(f"Azure CLI deployment to {target} completed successfully.", flush=True)
except (KeyError, ValueError, RuntimeError, json.JSONDecodeError) as error:
    print(f"Deployment failed: {error}", file=sys.stderr)
    sys.exit(1)
