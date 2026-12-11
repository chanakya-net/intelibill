import { createHash } from 'node:crypto';
import { mkdtemp, mkdir, readFile, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

import { requiredValue } from '../../tests/helpers/required-value';

const globalStyles = `@import './theme.scss';
:root {
  --brand: #123456;
  --typescript-brand: #654321;
  --template-brand: #abcdef;
  --unused-token: 1rem;
}
.literal { color: var(--brand); animation: pulse 1s; }
.bound {}
.ng-array {}
.ng-object {}
.ng-conditional {}
.hosted {}
.host-bound {}
.bound-host {}
.ts-string {}
.if-only {}
.else-only {}
.switch-only {}
.switch-default-only {}
.for-only {}
.for-empty-only {}
.defer-only {}
.defer-placeholder-only {}
.defer-loading-only {}
.defer-error-only {}
.dynamic-success {}
.status-danger {}
.feature-only {}
.p-button {}
.pi-check {}
.md\\:block {}
.tooltip::before { content: "help"; }
.unused {}
.runtime-covered {}
.runtime-uncovered {}
.runtime-unobserved {}
@keyframes pulse { from { opacity: 0; } to { opacity: 1; } }
@keyframes dormant { from { opacity: 0; } to { opacity: 1; } }
@media (min-width: 40rem) { .responsive-only { display: block; } }
@supports (display: grid) { .supported-only { display: grid; } }
@media print { .print-only { display: block; } }
`;

const themeStyles = `@use './tokens';
$accent: tokens.$accent;
$unused-sass: pink;
@mixin card { border: 1px solid $accent; }
@mixin orphan { color: pink; }
%shared { padding: 1rem; }
@mixin card-namespaced { display: flex; }
.sass-user { @include card; @extend %shared; }
`;

const template = `<main class="literal component-class inline-class hoverable"
  [class.bound]="enabled"
  [style.--template-brand]="tone"
  [ngClass]="['ng-array', { 'ng-object': enabled }, enabled ? 'ng-conditional' : 'other']">
  <p-button styleClass="p-button"></p-button>
</main>
@if (enabled) {
  <span class="if-only"></span>
} @else {
  <span class="else-only"></span>
}
@switch (tone) {
  @case ('success') { <span class="switch-only"></span> }
  @default { <span class="switch-default-only"></span> }
}
@for (item of items; track item) {
  <span class="for-only"></span>
} @empty {
  <span class="for-empty-only"></span>
}
@defer {
  <span class="defer-only"></span>
} @placeholder {
  <span class="defer-placeholder-only"></span>
} @loading {
  <span class="defer-loading-only"></span>
} @error {
  <span class="defer-error-only"></span>
}`;

const component = `import { Component, HostBinding } from '@angular/core';
@Component({
  selector: 'app-example',
  templateUrl: './example.component.html',
  styleUrl: './example.component.scss',
  host: { class: 'hosted', '[class.host-bound]': 'enabled' },
  styles: [\`.inline-class { display: grid; }\`],
})
export class ExampleComponent {
  @HostBinding('class.bound-host') boundHost = true;
  readonly className = 'ts-string';
  readonly dynamicClass = 'dynamic-' + this.tone;
  readonly templateDynamicClass = \`status-\${this.tone}\`;
  readonly brand = document.body.style.getPropertyValue('--typescript-brand');
  readonly featureClass = this.enabled ? 'feature-only' : '';
  tone = 'success';
  enabled = true;
}
`;

export const temporaryProjects: string[] = [];

export async function fixtureProject(): Promise<string> {
  const root = await mkdtemp(join(tmpdir(), 'style-audit-'));
  temporaryProjects.push(root);
  await mkdir(join(root, 'src', 'app'), { recursive: true });
  await writeFile(
    join(root, 'angular.json'),
    JSON.stringify({
      projects: {
        APP: {
          sourceRoot: 'src',
          architect: {
            build: {
              options: { styles: ['src/styles.css'], browser: 'src/main.ts' },
            },
          },
        },
      },
    }),
  );
  await writeFile(join(root, 'package.json'), '{"name":"fixture","token":"secret-value"}');
  await writeFile(join(root, 'tsconfig.json'), '{"compilerOptions":{"strict":true}}');
  await writeFile(join(root, 'src', 'main.ts'), "import './app/example.component';\n");
  await writeFile(
    join(root, 'src', 'styles.css'),
    globalStyles,
  );
  await writeFile(
    join(root, 'src', 'theme.scss'),
    themeStyles,
  );
  await writeFile(
    join(root, 'src', 'namespaced.scss'),
    `@use './theme' as t;
.consumer { @include t.card-namespaced; }
`,
  );
  await writeFile(join(root, 'src', '_tokens.scss'), '$accent: rebeccapurple;\n');
  await writeFile(
    join(root, 'src', 'app', 'example.component.scss'),
    '.component-class { display: block; }\n',
  );
  await writeFile(
    join(root, 'src', 'app', 'example.component.html'),
    template,
  );
  await writeFile(
    join(root, 'src', 'app', 'example.component.ts'),
    component,
  );
  return root;
}

export interface AuditEntry {
  normalizedEntry: string;
  references: unknown[];
  disposition: string;
  risks: string[];
  allowlistReason: string | null;
}

export function entry(report: { entries: AuditEntry[] }, normalizedEntry: string) {
  return requiredValue(report.entries.find(item => item.normalizedEntry === normalizedEntry));
}

export async function styleHashes(root: string): Promise<Record<string, string>> {
  const paths = [
    'src/styles.css',
    'src/theme.scss',
    'src/_tokens.scss',
    'src/app/example.component.scss',
  ];
  return Object.fromEntries(
    await Promise.all(
      paths.map(async (path) => [
        path,
        createHash('sha256').update(await readFile(join(root, path))).digest('hex'),
      ]),
    ),
  );
}
