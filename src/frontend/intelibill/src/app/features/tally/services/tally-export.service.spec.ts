import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { REQUEST_SCOPE } from '../../../core/context/scoped-request';
import { API_BASE_URL } from '../../../core/auth/auth.constants';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { TallyExportService } from './tally-export.service';

const owner = { userId: 'user-1', shopId: 'shop-1' };
const range = { from: '2026-11-01', to: '2026-11-30', scope: 'All' } as const;

function setup() {
  const release = vi.fn();
  TestBed.configureTestingModule({
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      { provide: ShopContextService, useValue: { beginMutation: () => ({ release }) } },
    ],
  });
  return { service: TestBed.inject(TallyExportService), http: TestBed.inject(HttpTestingController), release };
}

describe('TallyExportService', () => {
  afterEach(() => {
    TestBed.inject(HttpTestingController).verify();
    TestBed.resetTestingModule();
  });

  it('tracks a scoped batch and parses the downloaded ZIP name and counts', async () => {
    const { service, http, release } = setup();
    const request = { ...range, mode: 'OnlyNew' } as const;
    const response = firstValueFrom(service.createBatch(owner, request));
    const pending = http.expectOne(`${API_BASE_URL}/exports/tally/batches`);

    expect(pending.request.method).toBe('POST');
    expect(pending.request.context.get(REQUEST_SCOPE)).toEqual(owner);
    expect(pending.request.body).toEqual(request);
    const blob = new Blob(['files'], { type: 'application/zip' });
    pending.flush(blob, {
      headers: {
        'Content-Disposition': "attachment; filename=tally.zip; filename*=UTF-8''Tally%20Books.zip",
        'X-Tally-Batch-Id': 'batch-1',
        'X-Tally-Master-Count': '17',
        'X-Tally-Voucher-Count': '6',
        'X-Tally-Alter-Count': '2',
        'X-Tally-Cancel-Count': '1',
      },
    });

    await expect(response).resolves.toEqual({
      blob, fileName: 'Tally Books.zip', batchId: 'batch-1', masterCount: 17, voucherCount: 6, alterCount: 2, cancelCount: 1,
    });
    expect(release).toHaveBeenCalledOnce();
  });

  it('downloads an opening balance as of a date and uses an XML fallback name', async () => {
    const { service, http, release } = setup();
    const response = firstValueFrom(service.openingBalances(owner, '2026-10-31'));
    const pending = http.expectOne(`${API_BASE_URL}/exports/tally/opening-balances?asOf=2026-10-31`);
    expect(pending.request.method).toBe('POST');
    expect(pending.request.body).toBeNull();
    expect(pending.request.responseType).toBe('blob');
    expect(pending.request.context.get(REQUEST_SCOPE)).toEqual(owner);
    pending.flush(new Blob(['<ENVELOPE />']));

    await expect(response).resolves.toMatchObject({ fileName: 'tally-opening-balances-2026-10-31.xml' });
    expect(release).toHaveBeenCalledOnce();
  });

  it('passes the opaque cursor to history and re-downloads by batch id', async () => {
    const { service, http } = setup();
    const history = firstValueFrom(service.history(owner, 'cursor+='));
    const pending = http.expectOne((request) => request.url === `${API_BASE_URL}/exports/tally/batches`);
    expect(pending.request.params.get('cursor')).toBe('cursor+=');
    const page = { items: [], nextCursor: 'next' };
    pending.flush(page);
    await expect(history).resolves.toEqual(page);

    const file = firstValueFrom(service.batchFile(owner, 'batch-1', 'original.zip'));
    const blob = new Blob(['files'], { type: 'application/zip' });
    http.expectOne(`${API_BASE_URL}/exports/tally/batches/batch-1/file`).flush(blob);
    await expect(file).resolves.toMatchObject({ blob, fileName: 'original.zip' });
  });
});
