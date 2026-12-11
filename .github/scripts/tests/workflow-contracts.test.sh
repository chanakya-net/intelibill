#!/usr/bin/env bash
set -euo pipefail

repository_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../../.." && pwd)"

ruby - "${repository_root}" <<'RUBY'
require "yaml"

root = ARGV.fetch(0)
workflow_dir = File.join(root, ".github", "workflows")

def assert(condition, message)
  raise message unless condition
end

def load_workflow(workflow_dir, name)
  path = File.join(workflow_dir, name)
  document = YAML.load_file(path)
  assert(document.is_a?(Hash), "#{name}: workflow must be a mapping")
  document
end

def triggers(workflow)
  value = workflow["on"]
  assert(value.is_a?(Hash), "workflow trigger must be an explicit mapping")
  value
end

def commands(job)
  rendered = []
  job_env = job.fetch("env", {})
  rendered.concat(job_env.values.map(&:to_s)) if job_env.is_a?(Hash)
  Array(job["steps"]).each do |step|
    next unless step.is_a?(Hash)

    rendered << step.fetch("run", "").to_s
    step_env = step.fetch("env", {})
    rendered.concat(step_env.values.map(&:to_s)) if step_env.is_a?(Hash)
    with_values = step.fetch("with", {})
    rendered.concat(with_values.values.map(&:to_s)) if with_values.is_a?(Hash)
  end
  rendered.join("\n")
end

plan = load_workflow(workflow_dir, "infra-plan.yml")
apply = load_workflow(workflow_dir, "infra-apply.yml")
build = load_workflow(workflow_dir, "build.yml")
deploy = load_workflow(workflow_dir, "deploy-dev.yml")
oidc_smoke = load_workflow(workflow_dir, "oidc-smoke-test.yml")

tofu_version_path = ".tofu/.opentofu-version"
assert(File.read(File.join(root, tofu_version_path)).strip.match?(/\A\d+\.\d+\.\d+\z/),
       "Dev must pin a specific OpenTofu release")
assert(triggers(plan).dig("pull_request", "paths").include?(tofu_version_path),
       "Changing the OpenTofu pin must trigger the PR plan")
[plan, apply].each do |workflow|
  setup_steps = workflow.fetch("jobs").values.flat_map { |job| Array(job["steps"]) }.select do |step|
    step.fetch("uses", "").start_with?("opentofu/setup-opentofu@")
  end
  assert(!setup_steps.empty? && setup_steps.all? { |step| step.dig("with", "tofu_version_file") == tofu_version_path },
         "Dev plans and applies must install the same pinned OpenTofu version")
end

%w[
  backend-pr-ci.yml
  backend-main-ci.yml
  frontend-pr-ci.yml
  frontend-main-ci.yml
  hsn-finder-ai-ci.yml
].each do |duplicate_workflow|
  assert(
    !File.exist?(File.join(workflow_dir, duplicate_workflow)),
    "#{duplicate_workflow} duplicates application validation from build.yml",
  )
end

Dir.glob(File.join(workflow_dir, "*.{yml,yaml}")).sort.each do |path|
  workflow = load_workflow(workflow_dir, File.basename(path))
  run_name = workflow.fetch("run-name", "").to_s
  assert(run_name.include?("github.workflow"), "#{File.basename(path)}: run name omits workflow")
  assert(
    run_name.include?("github.event.pull_request.number") &&
      run_name.include?("github.ref_name"),
    "#{File.basename(path)}: run name omits event context",
  )
end

[plan, apply, build, deploy].each do |workflow|
  workflow.fetch("jobs").each do |job_name, job|
    checkout_steps = Array(job["steps"]).select do |step|
      step.is_a?(Hash) && step.fetch("uses", "").start_with?("actions/checkout@")
    end
    checkout_steps.each do |step|
      assert(
        step.dig("with", "persist-credentials") == false,
        "checkout must not persist a workflow token into the build context",
      )
    end
  end
end

smoke_jobs = oidc_smoke.fetch("jobs")
assert(smoke_jobs.keys == ["plan_identity"], "OIDC smoke must use only the read-only identity")
smoke_commands = commands(smoke_jobs.fetch("plan_identity"))
assert(smoke_commands.include?("vars.AZURE_CLIENT_ID_PLAN"), "OIDC smoke must verify the plan identity")
assert(smoke_commands.include?("az storage blob show"), "OIDC smoke must verify Dev state access")
assert(!smoke_commands.match?(/az (group create|postgres flexible-server update|containerapp update)/),
       "OIDC smoke must use read-only commands")

