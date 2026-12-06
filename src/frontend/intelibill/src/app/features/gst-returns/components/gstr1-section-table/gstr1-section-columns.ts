import type { IbTableColumn } from '@intelibill/ui';

import type {
  Gstr1B2bRowDto,
  Gstr1B2clRowDto,
  Gstr1B2csRowDto,
  Gstr1CdnrRowDto,
  Gstr1CdnurRowDto,
  Gstr1DocsRowDto,
  Gstr1ExempRowDto,
  Gstr1HsnRowDto,
  Gstr1SectionId,
} from '../../services/gst-returns.models';

export type Gstr1TableRow =
  | Gstr1B2bRowDto
  | Gstr1B2clRowDto
  | Gstr1B2csRowDto
  | Gstr1CdnrRowDto
  | Gstr1CdnurRowDto
  | Gstr1ExempRowDto
  | Gstr1HsnRowDto
  | Gstr1DocsRowDto;

export interface Gstr1ColumnFormatters {
  readonly t: (key: string) => string;
  readonly money: (value: number) => string;
  readonly date: (value: string) => string;
  readonly rate: (value: number) => string;
  readonly number: (value: number) => string;
}

function buildB2bColumns(fmt: Gstr1ColumnFormatters): readonly IbTableColumn<Gstr1B2bRowDto>[] {
  return [
    { id: 'recipientGstin', header: fmt.t('gstReturns.gstr1.columns.recipientGstin'), cell: (r) => r.recipientGstin },
    { id: 'invoiceNumber', header: fmt.t('gstReturns.gstr1.columns.invoiceNumber'), cell: (r) => r.invoiceNumber },
    { id: 'invoiceDate', header: fmt.t('gstReturns.gstr1.columns.invoiceDate'), cell: (r) => fmt.date(r.invoiceDate) },
    { id: 'placeOfSupply', header: fmt.t('gstReturns.gstr1.columns.placeOfSupply'), cell: (r) => r.placeOfSupply },
    { id: 'invoiceValue', header: fmt.t('gstReturns.gstr1.columns.invoiceValue'), align: 'right', cell: (r) => fmt.money(r.invoiceValue) },
    { id: 'rate', header: fmt.t('gstReturns.gstr1.columns.rate'), align: 'right', cell: (r) => fmt.rate(r.rate) },
    { id: 'taxableValue', header: fmt.t('gstReturns.gstr1.columns.taxableValue'), align: 'right', cell: (r) => fmt.money(r.taxableValue) },
    { id: 'igst', header: fmt.t('gstReturns.gstr1.columns.igst'), align: 'right', cell: (r) => fmt.money(r.igst) },
    { id: 'cgst', header: fmt.t('gstReturns.gstr1.columns.cgst'), align: 'right', cell: (r) => fmt.money(r.cgst) },
    { id: 'sgstUtgst', header: fmt.t('gstReturns.gstr1.columns.sgstUtgst'), align: 'right', cell: (r) => fmt.money(r.sgstUtgst) },
    { id: 'cess', header: fmt.t('gstReturns.gstr1.columns.cess'), align: 'right', cell: (r) => fmt.money(r.cess) },
  ];
}

function buildB2clColumns(fmt: Gstr1ColumnFormatters): readonly IbTableColumn<Gstr1B2clRowDto>[] {
  return [
    { id: 'invoiceNumber', header: fmt.t('gstReturns.gstr1.columns.invoiceNumber'), cell: (r) => r.invoiceNumber },
    { id: 'invoiceDate', header: fmt.t('gstReturns.gstr1.columns.invoiceDate'), cell: (r) => fmt.date(r.invoiceDate) },
    { id: 'placeOfSupply', header: fmt.t('gstReturns.gstr1.columns.placeOfSupply'), cell: (r) => r.placeOfSupply },
    { id: 'invoiceValue', header: fmt.t('gstReturns.gstr1.columns.invoiceValue'), align: 'right', cell: (r) => fmt.money(r.invoiceValue) },
    { id: 'rate', header: fmt.t('gstReturns.gstr1.columns.rate'), align: 'right', cell: (r) => fmt.rate(r.rate) },
    { id: 'taxableValue', header: fmt.t('gstReturns.gstr1.columns.taxableValue'), align: 'right', cell: (r) => fmt.money(r.taxableValue) },
    { id: 'igst', header: fmt.t('gstReturns.gstr1.columns.igst'), align: 'right', cell: (r) => fmt.money(r.igst) },
    { id: 'cess', header: fmt.t('gstReturns.gstr1.columns.cess'), align: 'right', cell: (r) => fmt.money(r.cess) },
  ];
}

