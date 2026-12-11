import { ShopGstCatalogueContextService } from '../../../shared/gst/shop-gst-catalogue-context.service';
import { TestBed } from '@angular/core/testing';
import type { Observable } from 'rxjs';
import { Subject, of, throwError } from 'rxjs';
import { vi } from 'vitest';

import { HsnSuggestionLookupService } from './hsn-suggestion-lookup.service';
import type { HsnLookupResult } from './inventory.models';
import { InventoryService } from './inventory.service';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('HsnSuggestionLookupService', () => {
  const profile = {};
  const lookupHsn = vi.fn<(productName: string) => Observable<HsnLookupResult>>();

  function setup(): HsnSuggestionLookupService {
    TestBed.configureTestingModule({
      providers: [
        HsnSuggestionLookupService,
        { provide: ShopGstCatalogueContextService, useValue: { salesHsnLookupContext: () => profile } },
        { provide: InventoryService, useValue: { lookupHsn } },
      ],
    });
    return TestBed.inject(HsnSuggestionLookupService);
  }

  beforeEach(() => {
    lookupHsn.mockReset();
  });

  afterEach(() => {
    TestBed.resetTestingModule();
  });

  it('returns the only pair and offers no choices when there is exactly one result', async () => {
    lookupHsn.mockReturnValue(of({ suggestions: [{ hsnCode: '84713010', gstRate: 18 }] }));
    const service = setup();

    const only = await service.lookup('  Laptop ');

    expect(lookupHsn).toHaveBeenCalledWith('Laptop');
    expect(only).toEqual({ hsnCode: '84713010', gstRate: 18 });
    expect(service.choices()).toEqual([]);
  });

  it('offers every pair in order and returns nothing when there are several results', async () => {
    const suggestions = [
      { hsnCode: '10063020', gstRate: 5 },
      { hsnCode: '10063020', gstRate: 0 },
    ];
    lookupHsn.mockReturnValue(of({ suggestions }));
    const service = setup();

    const only = await service.lookup('Basmati rice');

    expect(only).toBeNull();
    expect(service.choices()).toEqual(suggestions);
  });

  it('returns nothing and offers no choices when there is no result', async () => {
    lookupHsn.mockReturnValue(of({ suggestions: [] }));
    const service = setup();

    expect(await service.lookup('haircut')).toBeNull();
    expect(service.choices()).toEqual([]);
  });

  it('does not look up a name shorter than three characters', async () => {
    const service = setup();

    expect(await service.lookup(' ab ')).toBeNull();
    expect(lookupHsn).not.toHaveBeenCalled();
  });

  it('does not repeat the lookup while the name is unchanged, so the popup does not reopen', async () => {
    lookupHsn.mockReturnValue(
      of({
        suggestions: [
          { hsnCode: '96081019', gstRate: 18 },
          { hsnCode: '96083011', gstRate: 18 },
        ],
      }),
    );
    const service = setup();

    await service.lookup('Pen');
    const choices = service.choices();
    await service.lookup('Pen ');

    expect(lookupHsn).toHaveBeenCalledTimes(1);
    expect(service.choices()).toBe(choices);
  });

  it('looks up again after the name changes', async () => {
    lookupHsn.mockReturnValue(of({ suggestions: [] }));
    const service = setup();

    await service.lookup('Pen');
    await service.lookup('Pencil');

    expect(lookupHsn).toHaveBeenCalledTimes(2);
  });

  it('retries the same name after a failed lookup', async () => {
    lookupHsn.mockReturnValueOnce(throwError(() => new Error('offline')));
    lookupHsn.mockReturnValueOnce(of({ suggestions: [{ hsnCode: '0902', gstRate: 5 }] }));
    const service = setup();

    expect(await service.lookup('Tea')).toBeNull();
    expect(await service.lookup('Tea')).toEqual({ hsnCode: '0902', gstRate: 5 });
  });

  it('ignores an answer that arrives after the name has changed', async () => {
    const slow = new Subject<HsnLookupResult>();
    lookupHsn.mockReturnValueOnce(slow);
    lookupHsn.mockReturnValueOnce(of({ suggestions: [] }));
    const service = setup();

    const first = service.lookup('Pen');
    await service.lookup('Pencil');
    slow.next({ suggestions: [{ hsnCode: '96081019', gstRate: 18 }] });
    slow.complete();

    expect(await first).toBeNull();
    expect(service.choices()).toEqual([]);
  });

  it('reports loading only while a lookup is in flight', async () => {
    const pending = new Subject<HsnLookupResult>();
    lookupHsn.mockReturnValue(pending);
    const service = setup();

    const lookup = service.lookup('Laptop');
    expect(service.loading()).toBe(true);

    pending.next({ suggestions: [] });
    pending.complete();
    await lookup;

    expect(service.loading()).toBe(false);
  });
});
