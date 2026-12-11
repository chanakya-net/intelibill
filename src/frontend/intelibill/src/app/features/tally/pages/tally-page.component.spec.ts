import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting, type TestRequest } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed, type ComponentFixture } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { EMPTY, Subject, of } from 'rxjs';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { API_BASE_URL } from '../../../core/auth/auth.constants';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { ShopPermissionsService } from '../../../core/layout/shop-permissions.service';
import { ExportJobsNotificationSource } from '../../../core/notifications/export-jobs-notification.source';
import {
  ShopUpdatesSignalRService,
  type ShopUpdatePayload,
} from '../../../core/services/shop-updates-signalr.service';
import { BlobDownloadService } from '../../../shared/utils/blob-download.service';
import type { TallyBatch, TallyProfile } from '../models/tally.models';
import { TallyPageComponent } from './tally-page.component';

const profile: TallyProfile = {
  companyName: 'Green Mart',
  invoiceMode: 'AccountsOnly',
  walkInHandling: 'CashLedger',
  salesLedgerMode: 'Single',
  defaultGodownName: 'Main Location',
  voucherTypeNames: {},
  version: 3,
  mappings: [],
};

const batch: TallyBatch = {
  id: 'batch-1',
  from: '2026-11-01',
  to: '2026-11-30',
  requestedAt: '2026-12-01T12:00:00Z',
  scope: 'All',
  mode: 'OnlyNew',
  fileName: 'original.zip',
  canDownload: true,
  masterCount: 8,
  voucherCount: 12,
  alterCount: 1,
  cancelCount: 0,
};

async function setup(isOwner = true) {
  const language = JSON.parse(readFileSync(resolve('public/assets/i18n/en-IN.json'), 'utf8'));
  const context = {
    scope: signal({ shopId: 'shop-1', userId: 'user-1', epoch: 1 }),
    dataRestricted: signal(false),
    beginMutation: () => ({ release: vi.fn() }),
  };
  const download = vi.fn();
  const enqueue = vi.fn(() => of({ id: 'job-tally-1', state: 'Queued' }));
  const exportJobCompleted$ = new Subject<ShopUpdatePayload>();
  TestBed.configureTestingModule({
    imports: [
      TallyPageComponent,
      TranslocoTestingModule.forRoot({
        langs: { 'en-IN': language },
        translocoConfig: { defaultLang: 'en-IN', availableLangs: ['en-IN'] },
        preloadLangs: true,
      }),
    ],
    providers: [
      provideRouter([]),
      provideHttpClient(),
      provideHttpClientTesting(),
      { provide: ShopContextService, useValue: context },
      { provide: ShopPermissionsService, useValue: { isOwnerOfActiveShop: () => isOwner } },
      { provide: ExportJobsNotificationSource, useValue: { enqueue } },
      {
        provide: ShopUpdatesSignalRService,
        useValue: { exportJobCompleted$: exportJobCompleted$.asObservable(), reconnected$: EMPTY },
      },
      { provide: BlobDownloadService, useValue: { download } },
    ],
  });

  const fixture = TestBed.createComponent(TallyPageComponent);
  const http = TestBed.inject(HttpTestingController);
  fixture.detectChanges();
  http.expectOne(`${API_BASE_URL}/shops/shop-1/tally-profile`).flush(profile);
  await settle(fixture);
  const page = fixture.nativeElement as HTMLElement;
  return { fixture, page, http, download, enqueue, exportJobCompleted$, context };
}

async function settle(fixture: ComponentFixture<TallyPageComponent>) {
  fixture.detectChanges();
  await fixture.whenStable();
  fixture.detectChanges();
}

function click(parent: ParentNode, text: string): void {
  const button = [...parent.querySelectorAll<HTMLButtonElement>('button')].find(node => node.textContent?.trim() === text);
  if (!button) throw new Error(`Could not find button: ${text}`);
  button.click();
}

