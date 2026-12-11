import { afterEach, describe, expect, it, vi } from 'vitest';
import { bytes, confirm, draftKey, open, openCorrectionPreview, other, path, savedVersion, session,
  v2Bytes, v2Metadata, v2VersionId, view } from './billing-document-page.test-utils';
import { type InvoiceIntent } from './billing-document-file';
import { requiredValue } from '../../../../tests/helpers/required-value';

describe('open provider invoice history', () => {
  afterEach(() => vi.unstubAllGlobals());

  it('keeps an entered correction and discards its approval after another operator supersedes the reviewed version', async () => {
    const original = savedVersion(session);
    const h = await open(['billing'], [original]);
    await openCorrectionPreview(
      h,
      { predecessorId: other, predecessorVersion: 1, docs: [original] },
      v2Metadata,
      v2Bytes,
      'Corrected tax',
      'b'.repeat(64),
    );
    requiredValue(h.page().querySelector<HTMLInputElement>('input[type=checkbox]')).click();
    h.liveHint();
    const external = savedVersion(v2VersionId, { ...v2Metadata, issuerName: 'Other issuer',
      version: 2, versionId: v2VersionId, supersedesVersionId: other, supersessionReason: 'Other change' });
    (await h.take('GET', path)).flush(view([external, original]));
    await h.waitForText('Other change');
    expect(h.page().querySelector('#correction-preview-heading')).toBeNull();
    const technical = [...h.page().querySelectorAll('code')].find(code => code.textContent === other);
    expect(technical?.closest('details')?.open).toBe(false);
    expect(h.page().querySelector('[data-version="2"]')?.textContent).toContain(original.issuerReference);
    expect(h.page().querySelector<HTMLTextAreaElement>('[name=reason]')?.value).toBe('Corrected tax');
    expect(h.page().querySelector<HTMLInputElement>('[name=issuerName]')?.value).toBe(v2Metadata.issuerName);
    h.http.verify();
  });

  it('preserves a typed first attachment when another operator attaches an invoice first', async () => {
    const h = await open();
    const issuer = requiredValue(h.page().querySelector<HTMLInputElement>('[name=issuerName]'));
    issuer.value = 'Draft issuer';
    issuer.dispatchEvent(new Event('input', { bubbles: true }));
    const pdf = h.page().querySelector('input[type=file]');
    h.liveHint();
    (await h.take('GET', path)).flush(view([savedVersion(session)]));
    await h.waitForText('INV-114');
    expect(h.page().querySelector('[name=issuerName]')).toBe(issuer);
    expect(issuer.value).toBe('Draft issuer');
    expect(h.page().querySelector('input[type=file]')).toBe(pdf);
    expect(h.page().querySelector('[name=reason]')).not.toBeNull();
    h.http.verify();
  });

  it('refreshes history without replaying or forgetting an unresolved PDF', async () => {
    const h = await open();
    const upload = await confirm(h);
    upload.error(new ProgressEvent('network error'));
    await h.waitForText('The upload is unresolved.');
    h.liveHint();
    (await h.take('GET', path)).flush(view([savedVersion(session)]));
    await h.waitForText('INV-114');
    expect(h.page().textContent).toContain('Check original upload');
    const { pending } = h.records.get(draftKey) as { pending: InvoiceIntent };
    expect(Array.from(new Uint8Array(pending.bytes))).toEqual(Array.from(bytes));
    expect(pending.operationKey).toBe(session);
    h.http.verify();
  });
});
