"""Verify the configured Linux app and staging slot before a production swap."""
import json
import os
import re
import sys

from preflight import az, is_linux_plan, plan_id


def verify(config, subscription):
    app = config["appName"]
    group = config["appResourceGroupName"]
    if not re.fullmatch(r"[A-Za-z0-9-]+", app) or not re.fullmatch(r"[\w.()\-]+", group):
        raise ValueError("Invalid app name or resource group.")
    base = ["--name", app, "--resource-group", group, "--subscription", subscription]
    plan = az("appservice", "plan", "show", "--name", config["planName"],
              "--resource-group", config["centralResourceGroupName"], "--subscription", subscription)
    if not is_linux_plan(plan) or not plan.get("id"):
        raise RuntimeError("The configured plan is not a valid Linux plan.")

    urls = {}
    for target in ("production", "staging"):
        slot = [] if target == "production" else ["--slot", target]
        site = az("webapp", "show", *base, *slot)
        site_config = az("webapp", "config", "show", *base, *slot)
        expected_id = (f"/subscriptions/{subscription}/resourceGroups/{group}"
                       f"/providers/Microsoft.Web/sites/{app}")
        if slot:
            expected_id += "/slots/staging"
        if (site.get("id", "").lower() != expected_id.lower()
                or (site.get("tags") or {}).get("managed-by") != "robert-brands-linux-bicep"
                or "linux" not in site.get("kind", "").lower()
                or plan_id(site).lower() != plan["id"].lower()
                or site_config.get("linuxFxVersion", "").upper() != "DOTNETCORE|10.0"):
            raise RuntimeError(f"Unexpected Linux app, plan or runtime for {target}.")
        host = site.get("defaultHostName")
        if not isinstance(host, str) or not re.fullmatch(r"[A-Za-z0-9.-]+", host):
            raise ValueError(f"Invalid App Service host name for {target}.")
        urls[target] = f"https://{host}/health"

    return app, group, urls


def main():
    config = json.loads(os.environ["LINUX_DEPLOYMENT_CONFIG"])
    app, group, urls = verify(config, os.environ["AZURE_SUBSCRIPTION_ID"])
    with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
        output.write(f"app_name={app}\nresource_group={group}\n")
        for target, url in urls.items():
            output.write(f"{target}_health_url={url}\n")
    print(f"Verified owned Linux app {app}, production and staging on plan {config['planName']}.")


if __name__ == "__main__":
    try:
        main()
    except (KeyError, ValueError, RuntimeError) as error:
        print(f"Swap target verification failed: {error}", file=sys.stderr)
        sys.exit(1)
