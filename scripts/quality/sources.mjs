import { execFileSync } from 'node:child_process';
import { existsSync, readFileSync } from 'node:fs';
import { matchesGlob } from 'node:path';
import { ignored, isGenerated, webRoots } from './scope.mjs';

const backendIgnored = ['**/{bin,obj,.nuget}/**', '**/*ModelSnapshot.cs'];

export function isScaffold(file, paths) {
  return backendIgnored.some(pattern => matchesGlob(file, pattern)) ||
    (file.includes('/Migrations/') && paths.has(file.replace(/\.cs$/, '.Designer.cs')));
}

export function sources(roots = webRoots) {
  const paths = new Set(execFileSync('git', [
    'ls-files', '-z', '--cached', '--others', '--exclude-standard', '--', ...roots,
  ], { encoding: 'utf8', maxBuffer: 16 * 1024 * 1024 }).split('\0').filter(file => file && existsSync(file)));
  const cs = [];
  const web = [];
  const excluded = [];
  for (const file of paths) {
    const frontend = webRoots.some(root => file.startsWith(root + '/'));
    const backend = !frontend && file.endsWith('.cs');
    if (!backend && !(frontend && /\.([cm]?ts|html|s?css)$/.test(file))) continue;
    if ((backend && isScaffold(file, paths)) || ignored.some(pattern => matchesGlob(file, pattern)) ||
        isGenerated(readFileSync(file, 'utf8'))) {
      excluded.push(file);
    } else {
      (backend ? cs : web).push(file);
    }
  }
  return { cs, web, excluded };
}
