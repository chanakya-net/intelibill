/** GSTR-3B refusals with a worksheet-specific message; other codes fall back to the shared catalogue. */
export const GSTR3B_ERROR_KEYS: Readonly<Record<string, string>> = {
  'Gstr3b.ShopNotRegular': 'gstReturns.overview.notApplicableDescription',
  'GstReturn.NotApplicable': 'gstReturns.overview.notApplicableDescription',
  'Gstr3b.AdjustmentAlreadyReversed': 'gstReturns.gstr3b.errors.alreadyReversed',
  'GstReturn.AlreadyFiled': 'gstReturns.gstr3b.errors.alreadyFiled',
  'Gstr3b.ExportFiledUnavailable': 'gstReturns.gstr3b.errors.filedUnavailable',
  'Gstr3b.PeriodInvalid': 'gstReturns.gstr3b.errors.periodInvalid',
  'Gstr3b.PeriodNotForFrequency': 'gstReturns.gstr3b.errors.periodNotForFrequency',
  'Gstr3b.AdjustmentNotFound': 'gstReturns.gstr3b.errors.adjustmentNotFound',
  'Gstr3b.RcmOffsetSourceUnavailable': 'gstReturns.gstr3b.errors.rcmOffsetSourceUnavailable',
  'Gstr3b.RcmOffsetExceedsEligible': 'gstReturns.gstr3b.errors.rcmOffsetExceedsEligible',
  'Gstr3b.ExportViewInvalid': 'gstReturns.gstr3b.errors.exportViewInvalid',
};
