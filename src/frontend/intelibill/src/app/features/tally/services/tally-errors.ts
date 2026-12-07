import { HttpErrorResponse } from '@angular/common/http';

export const TALLY_ERROR_KEYS: Readonly<Record<string, string>> = {
  'TallyExport.ProfileMissing': 'tally.errors.profileMissing',
  'TallyExport.ProfileInvalid': 'tally.errors.profileInvalid',
  'TallyExport.SelectionInvalid': 'tally.errors.selectionInvalid',
  'TallyExport.CompanyNameInvalid': 'apiErrors.tallyCompanyNameInvalid',
  'TallyExport.LedgerNameInvalid': 'tally.errors.ledgerNameInvalid',
  'TallyExport.LedgerNameDuplicate': 'tally.errors.ledgerNameDuplicate',
  'TallyExport.MappingRoleInvalid': 'tally.errors.mappingRoleInvalid',
  'TallyExport.TenderLedgerUnknown': 'tally.errors.tenderLedgerUnknown',
  'TallyExport.ConcurrentExport': 'tally.errors.concurrentExport',
  'TallyExport.BatchNotFound': 'tally.errors.batchNotFound',
  'TallyExport.BatchContentExpired': 'tally.errors.batchContentExpired',
  'TallyExport.ItemModeUnbilledStock': 'tally.errors.itemModeUnbilledStock',
  'TallyExport.ProfileVersionConflict': 'apiErrors.tallyVersionConflict',
  'TallyExport.AllocationSplitImpossible': 'tally.errors.allocationSplitImpossible',
  'Export.InvalidDateRange': 'tally.errors.selectionInvalid',
  'Export.VoucherInvalid': 'tally.errors.voucherInvalid',
  'Export.VoucherUnbalanced': 'tally.errors.voucherInvalid',
};

export async function readTallyProblem(problem: unknown): Promise<unknown> {
  if (!(problem instanceof HttpErrorResponse) || !(problem.error instanceof Blob)) return problem;
  if (typeof problem.error.text !== 'function') return problem;
  try {
    const error: unknown = JSON.parse(await problem.error.text());
    return { error, status: problem.status };
  } catch {
    return problem;
  }
}
