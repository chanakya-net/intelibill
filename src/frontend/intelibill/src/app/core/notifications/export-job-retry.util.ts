import type {
  CreateExportJobRequest,
  ExportJobDto,
  ExportJobParametersMap,
} from '@intelibill/api';

export function createExportOperationKey(): string {
  return (
    globalThis.crypto?.randomUUID?.() ??
    `exp-${Date.now()}-${Math.random().toString(36).slice(2)}`
  );
}

export function buildRetryRequest(job: ExportJobDto): CreateExportJobRequest | null {
  if (job.state !== 'Failed' || !job.parameters || typeof job.parameters !== 'object') {
    return null;
  }

  const operationKey = createExportOperationKey();
  const params = job.parameters;

  switch (job.kind) {
    case 'Sales':
      return {
        operationKey,
        kind: 'Sales',
        parameters: params as unknown as ExportJobParametersMap['Sales'],
      };
    case 'ProfitLoss':
      return {
        operationKey,
        kind: 'ProfitLoss',
        parameters: params as unknown as ExportJobParametersMap['ProfitLoss'],
      };
    case 'Tally':
      return {
        operationKey,
        kind: 'Tally',
        parameters: params as unknown as ExportJobParametersMap['Tally'],
      };
    case 'TallyBatch':
      return {
        operationKey,
        kind: 'TallyBatch',
        parameters: params as unknown as ExportJobParametersMap['TallyBatch'],
      };
    case 'TallyOpeningBalances':
      return {
        operationKey,
        kind: 'TallyOpeningBalances',
        parameters: params as unknown as ExportJobParametersMap['TallyOpeningBalances'],
      };
    case 'Gstr1':
      return {
        operationKey,
        kind: 'Gstr1',
        parameters: params as unknown as ExportJobParametersMap['Gstr1'],
      };
    case 'Gstr2b':
      return {
        operationKey,
        kind: 'Gstr2b',
        parameters: params as unknown as ExportJobParametersMap['Gstr2b'],
      };
    case 'Gstr3b':
      return {
        operationKey,
        kind: 'Gstr3b',
        parameters: params as unknown as ExportJobParametersMap['Gstr3b'],
      };
    case 'AuditSearch':
      return {
        operationKey,
        kind: 'AuditSearch',
        parameters: params as unknown as ExportJobParametersMap['AuditSearch'],
      };
    default:
      return null;
  }
}
