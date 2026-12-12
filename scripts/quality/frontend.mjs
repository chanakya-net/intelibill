import { readFileSync } from 'node:fs';
import { dirname, join, relative } from 'node:path';
import ts from 'typescript';
import { checkWeb } from './web-checks.mjs';
import { repositoryPath } from './scope.mjs';

function functionName(node) {
  if (ts.isConstructorDeclaration(node)) return 'constructor';
  if (node.name) return node.name.getText();
  const parent = node.parent;
  if (ts.isVariableDeclaration(parent) || ts.isPropertyAssignment(parent) || ts.isPropertyDeclaration(parent)) {
    return parent.name.getText();
  }
  if (ts.isCallExpression(parent)) {
    let callee = parent.expression;
    while (ts.isCallExpression(callee)) callee = callee.expression;
    const name = ts.isPropertyAccessExpression(callee) ? callee.name.text : ts.isIdentifier(callee) ? callee.text : 'anonymous';
    const first = parent.arguments[0];
    if (first && ts.isStringLiteralLike(first)) return name + ' · ' + first.text.slice(0, 100);
    return name.slice(-50) + ' callback';
  }
  return 'anonymous callback';
}

function mapSymbols(file, issues, owners) {
  const source = ts.createSourceFile(file, readFileSync(file, 'utf8'), ts.ScriptTarget.Latest, true);
  const positions = issues.map(issue => source.getPositionOfLineAndCharacter(issue.line - 1, issue.column - 1));
  function visit(node, type, member) {
    if (ts.isClassLike(node) || ts.isInterfaceDeclaration(node) || ts.isTypeAliasDeclaration(node) || ts.isEnumDeclaration(node)) {
      type = node.name?.text ?? '';
    }
    if (ts.isFunctionLike(node)) {
      member = [member, functionName(node)].filter(Boolean).join(' → ');
    }
    if (type && ts.isPropertyAssignment(node) && ['templateUrl', 'styleUrl', 'styleUrls'].includes(node.name.getText())) {
      const value = node.initializer;
      for (const url of ts.isArrayLiteralExpression(value) ? value.elements : [value]) {
        if (!ts.isStringLiteralLike(url)) continue;
        const path = repositoryPath(join(dirname(file), url.text));
        if (!owners.has(path)) owners.set(path, new Set());
        owners.get(path).add(type);
      }
    }
    if (type || member) {
      const start = node.getStart();
      for (const [i, offset] of positions.entries()) {
        if (issues[i].rule !== 'max-lines' && start <= offset && offset < node.end) {
          Object.assign(issues[i], { type, member });
        }
      }
    }
    ts.forEachChild(node, child => visit(child, type, member));
  }
  visit(source, '', '');
}

export async function frontend(paths) {
  const files = {};
  const owners = new Map();
  const { results, css } = await checkWeb(paths);
  for (const result of results) {
    const file = repositoryPath(relative('.', result.filePath));
    const messages = [...result.messages, ...result.suppressedMessages];
    files[file] = messages.map(({ ruleId, message, line, column, endLine, endColumn, severity, suppressions }) => ({
      rule: ruleId ?? 'eslint', line: line ?? 1, column: column ?? 1, endLine, endColumn, message,
      severity: severity === 2 ? 'Error' : 'Warning',
      suppressed: Boolean(suppressions?.length),
    }));
    if (/\.[cm]?ts$/.test(file)) mapSymbols(file, files[file], owners);
  }

  for (const result of css.results) {
    const file = repositoryPath(relative('.', result.source));
    if (result.ignored || result.invalidOptionWarnings.length || result.parseErrors.length) throw new Error('Invalid style scan ' + file);
    files[file] = result.warnings.map(({ rule, text, line, column, severity }) => ({
      rule, message: text, line, column, severity: severity === 'error' ? 'Error' : 'Warning',
    }));
  }
  for (const [file, types] of owners) {
    for (const issue of files[file] ?? []) issue.type = [...types].join(', ');
  }
  for (const file of paths) {
    if (!files[file]) throw new Error('Missing lint result ' + file);
  }
  return files;
}