function buildB2csColumns(fmt: Gstr1ColumnFormatters): readonly IbTableColumn<Gstr1B2csRowDto>[] {
  return [
    { id: 'supplyType', header: fmt.t('gstReturns.gstr1.columns.supplyType'), cell: (r) => r.supplyType },
    { id: 'placeOfSupply', header: fmt.t('gstReturns.gstr1.columns.placeOfSupply'), cell: (r) => r.placeOfSupply },
    { id: 'rate', header: fmt.t('gstReturns.gstr1.columns.rate'), align: 'right', cell: (r) => fmt.rate(r.rate) },
    { id: 'taxableValue', header: fmt.t('gstReturns.gstr1.columns.taxableValue'), align: 'right', cell: (r) => fmt.money(r.taxableValue) },
    { id: 'igst', header: fmt.t('gstReturns.gstr1.columns.igst'), align: 'right', cell: (r) => fmt.money(r.igst) },
    { id: 'cgst', header: fmt.t('gstReturns.gstr1.columns.cgst'), align: 'right', cell: (r) => fmt.money(r.cgst) },
    { id: 'sgstUtgst', header: fmt.t('gstReturns.gstr1.columns.sgstUtgst'), align: 'right', cell: (r) => fmt.money(r.sgstUtgst) },
    { id: 'cess', header: fmt.t('gstReturns.gstr1.columns.cess'), align: 'right', cell: (r) => fmt.money(r.cess) },
  ];
}

function buildCdnrColumns(fmt: Gstr1ColumnFormatters): readonly IbTableColumn<Gstr1CdnrRowDto>[] {
  return [
    { id: 'recipientGstin', header: fmt.t('gstReturns.gstr1.columns.recipientGstin'), cell: (r) => r.recipientGstin },
    { id: 'noteNumber', header: fmt.t('gstReturns.gstr1.columns.noteNumber'), cell: (r) => r.noteNumber },
    { id: 'noteDate', header: fmt.t('gstReturns.gstr1.columns.noteDate'), cell: (r) => fmt.date(r.noteDate) },
    { id: 'placeOfSupply', header: fmt.t('gstReturns.gstr1.columns.placeOfSupply'), cell: (r) => r.placeOfSupply },
    { id: 'noteValue', header: fmt.t('gstReturns.gstr1.columns.noteValue'), align: 'right', cell: (r) => fmt.money(r.noteValue) },
    { id: 'rate', header: fmt.t('gstReturns.gstr1.columns.rate'), align: 'right', cell: (r) => fmt.rate(r.rate) },
    { id: 'taxableValue', header: fmt.t('gstReturns.gstr1.columns.taxableValue'), align: 'right', cell: (r) => fmt.money(r.taxableValue) },
    { id: 'igst', header: fmt.t('gstReturns.gstr1.columns.igst'), align: 'right', cell: (r) => fmt.money(r.igst) },
    { id: 'cgst', header: fmt.t('gstReturns.gstr1.columns.cgst'), align: 'right', cell: (r) => fmt.money(r.cgst) },
    { id: 'sgstUtgst', header: fmt.t('gstReturns.gstr1.columns.sgstUtgst'), align: 'right', cell: (r) => fmt.money(r.sgstUtgst) },
    { id: 'cess', header: fmt.t('gstReturns.gstr1.columns.cess'), align: 'right', cell: (r) => fmt.money(r.cess) },
  ];
}

function buildCdnurColumns(fmt: Gstr1ColumnFormatters): readonly IbTableColumn<Gstr1CdnurRowDto>[] {
  return [
    { id: 'supplyCategory', header: fmt.t('gstReturns.gstr1.columns.supplyType'), cell: (r) => r.supplyCategory },
    { id: 'noteNumber', header: fmt.t('gstReturns.gstr1.columns.noteNumber'), cell: (r) => r.noteNumber },
    { id: 'noteDate', header: fmt.t('gstReturns.gstr1.columns.noteDate'), cell: (r) => fmt.date(r.noteDate) },
    { id: 'placeOfSupply', header: fmt.t('gstReturns.gstr1.columns.placeOfSupply'), cell: (r) => r.placeOfSupply },
    { id: 'noteValue', header: fmt.t('gstReturns.gstr1.columns.noteValue'), align: 'right', cell: (r) => fmt.money(r.noteValue) },
    { id: 'rate', header: fmt.t('gstReturns.gstr1.columns.rate'), align: 'right', cell: (r) => fmt.rate(r.rate) },
    { id: 'taxableValue', header: fmt.t('gstReturns.gstr1.columns.taxableValue'), align: 'right', cell: (r) => fmt.money(r.taxableValue) },
    { id: 'igst', header: fmt.t('gstReturns.gstr1.columns.igst'), align: 'right', cell: (r) => fmt.money(r.igst) },
    { id: 'cess', header: fmt.t('gstReturns.gstr1.columns.cess'), align: 'right', cell: (r) => fmt.money(r.cess) },
  ];
}

