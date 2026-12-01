import type { IbTagTone } from '@intelibill/ui';

import type { CreditNoteListStatusFilter, CreditNoteStatus } from '../../services/sale.models';

export type CreditNoteStatusOption = {
  readonly label: string;
  readonly value: CreditNoteListStatusFilter;
};

export const CREDIT_NOTE_STATUS_OPTIONS: readonly CreditNoteStatusOption[] = [
  { label: 'sales.creditNotes.filters.all', value: 'all' },
  { label: 'sales.creditNotes.filters.active', value: 'Active' },
  { label: 'sales.creditNotes.filters.fullyRedeemed', value: 'FullyRedeemed' },
  { label: 'sales.creditNotes.filters.expired', value: 'Expired' },
  { label: 'sales.creditNotes.filters.voided', value: 'Voided' },
];

export const CREDIT_NOTE_PAGE_SIZE_OPTIONS = [
  { label: '10', value: 10 },
  { label: '20', value: 20 },
  { label: '50', value: 50 },
] as const;

export function creditNoteStatusTone(status: CreditNoteStatus): IbTagTone {
  switch (status) {
    case 'Active':
      return 'success';
    case 'FullyRedeemed':
      return 'info';
    case 'Expired':
      return 'warn';
    case 'Voided':
      return 'danger';
    default:
      return 'neutral';
  }
}

export function creditNoteStatusKey(status: CreditNoteStatus): string {
  return `sales.creditNotes.status.${status}`;
}

export function formatCreditNoteCurrency(value: number): string {
  return `₹${value.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;
}

export function formatCreditNoteDateTime(value: string | null | undefined): string {
  if (!value) {
    return '--';
  }
  return new Date(value).toLocaleString('en-IN', {
    dateStyle: 'medium',
    timeStyle: 'short',
  });
}
