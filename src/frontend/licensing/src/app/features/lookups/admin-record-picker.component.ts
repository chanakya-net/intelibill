import { ChangeDetectionStrategy, Component, computed, inject, input, output, viewChild } from '@angular/core';
import { IbRecordPickerComponent, type IbRecordChoice, type IbRecordChoicePage } from '@intelibill/ui';
import { TranslocoService } from '@jsverse/transloco';
import { map, type Observable } from 'rxjs';
import { injectAdminLanguage } from '../../core/i18n/admin-languages';
import { AdminLookupHttp } from './admin-lookup-http';
import { AdminSessionService } from '../auth/admin-session.service';
import { injectFinanceUpdates } from '../../core/live/admin-finance-live';

export type AdminLookupKind = 'billing-accounts' | 'orders' | 'shops';

interface LookupRow {
  readonly id: string;
  readonly name: string;
  readonly reference: string | null;
  readonly amountPaise?: number | null;
  readonly currency?: string | null;
  readonly createdAt?: string | null;
  readonly state?: string | null;
}

interface LookupPage {
  readonly items: readonly LookupRow[];
  readonly nextCursor: string | null;
  readonly accountId?: string | null;
}

@Component({
  selector: 'adm-record-picker',
  imports: [IbRecordPickerComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { style: 'display: block; width: 100%; min-width: 0;' },
  template: `
    <ib-record-picker [controlId]="controlId()" [load]="read" [scope]="scope()" [value]="value()"
      [valueLabel]="valueLabel()" [clearable]="clearable()" [labels]="labels()"
      [refreshVersion]="updates().version" [resolveValue]="true" [retainSelection]="retainSelection()"
      [disabled]="disabled() || financeDenied() || (kind() !== 'billing-accounts' && !parent())"
      (picked)="picked.emit($event)" />
  `,
})
export class AdminRecordPickerComponent {
  readonly kind = input<AdminLookupKind>('billing-accounts');
  readonly purpose = input.required<string>();
  readonly parent = input('');
  readonly value = input<string | null>('');
  readonly valueLabel = input('');
  readonly controlId = input<string>();
  readonly clearable = input(false);
  readonly retainSelection = input(true);
  readonly disabled = input(false);
  readonly picked = output<IbRecordChoice | null>();

  protected readonly updates = injectFinanceUpdates();
  protected readonly financeDenied = computed(() => this.updates().denied &&
    ['manual-payment', 'documents', 'refund', 'finance-attention', 'money-report'].includes(this.purpose()));
  private readonly lookup = inject(AdminLookupHttp);
  private readonly session = inject(AdminSessionService);
  private readonly transloco = inject(TranslocoService);
  private readonly locale = injectAdminLanguage();
  private readonly picker = viewChild.required(IbRecordPickerComponent);
  protected readonly scope = computed(() => JSON.stringify([
    this.session.adminId(), this.session.sessionId(), this.session.capabilities(),
    this.kind(), this.parent(), this.purpose(), this.locale(),
    this.financeDenied(),
  ]));
  protected readonly labels = computed(() => {
    this.locale();
    const t = (key: string) => this.transloco.translate('recordPicker.' + key);
    return { choose: t(this.kind()), filter: t('filter'), more: t('more'), clear: t('clear'), empty: t('empty'), retry: t('retry') };
  });

  focus(): void {
    this.picker().focus();
  }

  protected readonly read = (query: string, after: string | null): Observable<IbRecordChoicePage> => {
    const account = this.parent();
    const kind = this.kind();
    const url = kind === 'billing-accounts' ? '/api/admin/lookups/billing-accounts'
      : '/api/admin/accounts/' + encodeURIComponent(account) + '/lookups/' + kind;
    const session = this.session.sessionId();
    if (!session) throw new Error('Session required');
    return this.lookup.read<LookupPage>(url, { query, after, purpose: this.purpose() }, session).pipe(
      map(page => {
        if (kind !== 'billing-accounts' && page.accountId?.toLowerCase() !== account.toLowerCase()) throw new Error('Unexpected account');
        if (!Array.isArray(page.items) || page.items.length > 25) throw new Error('Unexpected lookup page');
        return { items: page.items.map(row => ({ id: row.id, label: this.describe(row) })), nextCursor: page.nextCursor };
      }),
    );
  };

  private describe(row: LookupRow): string {
    const locale = this.locale();
    const money = row.amountPaise != null && row.currency
      ? new Intl.NumberFormat(locale, { style: 'currency', currency: row.currency }).format(row.amountPaise / 100) : '';
    const date = row.createdAt && this.kind() === 'orders'
      ? new Intl.DateTimeFormat(locale, { dateStyle: 'medium', timeZone: 'Asia/Kolkata' }).format(new Date(row.createdAt)) : '';
    const state = row.state && this.kind() === 'orders'
      ? this.transloco.translate('recordPicker.states.' + row.state) : '';
    return [row.name, money, date, state, row.reference].filter(Boolean).join(' · ');
  }
}
