import { ChangeDetectionStrategy, Component, computed, input, linkedSignal, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { IbButtonDirective, IbTagComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import {
  LucideChevronDown,
  LucidePencil,
  LucidePlus,
  LucideRotateCcw,
  LucideSave,
} from '@lucide/angular';

import {
  MAPPING_GROUPS,
  RATE_ROLES,
  TAX_HEADS,
  buildMappingDefaults,
  describeQualifiedDefault,
  isGroupMapping,
  mappingKey,
  type TallyMappingDefault,
} from '../models/tally-mapping-defaults';
import type {
  TallyBank,
  TallyExpenseCategory,
  TallyLedgerMapping,
  TallyMappingUpdate,
  TallyProfile,
} from '../models/tally.models';
import { normalizeTallyRate, validTallyName } from '../models/tally-validation';

interface MappingRow extends TallyMappingDefault {
  readonly key: string;
  readonly custom: boolean;
  readonly groupOnly: boolean;
  readonly unmapped: boolean;
}

interface MappingGroupView {
  readonly group: string;
  readonly rows: readonly MappingRow[];
  readonly customCount: number;
}

type EditableCell = 'ledgerName' | 'parentGroup';

@Component({
  selector: 'app-tally-ledger-mapping-table',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    FormsModule,
    IbButtonDirective,
    IbTagComponent,
    LucideChevronDown,
    LucidePencil,
    LucidePlus,
    LucideRotateCcw,
    LucideSave,
    TranslocoPipe,
  ],
  templateUrl: './tally-ledger-mapping-table.component.html',
  styleUrls: ['./tally-panels.scss', './tally-ledger-mapping-table.component.scss'],
})
export class TallyLedgerMappingTableComponent {
  readonly profile = input.required<TallyProfile>();
  readonly banks = input<readonly TallyBank[]>([]);
  readonly categories = input<readonly TallyExpenseCategory[]>([]);
  readonly canEdit = input.required<boolean>();
  readonly busy = input.required<boolean>();
  readonly save = output<TallyMappingUpdate>();

  protected readonly rateRoles = RATE_ROLES;
  protected readonly taxHeads = TAX_HEADS;
  protected readonly rateRole = signal<(typeof RATE_ROLES)[number]>('Sales');
  protected readonly head = signal<(typeof TAX_HEADS)[number]>('Cgst');
  protected readonly rate = signal('');
  protected readonly requiresHead = computed(
    () => this.rateRole() !== 'Sales' && this.rateRole() !== 'Purchase',
  );

  private readonly persisted = computed(() => this.profile().mappings, {
    equal: (left, right) => JSON.stringify(left) === JSON.stringify(right),
  });
  private readonly draft = linkedSignal(this.persisted);
  protected readonly dirty = computed(
    () => JSON.stringify(this.draft()) !== JSON.stringify(this.persisted()),
  );
  protected readonly customCount = computed(() => this.draft().length);
  protected readonly canModify = computed(
    () => this.canEdit() && !this.busy() && !!this.profile().companyName,
  );

  protected readonly groups = computed<readonly MappingGroupView[]>(() => {
    const rows = this.rows();
    const known = new Set(Object.values(MAPPING_GROUPS).flat());
    const rawGroups = [
      ...Object.entries(MAPPING_GROUPS).map(([group, roles]) => ({
        group,
        rows: rows.filter((row) => roles.includes(row.role)),
      })),
      { group: 'other', rows: rows.filter((row) => !known.has(row.role)) },
    ];
    return rawGroups
      .filter((group) => group.rows.length > 0)
      .map((group) => ({
        ...group,
        customCount: group.rows.filter((row) => row.custom).length,
      }));
  });

  protected readonly rateQualifier = computed(() => {
    const rate = normalizeTallyRate(this.rate());
    if (rate === null) {
      return null;
    }
    return this.requiresHead() ? `${this.head()}:${rate}` : rate;
  });

  protected readonly canAddRate = computed(() => {
    const qualifier = this.rateQualifier();
    return (
      this.canModify() &&
      qualifier !== null &&
      !this.draft().some((row) => row.role === this.rateRole() && row.qualifier === qualifier)
    );
  });

  protected readonly validation = computed(() => {
    const seen = new Map<string, TallyLedgerMapping>();
    for (const row of this.draft()) {
      if (
        !validTallyName(row.parentGroup) ||
        (!isGroupMapping(row.role) && !validTallyName(row.ledgerName))
      ) {
        return 'tally.errors.ledgerNameInvalid';
      }
      if (isGroupMapping(row.role)) {
        continue;
      }
      const key = row.ledgerName.trim().toLowerCase();
      const existing = seen.get(key);
      if (existing && !sharesCash(row, existing)) {
        return 'tally.errors.ledgerNameDuplicate';
      }
      seen.set(key, row);
    }
    return '';
  });

  protected readonly canSave = computed(() => this.canModify() && this.dirty() && !this.validation());

  protected edit(row: MappingRow): void {
    const { role, qualifier, ledgerName, parentGroup } = row;
    this.draft.update((rows) => [...rows, { role, qualifier, ledgerName, parentGroup }]);
  }

  protected reset(key: string): void {
    this.draft.update((rows) => rows.filter((row) => mappingKey(row) !== key));
  }

  protected editCell(key: string, field: EditableCell, value: string): void {
    this.draft.update((rows) =>
      rows.map((row) => (mappingKey(row) === key ? { ...row, [field]: value } : row)),
    );
  }

  protected addRate(): void {
    const qualifier = this.rateQualifier();
    if (!this.canAddRate() || qualifier === null) {
      return;
    }
    const mapping = describeQualifiedDefault(this.rateRole(), qualifier);
    if (!mapping) {
      return;
    }
    this.draft.update((rows) => [...rows, mapping]);
    this.rate.set('');
  }

  protected submit(): void {
    if (!this.canSave()) {
      return;
    }
    const mappings = this.draft().map(({ role, qualifier, ledgerName, parentGroup }) => ({
      role,
      qualifier,
      ledgerName: ledgerName.trim(),
      parentGroup: parentGroup.trim(),
    }));
    this.save.emit({ version: this.profile().version, mappings });
  }

  private rows(): MappingRow[] {
    const defaults = buildMappingDefaults(this.banks(), this.categories());
    const byKey = new Map(defaults.map((row) => [mappingKey(row), this.row(row, false)]));
    for (const mapping of this.draft()) {
      const key = mappingKey(mapping);
      byKey.set(key, this.row({ ...byKey.get(key), ...mapping }, true));
    }
    return [...byKey.values()];
  }

  private row(mapping: TallyMappingDefault, custom: boolean): MappingRow {
    const groupOnly = isGroupMapping(mapping.role);
    return {
      ...mapping,
      custom,
      key: mappingKey(mapping),
      groupOnly,
      unmapped: !groupOnly && !mapping.ledgerName && !mapping.parentGroup,
    };
  }
}

function sharesCash(left: TallyLedgerMapping, right: TallyLedgerMapping): boolean {
  const roles = new Set([left.role, right.role]);
  return (
    roles.has('Cash') &&
    roles.has('ExpenseUnpaidSource') &&
    left.parentGroup.trim().toLowerCase() === right.parentGroup.trim().toLowerCase()
  );
}
