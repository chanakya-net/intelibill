import { OperatingAccessHintService } from '../../billing/status/operating-access-hint.service';
import { TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { provideRouter } from '@angular/router';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { EMPTY, Subject, of } from 'rxjs';
import { beforeEach, afterEach, describe, it, expect, vi } from 'vitest';
import { AuthService } from '../../../core/auth/auth.service';
import { TillSessionPageComponent } from './till-session-page.component';
import { TillService } from '../services/till.service';
import { TillContextService } from '../services/till-context.service';
import { TillDraftService } from '../services/till-draft.service';
import type { TillMovement, TillSession, TillSessionDetail } from '../services/till.models';
import { requiredValue } from '../../../../../tests/helpers/required-value';
const user = signal({
  user: { id: 'u' },
  activeShopId: 's',
  shops: [{ shopId: 's', role: 'Owner' }],
});
const restriction = signal<string | null>(null);
const cap = signal({ enabled: true, mixedTenderEnabled: false, businessDate: '2026-11-08' });
const drawer = () =>
  ({
    id: 'd',
    tillId: 't',
    cashierId: 'u',
    cashierName: 'Cashier',
    tillName: 'Front',
    businessDate: '2026-11-08',
    state: 'Open',
    version: 2,
    openingFloat: 100,
    expectedCash: 120,
    recordedTenderTotals: { Cash: 20 },
    storeCreditIssued: 0,
    storeCreditRedeemed: 0,
    receivableChange: 0,
    latePostings: [],
    close: null,
    review: null,
    awaitingReview: false,
  }) as unknown as TillSession;
function ledgerPage(id: string, page: number, pageSize: number): TillSessionDetail {
  const entry = (sequence: number): TillMovement => ({
    id: id + '-' + sequence, sequence, sourceType: 'Sale', sourceId: 'source-' + sequence, purpose: 'sale',
    occurredAt: '2026-11-08T10:00:00Z', recordedAt: '2026-11-08T10:00:00Z',
    actorUserId: 'u', operationKey: 'key-' + sequence, method: 'Cash', signedAmount: sequence,
    cashTendered: null, change: null, externalReference: null, bankAccountId: null,
    reason: null, overrideReason: null, parentSaleId: 'sale-' + sequence,
  });
  const items = Array.from({ length: 27 }, (_, i) => entry(i + 1));
  const start = (page - 1) * pageSize;
  return {
    session: { ...drawer(), id },
    movements: { page, pageSize, totalCount: 27, items: items.slice(start, start + pageSize) },
    sources: { page, pageSize, totalCount: 2, items: items.slice(0, 2).slice(start, start + pageSize) },
  };
}
// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('TillSessionPageComponent lifecycle boundary', () => {
  const api = {
    members: () => of([{ userId: 'u', firstName: 'Cashier', lastName: 'Name', status: 'Active' }]),
    tills: () => of([{ id: 't', name: 'Front' }]),
    sessions: () => of({ items: [drawer()], totalCount: 1 }),
    detail: (id: string, page: number, pageSize: number) => of(ledgerPage(id, page, pageSize)),
    execute: vi.fn(() => of(drawer())),
  };
  beforeEach(() => {
    user.set({ user: { id: 'u' }, activeShopId: 's', shops: [{ shopId: 's', role: 'Owner' }] });
    cap.set({ enabled: true, mixedTenderEnabled: false, businessDate: '2026-11-08' });
    api.execute.mockClear();
    restriction.set(null);
    TestBed.configureTestingModule({
      imports: [
        TillSessionPageComponent,
        TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true }),
      ],
      providers: [
        provideRouter([]),
        {
          provide: OperatingAccessHintService,
          useValue: {
            blockingMessage: restriction,
            checking: () => false,
            scope: () => null,
            refresh: async () => true,
            reportRefusal: () => undefined
          }
        },
        { provide: AuthService, useValue: { session: user } },
        { provide: TillService, useValue: api },
        {
          provide: TillContextService,
          useValue: {
            owner: () => ({ userId: 'u', shopId: 's' }),
            capability: cap,
            enabled: () => cap().enabled,
            error: () => false,
            sessions: () => [],
            refresh: async () => undefined,
          },
        },
        { provide: TillDraftService, useValue: { list: async () => [], watch: () => EMPTY } },
      ],
    });
  });
  afterEach(() => {
    vi.restoreAllMocks();
    TestBed.resetTestingModule();
  });
  async function setup() {
    const fixture = TestBed.createComponent(TillSessionPageComponent);
    fixture.detectChanges();
    await vi.waitFor(() => expect(fixture.componentInstance.busy()).toBe(false));
    const page = fixture.componentInstance;
    page.detail.set({
      session: drawer(),
      movements: { items: [], page: 1, pageSize: 20, totalCount: 0 },
      sources: { items: [], page: 1, pageSize: 20, totalCount: 0 },
    });
    return { page, fixture };
  }
  it('shows a skeleton until the initial till data has loaded', async () => {
    let finishRefresh: () => void = () => undefined;
    const context = TestBed.inject(TillContextService);
    vi.spyOn(context, 'refresh').mockReturnValue(new Promise<void>(resolve => {
      finishRefresh = resolve;
    }));
    const fixture = TestBed.createComponent(TillSessionPageComponent);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('app-page-skeleton')).not.toBeNull();
    expect(fixture.nativeElement.querySelector('app-till-session-history')).toBeNull();
    finishRefresh();
    await vi.waitFor(() => expect(fixture.componentInstance.busy()).toBe(false));
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('app-page-skeleton')).toBeNull();
    expect(fixture.nativeElement.querySelector('app-till-session-history')).not.toBeNull();
  });
  it('keeps the workbench and entered values during a later refresh', async () => {
    const { page, fixture } = await setup();
    page.reason = 'Count in progress';
    let finishRefresh: () => void = () => undefined;
    vi.spyOn(TestBed.inject(TillContextService), 'refresh')
      .mockReturnValue(new Promise<void>(resolve => {
        finishRefresh = resolve;
      }));
    const pending = page.reload();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('app-page-skeleton')).toBeNull();
    expect(fixture.nativeElement.querySelector('app-till-session-history')).not.toBeNull();
    expect(page.reason).toBe('Count in progress');
    finishRefresh();
    await pending;
  });
  it('replaces the session workbench with a single empty state when history is empty', async () => {
    const { page, fixture } = await setup();
    const element = fixture.nativeElement as HTMLElement;
    vi.spyOn(api, 'sessions').mockReturnValue(of({ items: [], totalCount: 0 }));
    await page.reload();
    fixture.detectChanges();

    expect(element.querySelector('ib-empty-state')).not.toBeNull();
    expect(element.querySelector('app-till-session-history')).toBeNull();
    expect(element.querySelector('.tills-inspector')).toBeNull();
    expect(element.querySelector('.tills-refresh')).not.toBeNull();
  });

  it.each([[20, false], [21, true]])('shows history pagination for %i sessions only when needed', async (total, visible) => {
    const { page, fixture } = await setup();
    const element = fixture.nativeElement as HTMLElement;
    vi.spyOn(api, 'sessions').mockReturnValue(of({ items: [drawer()], totalCount: total }));
    await page.reload();
    fixture.detectChanges();

    expect(!!element.querySelector('app-till-session-history ib-pagination')).toBe(visible);
  });

  it('replaces ledger rows, ranges and links using the selected collection and the actual server page', async () => {
    const { page, fixture } = await setup();
    await page.inspect('d');
    fixture.detectChanges();
    const ledger = fixture.nativeElement.querySelector('app-till-session-ledger') as HTMLElement;
    const readLinks = () => Array.from(ledger.querySelectorAll('a'), link => link.getAttribute('href'));
    const buttons = () => Array.from(ledger.querySelectorAll<HTMLButtonElement>('ib-pagination button'));
    expect(readLinks()).toEqual(Array.from({ length: 5 }, (_, i) => '/sales/sale-' + (i + 1) + '/print'));
    buttons()[1].click();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(readLinks()[0]).toBe('/sales/sale-6/print');
    expect(readLinks()).not.toContain('/sales/sale-1/print');
    await page.ledger.changePage(6);
    fixture.detectChanges();
    expect(readLinks()).toEqual(['/sales/sale-26/print', '/sales/sale-27/print']);
    expect(buttons()[1].disabled).toBe(true);
    ledger.querySelectorAll<HTMLButtonElement>('.ib-seg-filter button')[1].click();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(readLinks()).toEqual(['/sales/sale-1/print', '/sales/sale-2/print']);
    expect(buttons().every(button => button.disabled)).toBe(true);
    expect(page.page()).toBe(1);
  });

  it('keeps the first visible entry on resize and discards a late page from the previous session', async () => {
    const { page } = await setup();
    await page.inspect('d');
    await page.ledger.changePage(3);
    await page.ledger.resize(2);
    expect(page.detail()?.movements.items[0].sequence).toBe(11);
    const oldPage = new Subject<TillSessionDetail>();
    vi.spyOn(api, 'detail').mockReturnValueOnce(oldPage);
    const pending = page.ledger.changePage(7);
    await page.inspect('other');
    oldPage.next(ledgerPage('d', 7, 2));
    await pending;
    expect(page.detail()?.session.id).toBe('other');
    expect(page.detail()?.movements.page).toBe(1);
    expect(page.ledger.tab()).toBe('movements');
  });

  it('clears a withdrawn session, pending selection and editable drawer values when the history is empty', async () => {
    const { page } = await setup();
    page.amount = 300;
    page.reason = 'Drawer cash';
    page.countedCash = 200;
    page.overrideReason = 'Witnessed transfer';
    page.finalizeOverdue = true;
    page.showDetails.set(true);
    vi.spyOn(api, 'sessions').mockReturnValue(of({ items: [], totalCount: 0 }));
    await page.reload();
    expect(page.detail()).toBeNull();
    expect(page.ledger.selectedId()).toBe('');
    expect(page.amount).toBe(0);
    expect(page.countedCash).toBeNull();
    expect(page.overrideReason).toBe('');
    expect(page.reason).toBe('');
    expect(page.finalizeOverdue).toBe(false);
    expect(page.showDetails()).toBe(false);
  });

  it('reloads the last valid ledger page when the server reports fewer rows', async () => {
    const { page } = await setup();
    await page.inspect('d');
    await page.ledger.changePage(6);
    const detail = vi.spyOn(api, 'detail').mockImplementation((id, current, size) => {
      const response = ledgerPage(id, current, size);
      response.movements.totalCount = 8;
      response.movements.items = response.movements.items.filter(item => item.sequence <= 8);
      return of(response);
    });
    await page.ledger.refresh();
    expect(detail).toHaveBeenLastCalledWith('d', 2, 5);
    expect(page.detail()?.movements.items.map(item => item.sequence)).toEqual([6, 7, 8]);
  });

  it('blocks new openings after restriction while preserving counted close', async () => {
    const { page } = await setup();
    restriction.set('billing.status.tradingAuthority.expired');
    page.tillId = 't';
    page.cashierId = 'u';
    page.openingFloat = 0;
    page.open();
    expect(api.execute).not.toHaveBeenCalled();
    page.countedCash = 120;
    page.close();
    expect(api.execute).toHaveBeenCalledWith(expect.anything(), 'close', 'd', 'close', expect.anything(), expect.anything());
  });
  it('requires an entered opening/count while allowing explicit zero', async () => {
    const { page } = await setup();
    expect(page.openingFloat).toBeNull();
    expect(page.countedCash).toBeNull();
    page.tillId = 't';
    page.cashierId = 'u';
    page.open();
    expect(api.execute).not.toHaveBeenCalled();
    page.openingFloat = 0;
    page.open();
    expect(api.execute).toHaveBeenCalledWith(
      expect.anything(),
      'open',
      't',
      expect.anything(),
      expect.objectContaining({ openingFloat: 0 }),
      expect.anything(),
    );
  });
  it('blocks a nonzero variance without a reason', async () => {
    const { page } = await setup();
    page.countedCash = 0;
    page.close();
    expect(api.execute).not.toHaveBeenCalled();
    expect(page.error()).toBe('tills.varianceReason');
    page.reason = 'Count checked';
    page.close();
    expect(api.execute).toHaveBeenCalledWith(
      expect.anything(),
      'close',
      'd',
      'close',
      expect.objectContaining({ countedCash: 0, reason: 'Count checked', expectedVersion: 2 }),
      expect.anything(),
    );
  });
  it('cannot open or close while offline', async () => {
    const { page } = await setup();
    vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false);
    page.tillId = 't';
    page.cashierId = 'u';
    page.openingFloat = 0;
    page.open();
    page.countedCash = 120;
    page.close();
    expect(api.execute).not.toHaveBeenCalled();
  });
  it('requires manager overdue finalization and its reason even when variance is zero', async () => {
    const { page } = await setup();
    page.detail.update((d) => ({ ...requiredValue(d), session: { ...requiredValue(d).session, businessDate: '2026-11-07' } }));
    page.countedCash = 120;
    page.close();
    expect(api.execute).not.toHaveBeenCalled();
    page.finalizeOverdue = true;
    page.reason = 'Late count witnessed';
    page.close();
    expect(api.execute).toHaveBeenCalledWith(
      expect.anything(),
      'close',
      'd',
      'close',
      expect.objectContaining({ finalizeOverdue: true, reason: 'Late count witnessed' }),
      expect.anything(),
    );
  });
  it('preserves Staff restrictions on catalog and overdue review', async () => {
    const { page } = await setup();
    user.set({ user: { id: 'u' }, activeShopId: 's', shops: [{ shopId: 's', role: 'Staff' }] });
    page.name = 'Back';
    page.create();
    page.reason = 'Reviewed';
    page.review();
    expect(api.execute).not.toHaveBeenCalled();
  });
  it('does not invent overdue status when the business-date capability is unknown', async () => {
    const { page } = await setup();
    // eslint-disable-next-line @typescript-eslint/no-non-null-assertion -- Exercise loss of the active till capability.
    cap.set(null!);
    expect(page.overdue(drawer())).toBe(false);
  });
});
