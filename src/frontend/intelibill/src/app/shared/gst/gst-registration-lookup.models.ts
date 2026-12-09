export interface GstLookupResult {
  readonly lookupId: string;
  readonly gstin: string;
  readonly legalName: string | null;
  readonly tradeName: string | null;
  readonly status: string | null;
  readonly taxpayerType: string | null;
  readonly address: {
    readonly full: string | null;
    readonly city: string | null;
    readonly district: string | null;
    readonly state: string | null;
    readonly stateCode: string | null;
    readonly pincode: string | null;
  } | null;
  readonly eInvoiceEnabled: boolean | null;
}

export type GstLookupReply = GstLookupResult | { readonly retryAfterSeconds: number };

export type GstSetupChoice =
  | { readonly kind: 'lookup'; readonly registration: GstLookupResult }
  | { readonly kind: 'manual' }
  | { readonly kind: 'unregistered' };