function buildExempColumns(fmt: Gstr1ColumnFormatters): readonly IbTableColumn<Gstr1ExempRowDto>[] {
  return [
    { id: 'supplyType', header: fmt.t('gstReturns.gstr1.columns.supplyType'), cell: (r) => r.supplyType },
    { id: 'nilRated', header: fmt.t('gstReturns.gstr1.columns.nil'), align: 'right', cell: (r) => fmt.money(r.nilRated) },
    { id: 'exempt', header: fmt.t('gstReturns.gstr1.columns.exempt'), align: 'right', cell: (r) => fmt.money(r.exempt) },
    { id: 'nonGst', header: fmt.t('gstReturns.gstr1.columns.nonGst'), align: 'right', cell: (r) => fmt.money(r.nonGst) },
  ];
}

function buildHsnColumns(fmt: Gstr1ColumnFormatters): readonly IbTableColumn<Gstr1HsnRowDto>[] {
  return [
    { id: 'hsn', header: fmt.t('gstReturns.gstr1.columns.hsn'), cell: (r) => r.hsn },
    { id: 'uqc', header: fmt.t('gstReturns.gstr1.columns.uqc'), cell: (r) => r.uqc },
    { id: 'quantity', header: fmt.t('gstReturns.gstr1.columns.quantity'), align: 'right', cell: (r) => fmt.number(r.quantity) },
    { id: 'rate', header: fmt.t('gstReturns.gstr1.columns.rate'), align: 'right', cell: (r) => fmt.rate(r.rate) },
    { id: 'taxableValue', header: fmt.t('gstReturns.gstr1.columns.taxableValue'), align: 'right', cell: (r) => fmt.money(r.taxableValue) },
    { id: 'igst', header: fmt.t('gstReturns.gstr1.columns.igst'), align: 'right', cell: (r) => fmt.money(r.igst) },
    { id: 'cgst', header: fmt.t('gstReturns.gstr1.columns.cgst'), align: 'right', cell: (r) => fmt.money(r.cgst) },
    { id: 'sgstUtgst', header: fmt.t('gstReturns.gstr1.columns.sgstUtgst'), align: 'right', cell: (r) => fmt.money(r.sgstUtgst) },
    { id: 'cess', header: fmt.t('gstReturns.gstr1.columns.cess'), align: 'right', cell: (r) => fmt.money(r.cess) },
  ];
}

function buildDocsColumns(fmt: Gstr1ColumnFormatters): readonly IbTableColumn<Gstr1DocsRowDto>[] {
  return [
    { id: 'series', header: fmt.t('gstReturns.gstr1.columns.series'), cell: (r) => `${r.documentType} (${r.series})` },
    { id: 'from', header: fmt.t('gstReturns.gstr1.columns.from'), cell: (r) => r.from },
    { id: 'to', header: fmt.t('gstReturns.gstr1.columns.to'), cell: (r) => r.to },
    { id: 'totalCount', header: fmt.t('gstReturns.gstr1.columns.total'), align: 'right', cell: (r) => fmt.number(r.totalCount) },
    {
      id: 'cancelledCount',
      header: fmt.t('gstReturns.gstr1.columns.cancelled'),
      align: 'right',
      cell: (r) => fmt.number(r.cancelledCount),
    },
    {
      id: 'netIssuedCount',
      header: fmt.t('gstReturns.gstr1.columns.netIssued'),
      align: 'right',
      cell: (r) => fmt.number(r.netIssuedCount),
    },
  ];
}

export function buildGstr1SectionColumns(
  section: Gstr1SectionId,
  fmt: Gstr1ColumnFormatters,
): readonly IbTableColumn<Gstr1TableRow>[] {
  switch (section) {
    case 'b2b':
      return buildB2bColumns(fmt) as readonly IbTableColumn<Gstr1TableRow>[];
    case 'b2cl':
      return buildB2clColumns(fmt) as readonly IbTableColumn<Gstr1TableRow>[];
    case 'b2cs':
      return buildB2csColumns(fmt) as readonly IbTableColumn<Gstr1TableRow>[];
    case 'cdnr':
      return buildCdnrColumns(fmt) as readonly IbTableColumn<Gstr1TableRow>[];
    case 'cdnur':
      return buildCdnurColumns(fmt) as readonly IbTableColumn<Gstr1TableRow>[];
    case 'exemp':
      return buildExempColumns(fmt) as readonly IbTableColumn<Gstr1TableRow>[];
    case 'hsnB2b':
    case 'hsnB2c':
      return buildHsnColumns(fmt) as readonly IbTableColumn<Gstr1TableRow>[];
    case 'docs':
      return buildDocsColumns(fmt) as readonly IbTableColumn<Gstr1TableRow>[];
  }
}
