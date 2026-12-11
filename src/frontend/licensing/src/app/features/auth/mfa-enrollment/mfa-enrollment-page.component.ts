import type { HttpErrorResponse } from '@angular/common/http';
import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { problemCode } from '@intelibill/api';
import { IbButtonDirective } from '@intelibill/ui';
import { LucideCheck, LucideCopy } from '@lucide/angular';
import { finalize, switchMap } from 'rxjs';
import { encodeQrCodeSvg } from './qr-code-matrix';

const path = '/api/admin/auth/bootstrap/enrollment/mfa';
const issuerName = 'InteliBill Provider Console';

interface MfaStartResponse {
  setupSecret: string;
  otpauthUri?: string;
}

@Component({
  selector: 'adm-mfa-enrollment-page',
  imports: [IbButtonDirective, LucideCheck, LucideCopy, RouterLink],
  templateUrl: './mfa-enrollment-page.component.html',
  styleUrls: ['../../form-page.css', './mfa-enrollment-page.component.css'],
  host: { '(window:pagehide)': 'clearOnPageHide()' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class MfaEnrollmentPageComponent {
  private readonly http = inject(HttpClient);
  private readonly destroy = inject(DestroyRef);
  private requestToken = '';
  private copyTimer: ReturnType<typeof setTimeout> | null = null;

  protected readonly view = signal<'loading' | 'verify' | 'complete' | 'closed'>('loading');
  protected readonly error = signal('');
  protected readonly busy = signal(false);
  protected readonly setupSecret = signal('');
  protected readonly otpauthUri = signal('');
  protected readonly copied = signal(false);
  protected readonly recoveryCodes = signal<readonly string[]>([]);

  protected readonly qrCode = computed(() => encodeQrCodeSvg(this.otpauthUri()));
  protected readonly setupSecretChunks = computed(() => chunkSecret(this.setupSecret()));
  protected readonly accountLabel = computed(() => extractAccountLabel(this.otpauthUri()));

  constructor() {
    this.destroy.onDestroy(() => this.clearCopyTimer());
    this.http.get<{ requestToken: string }>(path).pipe(
      switchMap(({ requestToken }) => {
        this.requestToken = requestToken;
        return this.http.post<MfaStartResponse>(path + '/start', {}, this.csrf());
      }),
      takeUntilDestroyed(this.destroy),
    ).subscribe({
      next: ({ setupSecret, otpauthUri }) => {
        if (this.view() !== 'loading') return;
        this.setupSecret.set(setupSecret);
        this.otpauthUri.set(otpauthUri || buildFallbackOtpauthUri(setupSecret));
        this.view.set('verify');
      },
      error: (error: HttpErrorResponse) => this.close(error),
    });
  }

  protected copySecret() {
    const secret = this.setupSecret();
    if (!secret || !navigator.clipboard?.writeText) return;
    void navigator.clipboard.writeText(secret).then(() => {
      this.copied.set(true);
      this.clearCopyTimer();
      this.copyTimer = setTimeout(() => {
        this.copied.set(false);
        this.copyTimer = null;
      }, 1600);
    }, () => undefined);
  }

  protected verify(event: SubmitEvent, input: HTMLInputElement) {
    event.preventDefault();
    if (this.busy() || this.view() !== 'verify') return;

    const otp = input.value.trim();
    input.value = '';
    this.busy.set(true);
    this.error.set('');
    this.http.post<{ recoveryCodes: readonly string[] }>(path + '/verify', { otp }, this.csrf()).pipe(
      takeUntilDestroyed(this.destroy),
      finalize(() => this.busy.set(false)),
    ).subscribe({
      next: ({ recoveryCodes }) => {
        if (this.view() !== 'verify') return;
        this.clearSetupSecrets();
        this.recoveryCodes.set(recoveryCodes);
        this.view.set('complete');
      },
      error: (error: HttpErrorResponse) => this.verificationFailed(error),
    });
  }

  protected dismissCodes() {
    this.recoveryCodes.set([]);
  }

  protected clearOnPageHide() {
    this.clearSetupSecrets();
    this.recoveryCodes.set([]);
    this.view.set('closed');
  }

  private clearSetupSecrets() {
    this.requestToken = '';
    this.setupSecret.set('');
    this.otpauthUri.set('');
    this.copied.set(false);
    this.clearCopyTimer();
  }

  private clearCopyTimer() {
    if (this.copyTimer !== null) {
      clearTimeout(this.copyTimer);
      this.copyTimer = null;
    }
  }

  private verificationFailed(error: HttpErrorResponse) {
    if (error.status === 401 || error.status === 403) {
      this.close(error);
      return;
    }
    const code = problemCode(error.error);
    if (code === 'Mfa.InvalidProof') this.error.set('Enter a current code from your authenticator app.');
    else if (code === 'Mfa.Throttled') this.error.set('Too many attempts. Try again later.');
    else this.error.set('Verification could not be confirmed. Reload this page to check whether setup is still pending.');
  }

  private close(error: HttpErrorResponse) {
    this.clearSetupSecrets();
    this.view.set('closed');
    if (error.status !== 401) this.error.set('Authenticator setup is unavailable. Reload the page to try again.');
  }

  private csrf() {
    return { headers: { 'X-Bootstrap-CSRF': this.requestToken } };
  }
}

function buildFallbackOtpauthUri(secret: string): string {
  if (!secret) return '';
  const issuer = encodeURIComponent(issuerName);
  return `otpauth://totp/${issuer}?secret=${secret}&issuer=${issuer}&algorithm=SHA1&digits=6&period=30`;
}

function chunkSecret(secret: string): readonly string[] {
  if (!secret) return [];
  const chunks: string[] = [];
  for (let i = 0; i < secret.length; i += 4) {
    chunks.push(secret.slice(i, i + 4));
  }
  return chunks;
}

function extractAccountLabel(uri: string): string {
  if (!uri.startsWith('otpauth://totp/')) return '';
  const pathPart = uri.slice('otpauth://totp/'.length).split('?', 1)[0];
  const colon = pathPart.indexOf(':');
  if (colon < 0) return '';
  try {
    return decodeURIComponent(pathPart.slice(colon + 1));
  } catch {
    return '';
  }
}