plan_triggers = triggers(plan)
assert(plan_triggers.key?("pull_request"), "plan must run for pull requests")
assert(!plan_triggers.key?("pull_request_target"), "plan must reject pull_request_target")
plan_paths = plan_triggers.dig("pull_request", "paths")
assert(
  plan_paths.include?(".tofu/envs/**") &&
    plan_paths.include?(".tofu/modules/**") &&
    plan_paths.include?(".tofu/scripts/**"),
  "plan paths must cover automatically managed OpenTofu",
)
assert(
  !plan_paths.include?(".tofu/**"),
  "manual bootstrap changes must not imply an automatic plan",
)
assert(
  plan["permissions"] == {
    "contents" => "read",
    "id-token" => "write",
    "pull-requests" => "write",
  },
  "plan permissions changed",
)
plan_job = plan.fetch("jobs").fetch("plan")
assert(!plan_job.key?("environment"), "plan must not enter a GitHub environment")
assert(
  !plan_job.key?("strategy") && commands(plan_job).include?(".tofu/envs/dev"),
  "infra plans must target the single dev root",
)
plan_commands = commands(plan_job)
assert(plan_commands.include?("vars.AZURE_CLIENT_ID_PLAN"), "plan identity missing")
assert(!plan_commands.include?("vars.AZURE_CLIENT_ID_INFRA"), "plan uses infra identity")
assert(!plan_commands.include?("vars.AZURE_CLIENT_ID_DEPLOY"), "plan uses deploy identity")
assert(
  plan_commands.include?("-lock=false"),
  "read-only pull-request plans must not acquire the state lock",
)
assert(
  plan_commands.include?("-refresh=false"),
  "read-only pull-request plans must not refresh privileged resource data",
)
assert(
  plan_job.fetch("if").include?(
    "github.event.pull_request.head.repo.full_name == github.repository",
  ),
  "plan must reject fork pull requests before login",
)
enforce_plan_step = plan_job.fetch("steps").find do |step|
  step.fetch("name", "") == "Enforce successful plan"
end
assert(!enforce_plan_step.nil?, "plan result enforcement missing")
assert(
  enforce_plan_step.fetch("run").include?("0|2)"),
  "plan result enforcement must accept only exit codes 0 and 2",
)

apply_jobs = apply.fetch("jobs")
assert(triggers(apply).keys == ["workflow_call"], "infrastructure approval must use the explicit dispatch target")
assert(apply_jobs.keys == %w[plan apply], "infrastructure must plan and conditionally apply")
assert(!apply_jobs.fetch("plan").key?("environment"), "the plan must run before approvals")
assert(apply_jobs.dig("apply", "environment") == "dev-infra", "changed infrastructure needs its own approval")
assert(apply_jobs.dig("apply", "needs") == "plan", "approval must follow the plan")
assert(apply_jobs.dig("apply", "if").include?("needs.plan.outputs.has_changes == 'true'"),
       "a no-change plan must never request infrastructure approval")
apply_commands = apply_jobs.values.map { |job| commands(job) }.join("\n")
assert(commands(apply_jobs.fetch("plan")).include?("vars.AZURE_CLIENT_ID_PLAN"), "infra plan identity missing")
assert(commands(apply_jobs.fetch("apply")).include?("vars.AZURE_CLIENT_ID_INFRA"), "infra apply identity missing")
assert(!apply_commands.include?("vars.AZURE_CLIENT_ID_DEPLOY"), "apply uses deploy identity")
assert(commands(apply_jobs.fetch("apply")).include?("needs.plan.outputs.digest"), "apply must bind to the reviewed plan")

[plan, apply].each do |workflow|
  assert(
    !workflow.to_s.include?("TOFU_DEV_MAIL_DELIVERY"),
    "infrastructure workflows must use the Dev root's mail references without a mail settings variable",
  )
end

