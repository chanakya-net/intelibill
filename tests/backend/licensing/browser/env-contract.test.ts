import { describe, expect, test } from 'bun:test';
import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { join, resolve } from 'node:path';

const BROWSER_DIR = import.meta.dir;
const REPO_ROOT = resolve(BROWSER_DIR, '../../../..');
const INTEGRATION_DIR = join(REPO_ROOT, 'tests/backend/licensing/integration');
const SHELL_HARNESS_ROOTS = [
  join(REPO_ROOT, 'tests/backend/licensing/acceptance'),
  join(REPO_ROOT, 'scripts/licensing'),
  join(REPO_ROOT, 'scripts/dev'),
];

const STANDARD_ENV_VARS = new Set([
  'CI',
  'HOME',
  'LANG',
  'PATH',
  'PWD',
  'SHELL',
  'TEMP',
  'TERM',
  'TMP',
  'TMPDIR',
  'TZ',
  'USER',
]);

const STANDARD_ENV_PREFIXES = ['ASPNETCORE_', 'DOTNET_', 'LC_', 'NODE_', 'PLAYWRIGHT_', 'PW_'];

function isStandardEnvVar(name: string): boolean {
  if (STANDARD_ENV_VARS.has(name)) {
    return true;
  }
  return STANDARD_ENV_PREFIXES.some(prefix => name.startsWith(prefix));
}

function readFilesWithExt(dir: string, extension: string, recursive: boolean): Map<string, string> {
  const result = new Map<string, string>();
  if (!existsSync(dir)) {
    return result;
  }
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    if (entry.name === 'bin' || entry.name === 'obj' || entry.name === 'node_modules') {
      continue;
    }
    const fullPath = join(dir, entry.name);
    if (entry.isDirectory() && recursive) {
      for (const [subPath, content] of readFilesWithExt(fullPath, extension, true)) {
        result.set(subPath, content);
      }
      continue;
    }
    if (entry.isFile() && entry.name.endsWith(extension)) {
      result.set(fullPath, readFileSync(fullPath, 'utf8'));
    }
  }
  return result;
}

function addDictKeys(dictBody: string, prefix: string, vars: Set<string>): void {
  for (const match of dictBody.matchAll(/\["([A-Za-z0-9_]+)"\]\s*=/g)) {
    vars.add(prefix + match[1]);
  }
}

function collectDirectCSharpEnvVars(source: string, vars: Set<string>): void {
  for (const match of source.matchAll(/\.Environment\["([A-Za-z0-9_]+)"\]\s*=/g)) {
    vars.add(match[1]);
  }
  const inlineLoopPattern =
    /foreach\s*\(var\s*\((\w+),\s*\w+\)\s+in\s+new\s+Dictionary<string,\s*string\??>\s*\{([\s\S]*?)\}\)\s*[\w.]+\.Environment\[\1\]\s*=/g;
  for (const match of source.matchAll(inlineLoopPattern)) {
    addDictKeys(match[2], '', vars);
  }
  const namedDictPattern = /var\s+(\w+)\s*=\s*new\s+Dictionary<string,\s*string\??>\s*\{([\s\S]*?)\};/g;
  for (const match of source.matchAll(namedDictPattern)) {
    const dictVar = match[1];
    const loopPattern = new RegExp(
      `foreach\\s*\\(var\\s*\\((\\w+),\\s*\\w+\\)\\s+in\\s+${dictVar}\\)\\s*[\\w.]+\\.Environment\\[\\1\\]\\s*=`,
    );
    if (loopPattern.test(source)) {
      addDictKeys(match[2], '', vars);
    }
  }
}