function field(parent: ParentNode, name: string, value: string): void {
  const input = parent.querySelector<HTMLInputElement>(`input[name="${name}"]`);
  if (!input) throw new Error(`Could not find input: ${name}`);
  input.value = value;
  input.dispatchEvent(new Event('input'));
}

function assertNoRequests(http: HttpTestingController, url: string) {
  http.expectNone(request => request.url === url && request.method !== 'GET');
}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('Tally workspace', () => {
  afterEach(() => {
    TestBed.inject(HttpTestingController).verify({ ignoreCancelled: true });
    TestBed.resetTestingModule();
  });

  it('switches tabs, pages tracked history, and downloads the original file', async () => {
    const { fixture, page, http, download } = await setup();
    expect(page.textContent).toContain('Export a date range');
    click(page, 'History');
    fixture.detectChanges();
    http.expectOne(`${API_BASE_URL}/exports/tally/batches?pageSize=20`).flush({ items: [batch], nextCursor: 'next' });
    await settle(fixture);

    expect(page.textContent).toContain('Export history');
    click(page, 'Download again');
    const file = new Blob(['content'], { type: 'application/zip' });
    http.expectOne(`${API_BASE_URL}/exports/tally/batches/batch-1/file`).flush(file);
    await settle(fixture);
    expect(download).toHaveBeenCalledWith(file, 'original.zip');

    click(page, 'Next page');
    fixture.detectChanges();
    const request = http.expectOne(candidate => candidate.params.get('cursor') === 'next');
    request.flush({ items: [{ ...batch, canDownload: false }], nextCursor: null });
    await settle(fixture);
    expect(page.textContent).toContain('File expired');
    await expectPreviousPage(fixture, page, http);
  });

  it('validates the date range and enqueues a tracked TallyBatch job by default', async () => {
    const { fixture, page, enqueue } = await setup();
    field(page, 'tallyFrom', '2026-12-01');
    field(page, 'tallyTo', '2026-11-01');
    await settle(fixture);
    expect(page.textContent).toContain('The end date must be on or after the start date.');
    click(page, 'Download tracked export');
    expect(enqueue).not.toHaveBeenCalled();

    field(page, 'tallyFrom', '2026-10-31');
    await settle(fixture);
    click(page, 'Download tracked export');
    await settle(fixture);
    expect(enqueue).toHaveBeenCalledWith(
      {
        operationKey: expect.any(String),
        kind: 'TallyBatch',
        parameters: { from: '2026-10-31', to: '2026-11-01', scope: 'All', mode: 'OnlyNew' },
      },
      { shopId: 'shop-1', userId: 'user-1', epoch: 1 },
    );
  });

  it('reloads batch history when ExportJobCompleted arrives on SignalR', async () => {
    const { fixture, page, http, exportJobCompleted$ } = await setup();
    click(page, 'History');
    fixture.detectChanges();
    http.expectOne(`${API_BASE_URL}/exports/tally/batches?pageSize=20`).flush({ items: [], nextCursor: null });
    await settle(fixture);

    exportJobCompleted$.next({
      eventType: 'ExportJobCompleted',
      shopId: 'shop-1',
      changedIds: ['job-tally-1'],
      occurredOn: '2026-12-08T10:00:00Z',
    });
    fixture.detectChanges();
    http.expectOne(`${API_BASE_URL}/exports/tally/batches?pageSize=20`).flush({ items: [batch], nextCursor: null });
    await settle(fixture);
    expect(page.textContent).toContain('Download again');
  });

  it('lets owners update a valid profile and maps a bank using its account ID', async () => {
    const { fixture, page, http } = await setup();
    click(page, 'Settings');
    fixture.detectChanges();
    settleMappingSources(http);
    await settle(fixture);

    field(page, 'tallyCompany', '');
    await settle(fixture);
    click(page, 'Save profile');
    assertNoRequests(http, `${API_BASE_URL}/shops/shop-1/tally-profile`);

    field(page, 'tallyCompany', '  My Company  ');
    await settle(fixture);
    click(page, 'Save profile');
    const put = http.expectOne(`${API_BASE_URL}/shops/shop-1/tally-profile`);
    expect(put.request.body).toMatchObject({ companyName: 'My Company', version: 3 });
    put.flush({ ...profile, companyName: 'My Company', version: 4 });
    await settle(fixture);

    const bank = [...page.querySelectorAll('tr')].find(row => row.textContent?.includes('Example Bank 4471'));
    if (!bank) throw new Error('Expected a generated bank row');
    expect(bank.textContent).toContain('Default');
    expect(bank.textContent).not.toContain('11112222');
    click(bank, 'Customise');
    await settle(fixture);
    const ledger = bank.querySelector<HTMLInputElement>('input[aria-label="Ledger name"]');
    if (!ledger) throw new Error('Expected an editable bank ledger name');
    ledger.value = 'Settlement account';
    ledger.dispatchEvent(new Event('input'));
    await settle(fixture);
    click(page, 'Save mappings');
    expectMapping(http.expectOne(`${API_BASE_URL}/shops/shop-1/tally-profile/ledger-mappings`));
    await settle(fixture);
    expect(page.textContent).toContain('Ledger mappings saved.');
  });

  it('allows a manager to read the profile and browse defaults without controls to save', async () => {
    const { fixture, page, http } = await setup(false);
    click(page, 'Settings');
    fixture.detectChanges();
    settleMappingSources(http);
    await settle(fixture);

    const company = page.querySelector<HTMLInputElement>('[name=tallyCompany]');
    expect(company?.value).toBe('Green Mart');
    expect(company?.matches(':disabled')).toBe(true);
    expect(page.textContent).toContain('The shop owner can edit Tally settings.');
    expect(page.textContent).not.toMatch(/Save profile|Save mappings/);
  });

  it('discards outstanding history requests when the shop scope changes', async () => {
    const { fixture, page, http, context } = await setup();
    click(page, 'History');
    fixture.detectChanges();
    const oldHistory = http.expectOne(`${API_BASE_URL}/exports/tally/batches?pageSize=20`);

    context.scope.set({ shopId: 'shop-2', userId: 'user-1', epoch: 2 });
    fixture.detectChanges();
    http.expectOne(`${API_BASE_URL}/shops/shop-2/tally-profile`).flush({ ...profile, companyName: 'New Shop' });
    await settle(fixture);

    expect(oldHistory.cancelled).toBe(true);
    expect(page.textContent).toContain('Export a date range');
    expect(page.textContent).not.toContain('Export history');
  });
});

function settleMappingSources(http: HttpTestingController): void {
  http.expectOne(`${API_BASE_URL}/bank-accounts`).flush([{ id: 'bank-id', bankName: 'Example Bank', accountNumber: '111122224471' }]);
  http.expectOne(`${API_BASE_URL}/expenses/categories`).flush([{ id: 'category-id', name: 'Office supplies' }]);
}

function expectMapping(request: TestRequest): void {
  const mappings = [{ role: 'Bank', qualifier: 'bank-id', ledgerName: 'Settlement account', parentGroup: 'Bank Accounts' }];
  expect(request.request.body).toEqual({ version: 4, mappings });
  request.flush({ ...profile, version: 5, mappings });
}

async function expectPreviousPage(
  fixture: ComponentFixture<TallyPageComponent>,
  page: HTMLElement,
  http: HttpTestingController,
): Promise<void> {
  click(page, 'Previous page');
  fixture.detectChanges();
  http.expectOne(`${API_BASE_URL}/exports/tally/batches?pageSize=20`).flush({ items: [batch], nextCursor: 'next' });
  await settle(fixture);
  expect(page.textContent).toContain('Download again');
}