build_jobs = build.fetch("jobs")
build_triggers = triggers(build)
assert(
  build_triggers.key?("pull_request"),
  "release workflow must validate changed images before merge",
)
publish = build_jobs.fetch("publish_images")
publish_condition = publish.fetch("if")
assert(
  publish.fetch("needs") == %w[changes validate] &&
    publish_condition.include?("needs.validate.result == 'success'") &&
    publish_condition.include?("github.ref == 'refs/heads/main'") &&
    publish_condition.include?("github.event_name == 'push'") &&
    publish_condition.include?("github.event_name == 'workflow_dispatch'") &&
    !publish_condition.include?("inputs."),
  "Only main publication can push images after validation",
)
writers = build_jobs.select { |_, job| job.dig("permissions", "packages") == "write" }
assert(writers.keys == ["publish_images"], "Registry write must be scoped to publication")
assert(
  publish.dig("strategy", "matrix", "image") == "${{ fromJSON(needs.changes.outputs.release_images) }}",
  "Publish the release set selected by change detection",
)
publisher_steps = publish.fetch("steps")
image_build = publisher_steps.find { |step| step.fetch("uses", "").start_with?("docker/build-push-action@") }
scan = publisher_steps.find { |step| step.fetch("uses", "").start_with?("aquasecurity/trivy-action@") }
record = publisher_steps.find { |step| step.fetch("uses", "").start_with?("actions/upload-artifact@") }
assert(image_build.dig("with", "push") == true && image_build.dig("with", "file").include?("matrix.image.dockerfile"),
       "Published images must use the selected Dockerfile")
assert(scan.dig("with", "image-ref").include?("steps.reference.outputs.image") && scan.dig("with", "exit-code") == "1",
       "Scan the published digest and fail on findings before recording it")
assert(publisher_steps.index(scan) < publisher_steps.index(record), "Only record scanned digests")
assert(build_jobs.dig("publish_manifest", "needs") == "publish_images", "Manifest follows the entire publish matrix")
manifest_condition = build_jobs.dig("publish_manifest", "if")
assert(manifest_condition.include?("!cancelled()") &&
       manifest_condition.include?("github.ref == 'refs/heads/main'") &&
       manifest_condition.include?("needs.publish_images.result == 'success'"),
       "Manifest creation must accept skipped upstream checks after all main image jobs succeed")
assert(!build_jobs.fetch("publish_manifest").key?("environment"), "Publishing cannot request deployment approval")
# Validation is scoped: each project is built and tested by its own job, and
# only when a change can affect it. detect-changed-projects.sh owns the mapping
# from changed paths to projects (its own test covers the mapping itself).
validation_job_names = %w[changes contracts backend licensing_startup merchant_web admin_web images]
validation_job_names.each do |job_name|
  assert(build_jobs.key?(job_name), "#{job_name} validation job missing")
end
validation_job = build_jobs.fetch("validate")
assert(
  validation_job["needs"] == validation_job_names,
  "the validation gate must follow every validation job",
)
assert(
  validation_job.fetch("if").include?("always()"),
  "the validation gate must report even when project jobs are skipped or fail",
)
gate_commands = commands(validation_job)
%w[changes contracts].each do |job_name|
  assert(
    gate_commands.include?("needs.#{job_name}.result"),
    "the validation gate ignores #{job_name}",
  )
end
%w[backend licensing_startup merchant_web admin_web images].each do |job_name|
  assert(
    gate_commands.include?("needs.#{job_name}.result"),
    "the validation gate ignores #{job_name}",
  )
  assert(
    build_jobs.fetch(job_name)["needs"] == "changes",
    "#{job_name} must be selected by change detection",
  )
  assert(
    build_jobs.fetch(job_name).fetch("if").include?("needs.changes.outputs."),
    "#{job_name} must run only for the projects a change affects",
  )
end

changes_job = build_jobs.fetch("changes")
changes_commands = commands(changes_job)
assert(
  changes_commands.include?(".github/scripts/detect-changed-projects.sh"),
  "change detection must use the tested detection script",
)
assert(
  changes_commands.include?("--all"),
  "change detection must validate everything when no base commit is comparable",
)
%w[backend_suites images release_images merchant_web admin_web licensing_backend].each do |output|
  assert(
    changes_job.dig("outputs", output).to_s.include?("steps.detect.outputs.#{output}"),
    "change detection does not publish #{output}",
  )
end
detect_script = File.read(File.join(root, ".github", "scripts", "detect-changed-projects.sh"))

