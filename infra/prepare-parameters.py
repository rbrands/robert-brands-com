"""Prepare phase-specific deployment parameters after verifying app identities."""
import json
import os
import sys

from preflight import deployment_principals


def prepare(config, subscription, phase):
    if phase not in {"app", "roles"}:
        raise ValueError("Invalid deployment phase.")
    parameters = {key: {"value": value} for key, value in config.items()}
    parameters["phase"] = {"value": phase}
    if phase == "roles":
        parameters["principalIds"] = {"value": deployment_principals(config, subscription)}
    return {
        "$schema": "https://schema.management.azure.com/schemas/2019-04-01/deploymentParameters.json#",
        "contentVersion": "1.0.0.0",
        "parameters": parameters,
    }


if __name__ == "__main__":
    try:
        parameters = prepare(json.loads(os.environ["LINUX_DEPLOYMENT_CONFIG"]),
                             os.environ["AZURE_SUBSCRIPTION_ID"], os.environ["DEPLOYMENT_PHASE"])
        with open("infra/main.ci.parameters.json", "w", encoding="utf-8") as file:
            json.dump(parameters, file)
    except (OSError, KeyError, ValueError, RuntimeError) as error:
        print(f"Parameter preparation failed: {error}", file=sys.stderr)
        sys.exit(1)
