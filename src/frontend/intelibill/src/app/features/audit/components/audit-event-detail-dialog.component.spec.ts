import { TestBed } from '@angular/core/testing';
import type { AuditEventDto } from '@intelibill/api';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { afterEach, describe, expect, it } from 'vitest';

import { LocaleFormattingService } from '../../../core/i18n/locale-formatting.service';
import { AuditEventDetailDialogComponent } from './audit-event-detail-dialog.component';

function createSut(event: AuditEventDto | null) {
  TestBed.configureTestingModule({
    imports: [
      AuditEventDetailDialogComponent,
      TranslocoTestingModule.forRoot({
        langs: { 'en-IN': {} },
        translocoConfig: { availableLangs: ['en-IN'], defaultLang: 'en-IN' },
      }),
    ],
    providers: [
      {
        provide: LocaleFormattingService,
        useValue: { formatInstant: (value: string) => value },
      },
    ],
  });

  const fixture = TestBed.createComponent(AuditEventDetailDialogComponent);
  fixture.componentRef.setInput('event', event);
  fixture.componentRef.setInput('actorNameMap', new Map([['u-1', 'Asha Rao']]));
  fixture.detectChanges();
  return fixture;
}

function readDialogText(): string {
  return document.querySelector('.audit-detail')?.textContent ?? '';
}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('AuditEventDetailDialogComponent', () => {
  afterEach(() => {
    TestBed.resetTestingModule();
  });

  it('translates action, change fields, boolean/enum change values, and redacted fields', () => {
    const fixture = createSut({
      v: 1,
      id: 'evt-bank',
      shopId: 'shop-1',
      occurredAt: '2026-12-08T11:32:40Z',
      actor: { kind: 'User', userId: 'u-1', role: 'Owner', deviceId: null },
      action: 'BankAccount.Created',
      category: 'Settings',
      entity: { type: 'BankAccount', id: 'acct-1' },
      traceId: 'trace-1',
      changes: [
        { field: 'BankName', from: null, to: 'Sample Bank' },
        { field: 'AccountNumber', changed: true },
        { field: 'AccountType', from: null, to: 'Savings' },
        { field: 'IsActive', from: 'false', to: 'true' },
      ],
    });

    const text = readDialogText();
    expect(text).toContain('audit.detail.action');
    expect(text).toContain('audit.eventActions.BankAccount_Created');
    expect(text).not.toContain('BankAccount.Created');

    expect(text).toContain('audit.changeFields.BankName');
    expect(text).toContain('Sample Bank');
    expect(text).toContain('audit.changeFields.AccountNumber');
    expect(text).toContain('audit.detail.redactedChange');
    expect(text).toContain('audit.changeFields.AccountType');
    expect(text).toContain('audit.fieldValues.Savings');
    expect(text).toContain('audit.changeFields.IsActive');
    expect(text).toContain('audit.fieldValues.boolFalse');
    expect(text).toContain('audit.fieldValues.boolTrue');
    fixture.destroy();
  });

  it('translates summary and context keys and known enum values without mangling IDs or numbers', () => {
    const fixture = createSut({
      v: 1,
      id: 'evt-sale',
      shopId: 'shop-1',
      occurredAt: '2026-12-08T11:24:14Z',
      actor: { kind: 'User', userId: 'u-1', role: 'Owner', deviceId: null },
      action: 'Sale.Recorded',
      category: 'Fact',
      entity: { type: 'Sale', id: 'sale-1' },
      traceId: 'trace-2',
      summary: {
        documentNumber: 'SGE/2627/000020',
        creditNoteAppliedAmount: '0',
        paymentMethod: 'Cash',
        categoryId: 'cat-1',
        treatment: 'Operating',
      },
      context: {
        report: 'ProfitLoss',
        exportKind: 'AuditSearch',
        contentType: 'application/zip',
        jobId: 'job-1',
      },
    });

    const text = readDialogText();
    expect(text).toContain('audit.detailFields.creditNoteAppliedAmount');
    expect(text).toContain('audit.detailFields.categoryId');
    expect(text).toContain('audit.detailFields.paymentMethod');
    expect(text).toContain('audit.fieldValues.Cash');
    expect(text).toContain('audit.fieldValues.Operating');
    expect(text).toContain('audit.detailFields.report');
    expect(text).toContain('audit.fieldValues.ProfitLoss');
    expect(text).toContain('audit.detailFields.exportKind');
    expect(text).toContain('audit.fieldValues.AuditSearch');
    expect(text).toContain('audit.detailFields.contentType');
    expect(text).toContain('audit.detailFields.jobId');
    expect(text).toContain('SGE/2627/000020');
    expect(text).toContain('application/zip');
    fixture.destroy();
  });
});
