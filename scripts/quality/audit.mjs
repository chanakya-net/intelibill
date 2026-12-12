import { execFileSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { backend } from './backend.mjs';
import { frontend } from './frontend.mjs';
import { limits } from './scope.mjs';
import { sources } from './sources.mjs';

const report = 'docs/reviews/maintainability.html';
const { cs, web, excluded } = sources(['src/backend', 'tests/backend', 'tests/release', 'src/frontend']);
const directory = mkdtempSync(join(tmpdir(), 'intelibill-quality-'));
try {
  const { files, missing, buildFailed } = backend(cs, directory);
  const data = {
    revision: execFileSync('git', ['rev-parse', 'HEAD'], { encoding: 'utf8' }).trim(),
    created: new Date().toISOString(),
    limits,
    excluded,
    missing,
    buildFailed,
    files: { ...files, ...await frontend(web) },
  };
  const findings = Object.values(data.files).flat();
  const active = findings.filter(issue => !issue.suppressed);
  const template = readFileSync('scripts/quality/report.html', 'utf8');
  const html = template.replace('/*DATA*/', () => JSON.stringify(data).replaceAll('<', '\\u003c'));
  mkdirSync('docs/reviews', { recursive: true });
  writeFileSync(report, html);
  console.log(`Scanned ${Object.keys(data.files).length} files. ${active.length} active, ${findings.length - active.length} suppressed.`);
  console.log(`See ${report}`);
  if (buildFailed || active.some(issue => issue.severity === 'Error')) process.exitCode = 1;
} finally {
  rmSync(directory, { recursive: true, force: true });
}
