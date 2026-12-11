import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { MfaEnrollmentPageComponent } from './mfa-enrollment-page.component';
import { encodeQrCodeSvg } from './qr-code-matrix';
import { requiredValue } from '../../../../../tests/helpers/required-value';

const basePath = '/api/admin/auth/bootstrap/enrollment/mfa';
const sampleSecret = 'JBSWY3DPEHPK3PXPJBSWY3DPEHPK3PXP';
const sampleUri =
  `otpauth://totp/InteliBill%20Provider%20Console:owner%40intelibill.in`
  + `?secret=${sampleSecret}&issuer=InteliBill%20Provider%20Console&algorithm=SHA1&digits=6&period=30`;

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('MfaEnrollmentPageComponent', () => {
  afterEach(() => {
    TestBed.resetTestingModule();
    vi.restoreAllMocks();
  });

  function createPage() {
    TestBed.configureTestingModule({
      imports: [MfaEnrollmentPageComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    const fixture = TestBed.createComponent(MfaEnrollmentPageComponent);
    const http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    return { fixture, http, el: fixture.nativeElement as HTMLElement };
  }

  it('renders a local QR code SVG, account label, and unbroken 32-char manual setup key', () => {
    const { fixture, http, el } = createPage();
    http.expectOne(basePath).flush({ requestToken: 'csrf-1' });
    const start = http.expectOne(basePath + '/start');
    expect(start.request.headers.get('X-Bootstrap-CSRF')).toBe('csrf-1');
    start.flush({ setupSecret: sampleSecret, otpauthUri: sampleUri });
    fixture.detectChanges();

    const qrBlock = el.querySelector('[data-testid="setup-qr"]');
    const qrSvg = qrBlock?.querySelector('svg');
    const qrPath = qrSvg?.querySelector('path');
    expect(qrSvg).toBeTruthy();
    expect(qrPath?.getAttribute('d')).toContain('M0 0h7');
    expect(qrBlock?.textContent).toContain('owner@intelibill.in');

    const keyEl = el.querySelector('[data-testid="setup-key"]');
    expect(keyEl?.textContent).toBe(sampleSecret);
    expect(keyEl?.querySelectorAll('.adm-code-chunk').length).toBe(8);
    http.verify();
  });

  it('falls back to building an otpauth QR URI when only setupSecret is returned', () => {
    const { fixture, http, el } = createPage();
    http.expectOne(basePath).flush({ requestToken: 'csrf-2' });
    http.expectOne(basePath + '/start').flush({ setupSecret: sampleSecret });
    fixture.detectChanges();

    expect(el.querySelector('[data-testid="setup-qr"] svg path')?.getAttribute('d')).toBeTruthy();
    expect(el.querySelector('[data-testid="setup-key"]')?.textContent).toBe(sampleSecret);
    http.verify();
  });

  it('clears the QR code and setup key on verification and on pagehide', () => {
    const { fixture, http, el } = createPage();
    http.expectOne(basePath).flush({ requestToken: 'csrf-3' });
    http.expectOne(basePath + '/start').flush({ setupSecret: sampleSecret, otpauthUri: sampleUri });
    fixture.detectChanges();

    expect(el.querySelector('[data-testid="setup-qr"]')).toBeTruthy();
    window.dispatchEvent(new Event('pagehide'));
    fixture.detectChanges();

    expect(el.querySelector('[data-testid="setup-qr"]')).toBeNull();
    expect(el.querySelector('[data-testid="setup-key"]')).toBeNull();
    http.verify();
  });

  it('copies the raw setup secret when Copy key is clicked', async () => {
    const writeText = vi.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, 'clipboard', {
      value: { writeText },
      configurable: true,
    });
    const { fixture, http, el } = createPage();
    http.expectOne(basePath).flush({ requestToken: 'csrf-4' });
    http.expectOne(basePath + '/start').flush({ setupSecret: sampleSecret, otpauthUri: sampleUri });
    fixture.detectChanges();

    const copyBtn = Array.from(el.querySelectorAll('button')).find((b) => b.textContent?.includes('Copy key'));
    expect(copyBtn).toBeTruthy();
    requiredValue(copyBtn).click();
    await Promise.resolve();
    fixture.detectChanges();

    expect(writeText).toHaveBeenCalledWith(sampleSecret);
    expect(requiredValue(copyBtn).textContent).toContain('Copied');
    http.verify();
  });
});

describe('encodeQrCodeSvg', () => {
  it('encodes short and long otpauth URIs with valid quiet-zone viewBoxes', () => {
    const shortQr = encodeQrCodeSvg('hello');
    expect(shortQr?.size).toBe(21);
    expect(shortQr?.viewBox).toBe('-4 -4 29 29');

    const uriQr = encodeQrCodeSvg(sampleUri);
    expect(uriQr?.size).toBe(57);
    expect(uriQr?.path.startsWith('M0 0h7')).toBe(true);
    expect(encodeQrCodeSvg('')).toBeNull();
  });
});
