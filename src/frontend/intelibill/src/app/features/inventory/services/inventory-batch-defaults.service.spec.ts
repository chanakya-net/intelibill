import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { describe, expect, it, beforeEach, vi } from 'vitest';

import { InventoryBatchDefaultsService } from './inventory-batch-defaults.service';
import { InventoryService } from './inventory.service';

describe('InventoryBatchDefaultsService', () => {
  const inventoryService = {
    lookupHsn: vi.fn(),
  };

  beforeEach(() => {
    inventoryService.lookupHsn.mockReset();
    TestBed.configureTestingModule({
      providers: [
        InventoryBatchDefaultsService,
        { provide: InventoryService, useValue: inventoryService },
      ],
    });
  });

  it('generates inventory batch numbers with the shared format', () => {
    const service = TestBed.inject(InventoryBatchDefaultsService);

    const batchNumber = service.generateBatchNumber(new Date(2026, 0, 2));

    expect(batchNumber).toMatch(/^BN-20260102-[A-Z2-9]{5}$/);
  });

  it('delegates HSN lookup to the inventory service', async () => {
    inventoryService.lookupHsn.mockReturnValueOnce(of({
      suggestions: [{ hsnCode: '0401', gstRate: 18 }],
    }));
    const service = TestBed.inject(InventoryBatchDefaultsService);

    const result = await service.lookupHsn('Milk');

    expect(inventoryService.lookupHsn).toHaveBeenCalledWith('Milk');
    expect(result.suggestions).toEqual([{ hsnCode: '0401', gstRate: 18 }]);
  });

  it('returns an automatic tax rate only when every suggestion carries the same rate', () => {
    const service = TestBed.inject(InventoryBatchDefaultsService);

    expect(service.getAutoTaxRatePercent({
      suggestions: [{ hsnCode: '0401', gstRate: 18 }],
    })).toBe(18);
    expect(service.getAutoTaxRatePercent({
      suggestions: [
        { hsnCode: '85171300', gstRate: 18 },
        { hsnCode: '85171400', gstRate: 18 },
      ],
    })).toBe(18);
    expect(service.getAutoTaxRatePercent({
      suggestions: [
        { hsnCode: '10063020', gstRate: 5 },
        { hsnCode: '10063020', gstRate: 0 },
      ],
    })).toBeNull();
    expect(service.getAutoTaxRatePercent({ suggestions: [] })).toBeNull();
  });

  it('lists distinct HSN codes and distinct rates of a lookup in order', () => {
    const service = TestBed.inject(InventoryBatchDefaultsService);
    const result = {
      suggestions: [
        { hsnCode: '10063020', gstRate: 5 },
        { hsnCode: '10063020', gstRate: 0 },
        { hsnCode: '10063090', gstRate: 5 },
        { hsnCode: '7108', gstRate: 0.25 },
      ],
    };

    expect(service.hsnCodeOptions(result)).toEqual(['10063020', '10063090', '7108']);
    expect(service.taxRateOptions(result)).toEqual(['5%', '0%', '0.25%']);
    expect(service.hsnCodeOptions(null)).toEqual([]);
    expect(service.taxRateOptions(null)).toEqual([]);
  });
});
