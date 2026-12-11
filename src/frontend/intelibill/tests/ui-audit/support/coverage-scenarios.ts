import type { AuditRole, AuditViewport, RouteManifestEntry, RouteState, RouteZone } from '../route-manifest.types';

export type CoverageScenarioKind = 'core' | 'locale' | 'role' | 'flag' | 'offline' | 'print';
export type CoverageInteraction = 'submit' | null;
export interface CoverageScenario {
  readonly id: string;
  readonly kind: CoverageScenarioKind;
  readonly zone: RouteZone;
  readonly route: string;
  readonly url: string;
  readonly state: RouteState;
  readonly viewport: AuditViewport;
  readonly locale: string;
  readonly role: AuditRole | null;
  readonly featureFlags: readonly string[];
  readonly media: 'screen' | 'print';
  readonly offline: boolean;
  readonly interaction: CoverageInteraction;
}
type ScenarioInput = Omit<CoverageScenario, 'id'>;
export function scenarioId(scenario: ScenarioInput | CoverageScenario): string {
  const parts = [
    scenario.kind,
    scenario.zone,
    scenario.route,
    scenario.state,
    scenario.viewport,
    scenario.locale,
    scenario.role ?? 'anonymous',
    scenario.featureFlags.join('+') || 'no-flags',
    scenario.media,
    scenario.offline ? 'offline' : 'online',
    scenario.interaction ?? 'passive',
  ];
  return parts.join('--').replaceAll(/[^a-zA-Z0-9_-]+/g, '-').replaceAll(/^-|-$/g, '');
}
export function buildScenarioCatalog(
  manifest: readonly RouteManifestEntry[],
): readonly CoverageScenario[] {
  const scenarios = manifest.flatMap((entry) => [
    ...coreScenarios(entry),
    ...localeScenarios(entry),
    ...roleScenarios(entry),
    ...flagScenarios(entry),
    ...offlineScenarios(entry),
    ...printScenarios(entry),
  ]);
  const unique = new Map(scenarios.map((scenario) => [scenario.id, scenario]));
  return [...unique.values()].sort((left, right) => left.id.localeCompare(right.id));
}
function coreScenarios(entry: RouteManifestEntry): CoverageScenario[] {
  return entry.states.flatMap((state) =>
    entry.viewports.map((viewport) => createScenario(entry, 'core', { state, viewport })),
  );
}
function localeScenarios(entry: RouteManifestEntry): CoverageScenario[] {
  if (!['login', 'dashboard'].includes(entry.path)) return [];
  return entry.locales.map((locale) => createScenario(entry, 'locale', { locale }));
}

function roleScenarios(entry: RouteManifestEntry): CoverageScenario[] {
  if (!['dashboard', 'sales'].includes(entry.path)) return [];
  return entry.roles.map((role) => createScenario(entry, 'role', { role }));
}

function flagScenarios(entry: RouteManifestEntry): CoverageScenario[] {
  return entry.featureFlags.map((featureFlag) =>
    createScenario(entry, 'flag', { featureFlags: [featureFlag] }),
  );
}

function offlineScenarios(entry: RouteManifestEntry): CoverageScenario[] {
  if (!['login', 'sales/new'].includes(entry.path)) return [];
  return [createScenario(entry, 'offline', { offline: true })];
}

function printScenarios(entry: RouteManifestEntry): CoverageScenario[] {
  if (entry.printProfile === undefined) return [];
  return [createScenario(entry, 'print', { media: 'print' })];
}

function createScenario(
  entry: RouteManifestEntry,
  kind: CoverageScenarioKind,
  overrides: Partial<ScenarioInput> = {},
): CoverageScenario {
  const state = overrides.state ?? 'default';
  const scenario: ScenarioInput = {
    kind,
    zone: entry.zone,
    route: entry.path,
    url: resolveRouteUrl(entry),
    state,
    viewport: overrides.viewport ?? 'desktop',
    locale: overrides.locale ?? entry.locales[0] ?? 'en-IN',
    role: overrides.role ?? entry.roles[0] ?? null,
    featureFlags: overrides.featureFlags ?? entry.featureFlags,
    media: overrides.media ?? 'screen',
    offline: overrides.offline ?? false,
    interaction:
      overrides.interaction ?? (['submitting', 'validation-error'].includes(state) ? 'submit' : null),
  };
  return { id: scenarioId(scenario), ...scenario };
}

function resolveRouteUrl(entry: RouteManifestEntry): string {
  if (entry.path === '**') return '/ui-audit-not-found';
  const parameters = entry.parameterFactory?.() ?? {};
  const path = entry.path.replaceAll(/:([^/]+)/g, (_match, name: string) => parameters[name] ?? name);
  if (path === 'reset-password') return `/${path}?token=ui-audit-token&email=audit@example.com`;
  return `/${path}`;
}
