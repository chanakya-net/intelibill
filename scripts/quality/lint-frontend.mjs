import { relative } from 'node:path';
import { repositoryPath } from './scope.mjs';
import { sources } from './sources.mjs';
import { checkWeb } from './web-checks.mjs';

const { web } = sources();
const { css, results, scripts, styles } = await checkWeb(web);
const pending = new Set(web);
let failures = 0;
for (const result of results) {
  const file = repositoryPath(relative('.', result.filePath));
  pending.delete(file);
  for (const issue of result.messages) {
    console.error(`${file}:${issue.line}:${issue.column} ${issue.ruleId ?? 'eslint'} ${issue.message}`);
    failures++;
  }
}

for (const result of css.results) {
  const file = repositoryPath(relative('.', result.source));
  if (!result.ignored) pending.delete(file);
  for (const issue of [...result.parseErrors, ...result.invalidOptionWarnings, ...result.warnings]) {
    console.error(`${file}:${issue.line}:${issue.column} ${issue.text}`);
    failures++;
  }
}
if (pending.size) throw new Error('Missing lint results for ' + [...pending].join(', '));
console.log(`Checked ${scripts.length} scripts and templates, ${styles.length} stylesheets. ${failures} findings.`);
if (failures || css.errored) process.exitCode = 1;
