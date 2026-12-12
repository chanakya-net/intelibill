import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { pathToFileURL } from 'node:url';
import { collectResults } from './backend.mjs';
import { isScaffold } from './sources.mjs';
import { limits, repositoryPath } from './scope.mjs';

test('omit build output, snapshots and paired migrations without hiding handwritten code', () => {
  const migration = 'src/backend/Project/Migrations/Schema.cs';
  const paths = new Set(['src/backend/Project/Migrations/Schema.Designer.cs']);
  assert.equal(isScaffold(migration, paths), true);
  assert.equal(isScaffold(migration, new Set()), false);
  assert.equal(isScaffold('src/backend/Project/obj/Debug/Example.cs', paths), true);
  assert.equal(isScaffold('src/backend/Project/Data/ContextModelSnapshot.cs', paths), true);
  assert.equal(isScaffold('src/backend/Project/Coverage/Policy.cs', paths), false);
  assert.equal(repositoryPath('src\\backend\\Example.cs'), 'src/backend/Example.cs');
});

test('keep the report limits aligned with the C# analyzer and frontend rules', () => {
  const analyzer = readFileSync('scripts/quality/SourceSizeAnalyzer.cs', 'utf8');
  const expected = {
    MaxLineLength: limits.lineLength,
    MaxFileLines: limits.lines,
    MaxMemberLines: limits.functionLines,
    MaxParameters: limits.parameters,
    MaxNesting: limits.depth,
  };
  for (const [name, limit] of Object.entries(expected)) {
    assert.ok(analyzer.includes(`const int ${name} = ${limit};`), name);
  }
});

test('shared Roslyn locations count once and suppressed diagnostics stay distinct from active errors', () => {
  const file = 'src/backend/Example.cs';
  const files = { [file]: [] };
  const result = {
    ruleId: 'IB1001',
    level: 'error',
    message: { text: 'Line too long' },
    locations: [{ physicalLocation: {
      artifactLocation: { uri: pathToFileURL(file).href },
      region: { startLine: 7, startColumn: 2 },
    } }],
  };
  const seen = new Set();
  collectResults(files, [result], seen);
  collectResults(files, [result, { ...result, suppressions: [{ kind: 'inSource' }] }], seen);
  assert.deepEqual(files[file].map(row => [row.line, row.column, row.suppressed]), [[7, 2, false], [7, 2, true]]);
  assert.throws(() => collectResults(files, [{ ruleId: 'IB1001' }], seen), /Unlocated/);
});