backend_job = build_jobs.fetch("backend")
backend_commands = commands(backend_job)
backend_test = backend_job.fetch("steps").find { |step| step["name"] == "Test backend" }
assert(
  backend_test.dig("env", "INTEGRATION_TEST_PARALLELISM") == "${{ startsWith(matrix.suite.name, 'licensing-') && '4' || '' }}",
  "Both Licensing shards must keep integration parallelism at four",
)
assert(
  backend_job.dig("strategy", "matrix", "suite").to_s.include?("needs.changes.outputs.backend_suites"),
  "backend suites must come from change detection",
)
assert(
  backend_commands.scan("dotnet test").length == 1,
  "backend tests must have exactly one owner in application validation",
)
all_validation_commands = validation_job_names.map { |name| commands(build_jobs.fetch(name)) }.join("\n")
assert(
  all_validation_commands.scan("dotnet test").length == 1,
  "backend tests must have exactly one owner in application validation",
)
assert(
  backend_commands.include?("matrix.suite.roots"),
  "a backend suite must test only its own test roots",
)

# Discovery errors must fail the ordinary command, not disappear through process substitution into an empty array.
backend_run = backend_test.fetch("run")
assert(backend_test.dig("env", "TEST_SHARD") == "${{ matrix.suite.shard }}", "Pass the selected shard to the test loop")
assert(backend_run.include?('"${project}" == */Intelibill.Licensing.Integration.Tests.csproj'),
       "Only the licensing integration project may receive class filters")
