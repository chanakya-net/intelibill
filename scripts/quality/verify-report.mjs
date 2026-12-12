import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';

test('the generated report has valid source locations and no repeated diagnostics', () => {
  const html = readFileSync('docs/reviews/maintainability.html', 'utf8');
  const { files, excluded, missing, buildFailed } = JSON.parse(html.split('id="audit">')[1].split('</script>')[0]);
  assert.equal(buildFailed, false);
  assert.deepEqual(missing, []);
  for (const suffix of ['.ts', '.cs', '.scss', '.html']) {
    assert.ok(Object.keys(files).some(file => file.endsWith(suffix)), suffix);
  }
  for (const file of excluded) assert.ok(!Object.hasOwn(files, file), file);
  for (const [file, issues] of Object.entries(files)) {
    if (!issues.length) continue;
    const lines = readFileSync(file, 'utf8').split(/\r?\n/);
    const seen = new Set();
    for (const issue of issues) {
      assert.ok(issue.line > 0 && issue.line <= lines.length && issue.column > 0, file);
      const key = JSON.stringify(issue);
      assert.ok(!seen.has(key), file + ' ' + key);
      seen.add(key);
    }
  }
});
