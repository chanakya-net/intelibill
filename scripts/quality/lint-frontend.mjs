import { execFileSync } from 'node:child_process';
import { existsSync, readFileSync } from 'node:fs';
import { matchesGlob, relative } from 'node:path';
import { ESLint } from 'eslint';
import stylelint from 'stylelint';

import { ignored, isGenerated } from './scope.mjs';

const paths = execFileSync('git', [
  'ls-files', '-z', '--cached', '--others', '--exclude-standard', '--',
  'src/frontend', 'tests/backend/licensing/browser',
], { encoding: 'utf8', maxBuffer: 16 * 1024 * 1024 }).split('\0').filter(file =>
  /\.([cm]?ts|html|s?css)$/.test(file) &&
  !ignored.some(pattern => matchesGlob(file, pattern)) &&
  existsSync(file) && !isGenerated(readFileSync(file, 'utf8')),
);

const eslint = new ESLint({ globInputPaths: false, warnIgnored: true });
const scripts = paths.filter(file => /\.([cm]?ts|html)$/.test(file));
const styles = paths.filter(file => /\.s?css$/.test(file));
if (!scripts.length || !styles.length) throw new Error('No frontend sources found.');

const results = await eslint.lintFiles(scripts);
const css = await stylelint.lint({ files: styles, reportNeedlessDisables: true, reportInvalidScopeDisables: true });
const pending = new Set(paths);
let failures = 0;
for (const result of results) {
  const file = relative('.', result.filePath);
  pending.delete(file);
  for (const issue of result.messages) {
    console.error(`${file}:${issue.line}:${issue.column} ${issue.ruleId ?? 'eslint'} ${issue.message}`);
    failures++;
  }
}

for (const result of css.results) {
  const file = relative('.', result.source);
  if (!result.ignored) pending.delete(file);
  for (const issue of [...result.parseErrors, ...result.invalidOptionWarnings, ...result.warnings]) {
    console.error(`${file}:${issue.line}:${issue.column} ${issue.text}`);
    failures++;
  }
}
if (pending.size) throw new Error('Missing lint results for ' + [...pending].join(', '));
console.log(`Checked ${scripts.length} scripts and templates, ${styles.length} stylesheets. ${failures} findings.`);
if (failures || css.errored) process.exitCode = 1;