function collectPrefixedCSharpEnvVars(
  filePath: string,
  source: string,
  allFiles: Map<string, string>,
  vars: Set<string>,
): void {
  const inlinePrefixedPattern =
    /new\s+Dictionary<string,\s*string\??>\s*\{([\s\S]*?)\}\s*\)\s*[\w.]+\.Environment\["([A-Za-z0-9_]+)"\s*\+\s*\w+\]\s*=/g;
  for (const match of source.matchAll(inlinePrefixedPattern)) {
    addDictKeys(match[1], match[2], vars);
  }

  const prefixAssign = source.match(/\.Environment\["([A-Za-z0-9_]+)"\s*\+\s*\w+\]\s*=/);
  if (prefixAssign) {
    const callPattern = /RunPlaywrightAsync\(\s*new\s+Dictionary<string,\s*string\??>\s*\{([\s\S]*?)\}/g;
    for (const match of source.matchAll(callPattern)) {
      addDictKeys(match[1], prefixAssign[1], vars);
    }
  }

  const runBrowserPrefix = source.match(/RunBrowserAsync\([^;]*?"([A-Za-z0-9_]+_)"\s*,/);
  if (!runBrowserPrefix) {
    return;
  }
  const prefix = runBrowserPrefix[1];
  const basePath = filePath.replace(/\.cs$/, '');
  let combined = source;
  for (const [otherPath, otherSource] of allFiles) {
    if (otherPath !== filePath && otherPath.startsWith(basePath + '.')) {
      combined += '\n' + otherSource;
    }
  }
  for (const match of combined.matchAll(/var\s+targets\s*=\s*new\s+Dictionary<string,\s*string\??>\s*\{([\s\S]*?)\};/g)) {
    addDictKeys(match[1], prefix, vars);
  }
  for (const match of combined.matchAll(/targets\["([A-Za-z0-9_]+)"\]\s*=/g)) {
    vars.add(prefix + match[1]);
  }
  for (const match of combined.matchAll(/new\[\]\s*\{([^}]+)\}[\s\S]{0,120}?targets\[\w+\]\s*=/g)) {
    for (const tupleKey of match[1].matchAll(/\(\s*"([A-Za-z0-9_]+)"\s*,/g)) {
      vars.add(prefix + tupleKey[1]);
    }
  }
}

function collectCSharpHarnessEnvVars(): Set<string> {
  const vars = new Set<string>();
  const csFiles = readFilesWithExt(INTEGRATION_DIR, '.cs', true);
  for (const [filePath, source] of csFiles) {
    collectDirectCSharpEnvVars(source, vars);
    collectPrefixedCSharpEnvVars(filePath, source, csFiles, vars);
  }
  return vars;
}

// Acceptance suites driven by bash runners set env vars in scripts rather than xUnit C# files.
function collectShellHarnessEnvVars(): Set<string> {
  const vars = new Set<string>();
  for (const root of SHELL_HARNESS_ROOTS) {
    const scripts = readFilesWithExt(root, '.sh', true);
    for (const source of scripts.values()) {
      if (!source.includes('tests/backend/licensing/browser/playwright')) {
        continue;
      }
      for (const match of source.matchAll(/\b([A-Z][A-Z0-9_]+)=/g)) {
        vars.add(match[1]);
      }
      for (const match of source.matchAll(/\$\{([A-Z][A-Z0-9_]+)(?::[-?+]|\})/g)) {
        vars.add(match[1]);
      }
    }
  }
  return vars;
}

function extractBalancedBody(source: string, openBraceIndex: number): string {
  let depth = 0;
  for (let i = openBraceIndex; i < source.length; i++) {
    const ch = source[i];
    if (ch === '{') {
      depth++;
    } else if (ch === '}') {
      depth--;
      if (depth === 0) {
        return source.slice(openBraceIndex + 1, i);
      }
    }
  }
  return source.slice(openBraceIndex + 1);
}

function discoverLocalHelpers(source: string): Map<string, string> {
  const helpers = new Map<string, string>();
  const prefixedFnPattern =
    /function\s+(\w+)\s*\(\s*(\w+)\s*:\s*string\s*\)[\s\S]{0,120}?process\.env\[(?:'([A-Za-z0-9_]+)'|"([A-Za-z0-9_]+)")\s*\+\s*\2\]/g;
  for (const match of source.matchAll(prefixedFnPattern)) {
    helpers.set(match[1], match[3] ?? match[4]);
  }
  const prefixedArrowPattern =
    /const\s+(\w+)\s*=\s*\(\s*(\w+)\s*:\s*string\s*\)\s*=>\s*process\.env\[(?:'([A-Za-z0-9_]+)'|"([A-Za-z0-9_]+)")\s*\+\s*\2\]/g;
  for (const match of source.matchAll(prefixedArrowPattern)) {
    helpers.set(match[1], match[3] ?? match[4]);
  }
  const unprefixedFnPattern = /function\s+(\w+)\s*\(\s*(\w+)\s*:\s*string\s*\)[\s\S]{0,120}?process\.env\[\2\]/g;
  for (const match of source.matchAll(unprefixedFnPattern)) {
    helpers.set(match[1], '');
  }
  return helpers;
}

function discoverExportedHelpers(tsFiles: Map<string, string>): Map<string, Map<string, string>> {
  const exported = new Map<string, Map<string, string>>();
  for (const [fileName, source] of tsFiles) {
    const modulePath = './' + fileName.replace(/\.ts$/, '');
    const locals = discoverLocalHelpers(source);
    const moduleExports = new Map<string, string>();
    for (const [fnName, prefix] of locals) {
      if (new RegExp(`export\\s+(?:function|const)\\s+${fnName}\\b`).test(source)) {
        moduleExports.set(fnName, prefix);
      }
    }
    const wrapperPattern = /export\s+function\s+(\w+)\s*\(\s*(\w+)\s*:\s*string\s*\)[\s\S]{0,120}?\b(\w+)\(\2\)/g;
    for (const match of source.matchAll(wrapperPattern)) {
      const targetPrefix = moduleExports.get(match[3]) ?? locals.get(match[3]);
      if (targetPrefix !== undefined) {
        moduleExports.set(match[1], targetPrefix);
      }
    }
    if (moduleExports.size > 0) {
      exported.set(modulePath, moduleExports);
    }
  }
  return exported;
}

function addImportedHelpers(
  source: string,
  exportedHelpers: Map<string, Map<string, string>>,
  localHelpers: Map<string, string>,
): void {
  for (const match of source.matchAll(/import\s*\{([\s\S]*?)\}\s*from\s*['"](\.[^'"]+)['"]/g)) {
    const moduleHelpers = exportedHelpers.get(match[2]);
    if (!moduleHelpers) {
      continue;
    }
    for (const part of match[1].split(',')) {
      const cleaned = part.trim().replace(/^type\s+/, '');
      const alias = cleaned.match(/^(\w+)(?:\s+as\s+(\w+))?$/);
      const helperPrefix = alias ? moduleHelpers.get(alias[1]) : undefined;
      if (alias && helperPrefix !== undefined) {
        localHelpers.set(alias[2] ?? alias[1], helperPrefix);
      }
    }
  }
}

function expandTemplateEnvRead(source: string, template: string, vars: Set<string>): void {
  const dynamic = template.match(/^([A-Za-z0-9_]*)\$\{(\w+)(?:\.toUpperCase\(\))?\}([A-Za-z0-9_]*)$/);
  if (!dynamic) {
    vars.add(template);
    return;
  }
  const [, prefix, param, suffix] = dynamic;
  const unionPattern = new RegExp(`\\b${param}\\s*:\\s*(['"][A-Za-z0-9_]+['"](?:\\s*\\|\\s*['"][A-Za-z0-9_]+['"])+)`);
  const unionMatch = source.match(unionPattern);
  if (!unionMatch) {
    vars.add(template);
    return;
  }
  const toUpper = template.includes('.toUpperCase()');
  for (const literal of unionMatch[1].matchAll(/['"]([A-Za-z0-9_]+)['"]/g)) {
    const segment = toUpper ? literal[1].toUpperCase() : literal[1];
    vars.add(prefix + segment + suffix);
  }
}

function addWrapperCallArgs(
  source: string,
  fnName: string,
  argIdx: number,
  prefix: string,
  vars: Set<string>,
): void {
  for (const call of source.matchAll(new RegExp(`\\b${fnName}\\(([^)]*)\\)`, 'g'))) {
    const arg = call[1].split(',')[argIdx]?.trim();
    const literal = arg?.match(/^(?:'([A-Za-z0-9_]+)'|"([A-Za-z0-9_]+)")$/);
    if (literal) {
      vars.add(prefix + (literal[1] ?? literal[2]));
    }
  }
}

function addHelperForwards(
  source: string,
  fnName: string,
  body: string,
  params: string[],
  localHelpers: Map<string, string>,
  vars: Set<string>,
): void {
  for (const [helperName, prefix] of localHelpers) {
    for (let argIdx = 0; argIdx < params.length; argIdx++) {
      if (new RegExp(`\\b${helperName}\\(\\s*${params[argIdx]}\\s*\\)`).test(body)) {
        addWrapperCallArgs(source, fnName, argIdx, prefix, vars);
      }
    }
  }
}

function collectSecondaryWrapperReads(
  source: string,
  localHelpers: Map<string, string>,
  vars: Set<string>,
): void {
  const fnPattern = /function\s+(\w+)\s*\(([^)]*)\)\s*(?::[^{]+)?\{/g;
  for (const match of source.matchAll(fnPattern)) {
    const fnName = match[1];
    if (localHelpers.has(fnName) || match.index === undefined) {
      continue;
    }
    const openBraceIndex = match.index + match[0].length - 1;
    const body = extractBalancedBody(source, openBraceIndex);
    const params = match[2]
      .split(',')
      .map(param => param.trim().split(/[\s:?=]/)[0])
      .filter(Boolean);
    addHelperForwards(source, fnName, body, params, localHelpers, vars);
  }
}

function collectTsEnvReads(
  source: string,
  exportedHelpers: Map<string, Map<string, string>>,
): { vars: Set<string>; unrecognized: string[] } {
  const vars = new Set<string>();
  const unrecognized: string[] = [];

  for (const match of source.matchAll(/process\.env.{0,60}/g)) {
    const snippet = match[0];
    const known =
      /^process\.env\[(?:'[A-Za-z0-9_]+'|"[^"]+")\]/.test(snippet) ||
      /^process\.env\.[A-Za-z0-9_]+/.test(snippet) ||
      /^process\.env\[(?:'[A-Za-z0-9_]+'|"[^"]+")\s*\+\s*\w+\]/.test(snippet) ||
      /^process\.env\[\w+\]/.test(snippet) ||
      /^process\.env\[`[^`]+`\]/.test(snippet);
    if (!known) {
      unrecognized.push(snippet);
    }
  }

  for (const match of source.matchAll(/process\.env\[(?:'([A-Za-z0-9_]+)'|"([A-Za-z0-9_]+)")\]/g)) {
    vars.add(match[1] ?? match[2]);
  }
  for (const match of source.matchAll(/process\.env\.([A-Za-z0-9_]+)/g)) {
    vars.add(match[1]);
  }
  for (const match of source.matchAll(/process\.env\[`([^`]+)`\]/g)) {
    expandTemplateEnvRead(source, match[1], vars);
  }

  const localHelpers = discoverLocalHelpers(source);
  addImportedHelpers(source, exportedHelpers, localHelpers);
  for (const [helperName, prefix] of localHelpers) {
    const callPattern = new RegExp(`\\b${helperName}\\(\\s*(?:'([A-Za-z0-9_]+)'|"([A-Za-z0-9_]+)")\\s*\\)`, 'g');
    for (const match of source.matchAll(callPattern)) {
      vars.add(prefix + (match[1] ?? match[2]));
    }
  }
  collectSecondaryWrapperReads(source, localHelpers, vars);

  return { vars, unrecognized };
}

function loadBrowserTsFiles(): Map<string, string> {
  const files = new Map<string, string>();
  const names = readdirSync(BROWSER_DIR)
    .filter(name => name.endsWith('.ts') && name !== 'env-contract.test.ts')
    .sort();
  for (const name of names) {
    files.set(name, readFileSync(join(BROWSER_DIR, name), 'utf8'));
  }
  return files;
}

describe('licensing browser env var contract', () => {
  const tsFiles = loadBrowserTsFiles();
  const exportedHelpers = discoverExportedHelpers(tsFiles);
  const harnessEnvVars = new Set([...collectCSharpHarnessEnvVars(), ...collectShellHarnessEnvVars()]);

  test('every process.env read uses a statically auditable pattern', () => {
    const unrecognized: string[] = [];
    for (const [fileName, source] of tsFiles) {
      const { unrecognized: hits } = collectTsEnvReads(source, exportedHelpers);
      for (const hit of hits) {
        unrecognized.push(`${fileName}: ${hit}`);
      }
    }
    expect(unrecognized).toEqual([]);
  });

  test('every env var read by licensing browser specs, fixtures, and configs is set by a harness', () => {
    const missing: string[] = [];
    for (const [fileName, source] of tsFiles) {
      const { vars } = collectTsEnvReads(source, exportedHelpers);
      for (const envVar of [...vars].sort()) {
        if (isStandardEnvVar(envVar)) {
          continue;
        }
        if (!harnessEnvVars.has(envVar)) {
          missing.push(`${fileName} reads ${envVar}`);
        }
      }
    }
    expect(missing).toEqual([]);
  });
});