assert(backend_run.include?("python3 .github/scripts/shard-test-classes.py") &&
       !backend_run.match?(/<\s*<\([^\n]*shard-test-classes/), "Do not hide failed discovery in process substitution")
assert(backend_run.include?('-getProperty:TargetPath') && backend_run.include?('-property:Configuration=Release'),
       "Discover classes from the actual Release target built by MSBuild")
assert(backend_run.include?('filter_args=()') && backend_run.include?('filter_args=(-- "${shard_args[@]}")') &&
       backend_run.include?('"${filter_args[@]}"'), "Reset filters per project and pass them as an argument array")
assert(backend_run.include?("mapfile -d ''") && backend_run.include?('"${#shard_args[@]}" -eq 0'),
       "Read exact NUL-delimited arguments and refuse empty shard filters")

cache_scopes = {"backend" => "backend", "licensing_startup" => "licensing-startup"}
cache_scopes.each do |job_name, scope|
  steps = build_jobs.fetch(job_name).fetch("steps")
  cache = steps.find { |step| step.fetch("uses", "").start_with?("actions/cache@") }
  assert(cache && cache.fetch("uses").match?(/@\h{40}\z/), "Pin the NuGet cache action to a full commit SHA")
  assert(cache.dig("with", "path") == "~/.nuget/packages", "Cache package contents, not generated build assets")
  key = cache.dig("with", "key")
  assert(key.include?("runner.os") && key.include?("runner.arch") && key.include?("-#{scope}-"),
         "Use platform-specific exact keys and separate startup/backend package sets")
  %w[global.json **/Directory.Packages.props **/Directory.Build.props **/*.csproj **/NuGet.Config].each do |input|
    assert(key.include?(input), "Include #{input} in the package-cache fingerprint")
  end
  setup = steps.find { |step| step.fetch("uses", "").start_with?("actions/setup-dotnet@") }
  assert(setup.dig("with", "global-json-file") == "global.json" && !setup.fetch("with").key?("cache"),
         "Keep the SDK pin and do not require absent NuGet lockfiles")
end
cache_index = backend_job.fetch("steps").index { |step| step.fetch("uses", "").start_with?("actions/cache@") }
restore_index = backend_job.fetch("steps").index { |step| step["name"] == "Restore backends" }
assert(cache_index < restore_index && backend_job.fetch("steps")[restore_index]["run"] == "dotnet restore Intelibill.slnx",
       "Package caching must precede, not skip, normal restore and vulnerability auditing")

# Production loads only pre-generated Wolverine handlers, and the integration tests load them the same way. Both
# API hosts are generated before the one solution build, so it compiles them in, and both images generate their own
# before publishing.
backend_steps = Array(backend_job["steps"]).select { |step| step.is_a?(Hash) }
build_step_index = backend_steps.index { |step| step["name"] == "Build backends" }
generate_step_index = backend_steps.index { |step| step["name"] == "Generate Wolverine handlers" }
assert(
  !generate_step_index.nil? && !build_step_index.nil? && generate_step_index < build_step_index,
  "the backend job must generate Wolverine handlers before it builds the solution",
)
generate_command = backend_steps[generate_step_index].fetch("run").gsub(/\\\n\s*/, " ")
{
  "src/backend/intelibill/Intelibill.Api" => "src/backend/intelibill/Dockerfile",
  "src/backend/licensing/Intelibill.Licensing.Api" => "src/backend/licensing/Dockerfile",
}.each do |api_project, dockerfile|
  assert(
    generate_command.match?(%r{dotnet run --project #{Regexp.escape(api_project)} .*-- codegen write}),
    "the backend job must generate the Wolverine handlers of #{api_project}",
  )
  image = File.read(File.join(root, dockerfile))
  codegen = image.index("-- codegen write")
  publish = image.index("dotnet publish")
  assert(
    !codegen.nil? && !publish.nil? && codegen < publish,
    "#{dockerfile} must generate its Wolverine handlers before it publishes",
  )
end

# The licensing unit-test projects sit under the licensing suite's root, so change detection already selects them
# and the backend job already runs them; the solutions must list them so "Build backends" compiles them.
%w[Domain Application Api].each do |layer|
  project = "Intelibill.Licensing.#{layer}.Unit.Tests"
  relative = "tests/backend/licensing/unit/#{project}/#{project}.csproj"
  assert(File.exist?(File.join(root, relative)), "#{project} must exist under the licensing test root")
  assert(File.read(File.join(root, "Intelibill.slnx")).include?(relative), "#{project} must be in the root solution")
  assert(
    File.read(File.join(root, "src/backend/licensing/Intelibill.Licensing.slnx")).include?("../../../#{relative}"),
    "#{project} must be in the licensing solution",
  )
end

assert(
  detect_script.include?('"roots\\":\\"tests/backend/licensing${shared_roots}'),
  "the licensing suite roots must cover tests/backend/licensing, which holds the unit projects",
)

# LicensingStack: both consumers of shared code are validated together. A change to
# src/backend/shared (or the root workspace) must build and test the merchant
# and licensing backends, and a shared web change both web apps, each exactly
# once.
merchant_paths = %w[
  .github/scripts/**
  .github/workflows/build.yml
  .github/workflows/deploy-dev.yml
  src/backend/intelibill/**
  src/backend/shared/**
  src/frontend/intelibill/**
  src/frontend/shared/**
  tests/backend/intelibill/**
  tests/release/**
  tests/contracts/**
  Directory.Build.props
  Directory.Build.targets
  .editorconfig
  scripts/quality/SourceSizeAnalyzer.cs
  Directory.Packages.props
  global.json
]
licensing_and_shared_paths = %w[
  src/backend/licensing/**
  src/frontend/licensing/**
  tests/backend/licensing/**
  tests/backend/shared/**
  tests/contracts/licensing/**
  src/backend/hsn-finder-ai/**
  tests/backend/hsn-finder-ai/**
  Intelibill.slnx
  package.json
  bun.lock
  docker-compose.yml
  scripts/db/**
  scripts/dev/**
  .dockerignore
]
documentation_exclusion = "!**/*.md"
pull_request_paths = build_triggers.dig("pull_request", "paths")
(merchant_paths + licensing_and_shared_paths).each do |path|
  assert(
    pull_request_paths.include?(path),
    "pull-request validation does not watch #{path}",
  )
  # Every watched path must select something, or a run would start and
  # validate nothing.
  watched = path.sub(%r{/?\*\*\z}, "")
  assert(
    detect_script.include?(watched),
    "change detection does not classify watched path #{path}",
  )
end
assert(
  pull_request_paths.last == documentation_exclusion,
  "documentation alone must not start pull-request validation",
)
assert(
  build_triggers.dig("push", "paths") == pull_request_paths,
  "main publishes both application stacks using the validation change filters",
)
assert(
  backend_commands.include?("dotnet restore Intelibill.slnx") &&
    backend_commands.include?("dotnet build Intelibill.slnx"),
  "validation must restore and build the root solution so both backends compile against shared code",
)
%w[tests/backend/intelibill tests/backend/licensing tests/backend/shared].each do |test_root|
  assert(
    detect_script.include?(test_root),
    "backend test enumeration omits #{test_root}",
  )
end

{
  "merchant_web" => ["src/frontend/intelibill", "merchant web"],
  "admin_web" => ["src/frontend/licensing", "admin web"],
}.each do |job_name, (directory, consumer)|
  web_steps = Array(build_jobs.fetch(job_name)["steps"]).select { |step| step.is_a?(Hash) }
  root_install = web_steps.select do |step|
    step.fetch("run", "").include?("bun install --frozen-lockfile") && !step.key?("working-directory")
  end
  assert(root_install.length == 1, "#{consumer} dependencies must be installed once from the root workspace")
  assert(
    web_steps.none? do |step|
      step.key?("working-directory") && step.fetch("run", "").include?("bun install")
    end,
    "app-local bun install bypasses the root workspace lockfile",
  )
  owned = web_steps.select { |step| step["working-directory"] == directory }
  owned_runs = owned.map { |step| step.fetch("run", "") }.join("\n")
  assert(owned_runs.scan("bun run build").length == 1, "#{consumer} must be built exactly once")
  assert(owned_runs.scan("bun run test").length == 1, "#{consumer} tests must have exactly one owner")
  assert(
    web_steps.all? { |step| !step.key?("working-directory") || step["working-directory"] == directory },
    "#{job_name} must build and test only the #{consumer}",
  )
end
assert(
  all_validation_commands.scan("bun run test").length == 2,
  "only the two web consumers may own frontend test runs",
)
contracts_script = ".github/scripts/test-delivery-contracts.sh"
contract_commands = File.read(File.join(root, contracts_script))
[build, deploy].each do |workflow|
  contracts = workflow.fetch("jobs").fetch("contracts")
  assert(
    !contracts.key?("needs") && !contracts.key?("if") && commands(contracts).include?(contracts_script),
    "delivery contracts must be checked on every build and deployment run",
  )
end
assert(contract_commands.include?("workflow-contracts.test.sh") && contract_commands.include?("dev-release.test.sh"),
       "delivery contracts must check the workflows and the Dev release helpers")
assert(
  contract_commands.include?("detect-changed-projects.test.sh"),
  "validation must test the change-detection mapping it relies on",
)
assert(
  contract_commands.include?("licensing-stack-contract.test.sh"),
  "validation must check the combined local stack contract",
)
assert(
  contract_commands.include?("licensing-stack-harness.test.sh"),
  "validation must check fixture isolation and Compose failure propagation",
)
assert(
  commands(build_jobs.fetch("admin_web")).include?("node --test src/frontend/licensing/tests/server.test.mjs"),
  "validation must exercise the admin web runtime server",
)

images_job = build_jobs.fetch("images")
images_commands = commands(images_job)
assert(
  images_job.fetch("if").include?("github.event_name == 'pull_request'"),
  "validation images are built for pull requests only; releases publish their own",
)
assert(
  images_job.dig("strategy", "matrix", "image").to_s.include?("needs.changes.outputs.images"),
  "validation images must come from change detection",
)
assert(
  images_commands.include?("matrix.image.dockerfile") && !images_commands.include?("--push"),
  "pull-request validation must build the selected Dockerfile without publishing it",
)
%w[
  src/backend/intelibill/Dockerfile
  src/frontend/intelibill/Dockerfile
  src/backend/intelibill/Dockerfile.migrate
  src/backend/licensing/Dockerfile
  src/backend/licensing/Dockerfile.migrate
  src/frontend/licensing/Dockerfile
  src/backend/hsn-finder-ai/Dockerfile
].each do |dockerfile|
  assert(
    detect_script.include?(" #{dockerfile} "),
    "pull-request validation does not build #{dockerfile}",
  )
end
%w[
  intelibill-api-pr intelibill-migrate-pr intelibill-web-pr
  intelibill-licensing-api-pr intelibill-licensing-migrate-pr intelibill-admin-web-pr
  intelibill-hsn-finder-pr
].each do |local_tag|
  assert(detect_script.include?(local_tag), "pull-request validation does not build #{local_tag}")
end
image_scan = Array(images_job["steps"]).find do |step|
  step.fetch("uses", "").start_with?("aquasecurity/trivy-action@")
end
assert(
  !image_scan.nil? && image_scan.dig("with", "image-ref").to_s.include?("matrix.image.tag"),
  "pull-request validation does not scan the image it built",
)
assert(image_scan.dig("with", "exit-code") == "1", "pull-request image scan must fail the run")
assert(
  build_jobs.values.none? { |job| job.dig("permissions", "contents") == "write" || commands(job).include?("git push") },
  "Application delivery jobs must leave main under pull request protection",
)
assert(build_jobs.values.none? { |job| job.key?("environment") } && !build.to_s.include?("AZURE_CLIENT_ID"),
       "Build must never sign in to Azure or deploy")
assert(triggers(build).key?("workflow_dispatch") && triggers(build)["workflow_dispatch"].nil?,
       "A manual Build run takes no inputs: it builds, scans and publishes images")
build_group = build.dig("concurrency", "group").to_s
assert(build_group.include?("build-") && build_group.include?("github.event.pull_request.number"),
       "build concurrency missing")
assert(build.dig("concurrency", "cancel-in-progress") == false, "main publication must not cancel in progress")
deploy_jobs = deploy.fetch("jobs")
assert(triggers(deploy).keys == ["workflow_dispatch"], "Dev deployment must run only by hand")
assert(deploy_jobs.keys == %w[contracts prepare_dev infra dev], "Deployment must only check, verify and deploy")
assert(
  deploy_jobs.values.none? { |job| job.dig("permissions", "contents") == "write" || job.dig("permissions", "packages") == "write" },
  "Dev deployment must not write to the repository or the registry",
)
assert(Array(deploy_jobs.dig("dev", "needs")) == %w[prepare_dev], "Dev application delivery must skip the infrastructure workflow")
assert(deploy_jobs.dig("dev", "if").include?("needs.prepare_dev.result == 'success'"), "Dev requires a verified manifest")
assert(deploy_jobs.dig("infra", "uses") == "./.github/workflows/infra-apply.yml", "Infra dispatch must use the reviewed workflow")
assert(Array(deploy_jobs.dig("infra", "needs")) == %w[contracts], "Infra dispatch must run independently of images")
infra_condition = deploy_jobs.dig("infra", "if")
assert(infra_condition.include?("inputs.action == 'apply-dev-infrastructure'") &&
       !infra_condition.include?("inputs.action == 'deploy-dev-apps'"),
       "A Dev application dispatch must never plan or apply shared infrastructure")
%w[prepare_dev infra dev].each do |job|
  condition = deploy_jobs.dig(job, "if")
  assert(condition.include?("github.ref == 'refs/heads/main'") && condition.include?("github.event_name == 'workflow_dispatch'"),
         "#{job} must only run in a main dispatch")
end
deployment_environments = deploy_jobs.values.map { |job| job["environment"] }.compact
assert(deployment_environments == ["dev"], "Application deployment must use only Dev")
inputs = triggers(deploy).dig("workflow_dispatch", "inputs")
assert(inputs.dig("action", "options") == %w[apply-dev-infrastructure deploy-dev-apps],
       "Manual actions cover Dev infrastructure and Dev app deployment")
assert(inputs.dig("images_run_id", "type") == "string", "deploy-dev-apps must select a specific prior Build run")
deployable_apps = %w[merchant_api merchant_web hsn_finder licensing_api provider_console]
assert(deployable_apps.all? { |app| inputs.dig(app, "type") == "boolean" && inputs.dig(app, "default") == false },
       "Each Dev app must be its own unticked checkbox")
assert(inputs.keys == %w[action images_run_id] + deployable_apps, "Manual inputs must be the action, the run and the apps")
app_step = Array(deploy_jobs.dig("prepare_dev", "steps")).find { |step| step["id"] == "apps" }
assert(!app_step.nil? && deployable_apps.all? { |app| app_step.dig("env").values.include?("${{ inputs.#{app} }}") } &&
       app_step.fetch("run").include?("Tick at least one app"),
       "deploy-dev-apps must read every checkbox and refuse an empty selection")
assert(deploy.dig("concurrency", "group") == "dev-deployment", "Dev deployments must queue behind each other")
assert(
  deploy.dig("concurrency", "cancel-in-progress") == false,
  "dev deployments must not cancel in progress",
)
deploy_commands = deploy_jobs.values.map { |job| commands(job) }.join("\n")
assert(deploy_commands.include?("vars.AZURE_CLIENT_ID_DEPLOY"), "deploy identity missing")
assert(!deploy_commands.include?("vars.AZURE_CLIENT_ID_INFRA"), "release uses infra identity")
assert(deploy_jobs.to_s.include?("GHCR_PUBLIC"), "public-package deployment gate missing")

prepare = deploy_jobs.fetch("prepare_dev")
assert(prepare.dig("permissions", "actions") == "read", "Read Actions artifacts with a scoped job token")
assert(commands(prepare).include?("verify-run publish-run.json"), "Validate the source run before downloading")
assert(commands(prepare).include?("docker pull --platform linux/amd64"), "Check anonymous pulls before approvals")
review = prepare.fetch("steps").find { |step| step["id"] == "review" }
image_check = prepare.fetch("steps").find { |step| step["id"] == "images" }
assert(image_check.dig("env", "PUBLISH_COMMIT") == "${{ steps.publish.outputs.commit }}",
       "Match manifest images to the verified Build commit")
assert(review.fetch("if") == "steps.publish.outputs.commit != github.sha" &&
       review.dig("env", "PUBLISH_COMMIT") == image_check.dig("env", "PUBLISH_COMMIT") &&
       review.fetch("run").include?("review-dev-build-commit.sh") &&
       prepare.fetch("steps").index(image_check) < prepare.fetch("steps").index(review),
       "Request confirmation for different commits after image checks")
assert(prepare.dig("outputs", "review_name") == "${{ steps.review.outputs.name }}" &&
       deploy_jobs.dig("dev", "name").include?("needs.prepare_dev.outputs.review_name"),
       "Show the commit confirmation on the protected Dev job")
dev_commands = commands(deploy_jobs.fetch("dev"))
assert(dev_commands.include?("needs.prepare_dev.outputs.images"), "Deploy the verified immutable digests")
assert(dev_commands.include?("deploy-dev-release.sh"), "Use the tested Dev deploy helper")

startup_job = build_jobs.fetch("licensing_startup")
assert(startup_job.fetch("if").include?("needs.changes.outputs.licensing_backend == 'true'"),
       "The isolated startup probe must follow licensing change detection")
assert(!backend_commands.include?("test-licensing-startup-without-handlers.sh"),
       "The isolated startup probe must not lengthen either backend shard")
assert(commands(startup_job).include?("test-licensing-startup-without-handlers.sh"),
       "Keep the source-only missing-handler probe in its independent job")
assert(!commands(startup_job).include?("-- codegen write"), "The missing-handler probe must not generate handlers")
startup_script = File.read(File.join(root, ".github/scripts/test-licensing-startup-without-handlers.sh"))
%w[.editorconfig Directory.Build.targets scripts/quality/SourceSizeAnalyzer.cs].each do |input|
  assert(startup_script.split.include?(input), "The isolated C# build must copy #{input}")
end

# Tests, fixtures and scripts are named for the behaviour they check, never for a phase or slice code such as P04.
phase_path = /(?<![A-Za-z0-9])[Pp]0\d{1,3}(?![A-Za-z0-9])/
phase_identifier = /(?<![A-Za-z0-9])[Pp]0\d{1,3}(?![A-Za-z0-9])|(?<=[a-z0-9])P0\d{1,3}(?=[A-Z_]|\z)/
declaration = /
  ^\s*(?:\[[^\]]*\]\s*)*(?:public|internal|private|protected)\b[^=;{]*?\b
  (?:(?:class|record|struct|interface|enum)\s+(\w+)|(\w+)\s*(?:<[^>(]*>)?\s*\()
/x
assert(!"Latency_p95 P256".match?(phase_path), "Performance and curve names are not phase codes")
assert("Tests.P04.cs".match?(phase_path), "The naming guard must still refuse zero-padded phase codes")
tracked = Dir.chdir(root) { `git ls-files -z -- tests scripts .github/scripts`.split("\0") }
assert(!tracked.empty?, "Naming check found no tracked test or script files")
coded_paths = tracked.select { |path| path.match?(phase_path) }
assert(coded_paths.empty?, "Name these for what they check, not a phase code: #{coded_paths.join(', ')}")
test_sources = tracked.select do |path|
  path.start_with?("tests/") && path.end_with?(".cs") && File.file?(File.join(root, path))
end
coded_identifiers = []
test_sources.each do |path|
  File.foreach(File.join(root, path), encoding: "UTF-8").with_index(1) do |line, number|
    line = line.scrub
    name = line[declaration, 1] || line[declaration, 2]
    coded_identifiers << "#{path}:#{number} #{name}" if name && name.match?(phase_identifier)
  end
end
assert(coded_identifiers.empty?,
       "Name tests for the behaviour they check, not a phase code: #{coded_identifiers.join(', ')}")

puts "Workflow contracts passed."
RUBY
