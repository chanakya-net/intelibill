import { execFileSync, spawnSync } from 'node:child_process';
import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import { basename, join, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { repositoryPath } from './scope.mjs';

const targets = '-p:CustomAfterMicrosoftCommonTargets=' + resolve('scripts/quality/audit.targets');
const solution = 'Intelibill.slnx';
// Keep MSBuild project references and compiler paths on the same physical checkout when the shell used a symlink.
const dotnetOptions = { stdio: 'inherit', env: { ...process.env, PWD: process.cwd() } };

export function collectResults(files, results, seen) {
  for (const result of results) {
    const location = result.locations?.[0]?.physicalLocation;
    if (!location) throw new Error('Unlocated build diagnostic ' + result.ruleId);
    const { region, artifactLocation } = location;
    const file = repositoryPath(relative('.', fileURLToPath(artifactLocation.uri)));
    if (!Object.hasOwn(files, file)) continue;
    const finding = {
      rule: result.ruleId,
      line: region.startLine,
      column: region.startColumn,
      message: result.message.text,
      severity: result.level === 'note' ? 'Suggestion' : result.level === 'warning' ? 'Warning' : 'Error',
      suppressed: Boolean(result.suppressions?.length),
    };
    // Shared test sources can compile into multiple projects.
    const key = JSON.stringify([file, finding]);
    if (seen.has(key)) continue;
    seen.add(key);
    files[file].push(finding);
  }
}

export function backend(paths, directory) {
  const build = spawnSync('dotnet', [
    'build', solution, '--no-incremental', targets, '-p:QualityOutput=' + directory,
  ], dotnetOptions);
  if (build.error) throw build.error;
  if (build.signal) throw new Error('Build interrupted by ' + build.signal);

  const files = Object.fromEntries(paths.map(path => [path, []]));
  const inputs = new Set();
  const seen = new Set();
  const projects = readFileSync(solution, 'utf8').matchAll(/<Project Path="([^"]+\.csproj)"/g);
  for (const [, project] of projects) {
    const prefix = join(directory, basename(project, '.csproj'));
    // A failed project can prevent dependent projects from reaching the compiler.
    if (build.status && !existsSync(prefix + '.sarif')) continue;
    const { runs } = JSON.parse(readFileSync(prefix + '.sarif', 'utf8'));
    for (const run of runs) collectResults(files, run.results, seen);
    for (const path of readFileSync(prefix + '.files', 'utf8').trim().split(/\r?\n/)) {
      inputs.add(repositoryPath(relative('.', path)));
    }
  }
  const missing = paths.filter(path => !inputs.has(path));
  if (!build.status && missing.length) throw new Error('Outside solution build: ' + missing.join(', '));
  for (const path of missing) delete files[path];

  const input = join(directory, 'input.json');
  const output = join(directory, 'symbols.json');
  writeFileSync(input, JSON.stringify({ files }));
  execFileSync('dotnet', ['run', '--file', 'scripts/quality/Symbols.cs', targets, '--', input, output], dotnetOptions);
  return { files: JSON.parse(readFileSync(output, 'utf8')), missing, buildFailed: build.status !== 0 };
}
