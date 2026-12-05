import type { BatchFilters, InventoryBatchDto } from './inventory.models';

export interface InventoryBatchPageQuery extends Partial<BatchFilters> {
  readonly pageNumber: number;
  readonly pageSize: number;
  readonly batchId?: string;
}

export interface InventoryBatchPage {
  readonly items: readonly InventoryBatchDto[];
  readonly totalCount: number;
  readonly pageNumber: number;
  readonly pageSize: number;
}
