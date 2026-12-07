import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';

import {
  ShopTallySettingsService,
  type ShopTallySettings,
} from '../../services/shop-tally-settings.service';
import { ShopTallySettingsComponent } from './shop-tally-settings.component';

const enIN = JSON.parse(
  readFileSync(join(process.cwd(), 'public/assets/i18n/en-IN.json'), 'utf-8'),
) as Record<string, unknown>;

interface SetupOptions {
  readonly role?: string;
  readonly canEdit?: boolean;
  readonly disabled?: boolean;
  readonly initial?: ShopTallySettings;
}

function setup(options: SetupOptions = {}) {
  const initial: ShopTallySettings = options.initial ?? {
    shopId: 'shop-1',
    companyName: 'Green Mart Retail',
    version: 1,
  };
  const api = {
    activeShopId: vi.fn(() => 'shop-1'),
    role: vi.fn(() => options.role ?? 'owner'),
    scopeIdentity: vi.fn(() => 'user-1:shop-1:1'),
    get: vi.fn(() => of(initial)),
    update: vi.fn((_shopId: string, body: { companyName: string | null; expectedVersion: number }) =>
      of({
        shopId: 'shop-1',
        companyName: body.companyName,
        version: body.expectedVersion + 1,
      }),
    ),
  };

  TestBed.configureTestingModule({
    imports: [
      ShopTallySettingsComponent,
      TranslocoTestingModule.forRoot({
        langs: { 'en-IN': enIN },
        translocoConfig: { defaultLang: 'en-IN', availableLangs: ['en-IN'] },
        preloadLangs: true,
      }),
    ],
    providers: [{ provide: ShopTallySettingsService, useValue: api }],
  });

  const fixture = TestBed.createComponent(ShopTallySettingsComponent);
  fixture.componentRef.setInput('shopId', 'shop-1');
  fixture.componentRef.setInput('canEdit', options.canEdit ?? true);
  fixture.componentRef.setInput('disabled', options.disabled ?? false);
  fixture.detectChanges();

  return { fixture, component: fixture.componentInstance, api };
}

describe('ShopTallySettingsComponent', () => {
  afterEach(() => {
    TestBed.resetTestingModule();
  });

  it('loads the saved Tally company name and saves trimmed updates', () => {
    const { fixture, api } = setup();
    const input = fixture.nativeElement.querySelector(
      '[data-testid="tally-company-name-input"]',
    ) as HTMLInputElement;
    expect(input.value).toBe('Green Mart Retail');

    input.value = '  Intelibill QA  ';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    const saveButton = fixture.nativeElement.querySelector(
      '[data-testid="tally-settings-save"]',
    ) as HTMLButtonElement;
    saveButton.click();
    fixture.detectChanges();

    expect(api.update).toHaveBeenCalledWith('shop-1', {
      companyName: 'Intelibill QA',
      expectedVersion: 1,
    });
    expect(fixture.nativeElement.querySelector('[data-testid="tally-settings-saved"]')).toBeTruthy();
  });

  it('validates maximum length and control characters before saving', () => {
    const { fixture, component } = setup();
    const input = fixture.nativeElement.querySelector(
      '[data-testid="tally-company-name-input"]',
    ) as HTMLInputElement;

    input.value = 'A'.repeat(101);
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(component.validationErrorKey()).toBe('apiErrors.tallyCompanyNameTooLong');
    expect(component.canSave()).toBe(false);

    input.value = 'Green\tMart';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(component.validationErrorKey()).toBe('apiErrors.tallyCompanyNameInvalid');
    expect(component.canSave()).toBe(false);
  });

  it('disables input and hides save action when canEdit is false', () => {
    const { fixture } = setup({ canEdit: false, role: 'manager' });
    const input = fixture.nativeElement.querySelector(
      '[data-testid="tally-company-name-input"]',
    ) as HTMLInputElement;

    expect(input.disabled).toBe(true);
    expect(fixture.nativeElement.querySelector('[data-testid="tally-settings-save"]')).toBeNull();
  });

  it('maps TallySettings.VersionConflict to its translated error key', () => {
    const { fixture, component, api } = setup();
    api.update.mockReturnValueOnce(
      throwError(
        () =>
          new HttpErrorResponse({
            status: 409,
            error: { title: 'TallySettings.VersionConflict' },
          }),
      ),
    );

    component.save();
    fixture.detectChanges();

    expect(component.errorKey()).toBe('apiErrors.tallyVersionConflict');
  });
});
