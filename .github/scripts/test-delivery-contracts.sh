#!/usr/bin/env bash
# Runs the delivery helper and workflow contract tests. Build and Infra and App
# Deployment both run it before they build, publish or deploy anything.
set -euo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")/../.."
.github/scripts/tests/detect-changed-projects.test.sh
python3 .github/scripts/tests/shard-test-classes.test.py
.github/scripts/tests/wait-for-container-app-job.test.sh
.github/scripts/tests/wait-for-container-app-revisions.test.sh
.github/scripts/tests/workflow-contracts.test.sh
bash .github/scripts/tests/dev-release.test.sh
bash .tofu/scripts/tests/guard-dev-live-settings.test.sh
.github/scripts/tests/licensing-stack-contract.test.sh
bash .github/scripts/tests/licensing-stack-harness.test.sh
