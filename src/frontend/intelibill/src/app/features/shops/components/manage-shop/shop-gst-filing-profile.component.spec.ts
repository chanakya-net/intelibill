import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { of, throwError } from 'rxjs';
import { afterEach, describe, expect, it, vi } from 'vitest';

import type {
  DeclareGstFilingProfileRequest,
  GstFilingProfileDto,
} from '../../services/shop-gst-filing-profile.models';
import { ShopGstFilingProfileService } from '../../services/shop-gst-filing-profile.service';
import { ShopGstFilingProfileComponent } from './shop-gst-filing-profile.component';

const enIN = JSON.parse(
  readFileSync(join(process.cwd(), 'public/assets/i18n/en-IN.json'), 'utf-8'),
) as Record<string, unknown>;

const SAMPLE_PROFILE: GstFilingProfileDto = {
  shopId: 'shop-1',
  registrationDate: '2024-04-01',
  latestRevision: 1,
  inForceToday: {
    revision: 1,
    effectiveFrom: '2026-04-01',
    filingFrequency: 'Quarterly',
    turnoverBand: 'UpToFiveCrore',
    declaredBy: 'Asha Rao',
    declaredAt: '2026-04-01T05:00:00Z',
    reason: 'Initial QRMP declaration',
  },
  revisions: [
    {
      revision: 1,
      effectiveFrom: '2026-04-01',
      filingFrequency: 'Quarterly',
      turnoverBand: 'UpToFiveCrore',
      declaredBy: 'Asha Rao',
      declaredAt: '2026-04-01T05:00:00Z',
      reason: 'Initial QRMP declaration',
    },
  ],
};

interface SetupOptions {
  readonly role?: string;
  readonly canEdit?: boolean;
  readonly initial?: GstFilingProfileDto;
}

function setup(options: SetupOptions = {}) {
  const initial = options.initial ?? SAMPLE_PROFILE;
  const api = {
    activeShopId: vi.fn(() => 'shop-1'),
    role: vi.fn(() => options.role ?? 'owner'),
    scopeIdentity: vi.fn(() => 'user-1:shop-1:1'),
    get: vi.fn(() => of(initial)),
    declare: vi.fn((_shopId: string, body: DeclareGstFilingProfileRequest) =>
      of({
        shopId: 'shop-1',
        registrationDate: body.registrationDate,
        latestRevision: body.expectedRevision + 1,
        inForceToday: {
          revision: body.expectedRevision + 1,
          effectiveFrom: body.effectiveFrom,
          filingFrequency: body.filingFrequency,
          turnoverBand: body.turnoverBand,
          declaredBy: 'Asha Rao',
          declaredAt: '2026-07-01T05:00:00Z',
          reason: body.reason,
        },
        revisions: [
          {
            revision: body.expectedRevision + 1,
            effectiveFrom: body.effectiveFrom,
            filingFrequency: body.filingFrequency,
            turnoverBand: body.turnoverBand,
            declaredBy: 'Asha Rao',
            declaredAt: '2026-07-01T05:00:00Z',
            reason: body.reason,
          },
          ...initial.revisions,
        ],
      }),
    ),
  };

  TestBed.configureTestingModule({
    imports: [
      ShopGstFilingProfileComponent,
      TranslocoTestingModule.forRoot({
        langs: { 'en-IN': enIN },
        translocoConfig: { defaultLang: 'en-IN', availableLangs: ['en-IN'] },
        preloadLangs: true,
      }),
    ],
    providers: [{ provide: ShopGstFilingProfileService, useValue: api }],
  });

  const fixture = TestBed.createComponent(ShopGstFilingProfileComponent);
  fixture.componentRef.setInput('shopId', 'shop-1');
  fixture.componentRef.setInput('canEdit', options.canEdit ?? true);
  fixture.detectChanges();

  return { fixture, component: fixture.componentInstance, api };
}

describe('ShopGstFilingProfileComponent', () => {
  afterEach(() => {
    TestBed.resetTestingModule();
  });

  it('renders the in-force profile summary and declaration history', () => {
    const { fixture } = setup();

    const frequency = fixture.nativeElement.querySelector(
      '[data-testid="gst-filing-summary-frequency"]',
    ) as HTMLElement;
    const band = fixture.nativeElement.querySelector(
      '[data-testid="gst-filing-summary-band"]',
    ) as HTMLElement;
    const effective = fixture.nativeElement.querySelector(
      '[data-testid="gst-filing-summary-effective"]',
    ) as HTMLElement;

    expect(frequency.textContent?.trim()).toBe('Quarterly (QRMP)');
    expect(band.textContent?.trim()).toBe('Up to ₹5 crore');
    expect(effective.textContent?.trim()).toBe('2026-04');
    expect(fixture.nativeElement.querySelector('[data-testid="gst-filing-history"]')).toBeTruthy();
  });

  it('disables Quarterly and switches to Monthly when turnover band is above ₹5 crore', () => {
    const { fixture, component } = setup();

    component.onBandChange('AboveFiveCrore');
    fixture.detectChanges();

    const quarterlyButton = fixture.nativeElement.querySelector(
      '[data-testid="gst-filing-frequency-Quarterly"]',
    ) as HTMLButtonElement;
    expect(component.filingFrequency()).toBe('Monthly');
    expect(quarterlyButton.disabled).toBe(true);
    expect(
      fixture.nativeElement.querySelector('[data-testid="gst-filing-quarterly-hint"]'),
    ).toBeTruthy();
  });

  it('hides the declaration form for managers while showing read-only summary', () => {
    const { fixture } = setup({ role: 'manager', canEdit: false });

    expect(fixture.nativeElement.querySelector('[data-testid="gst-filing-form"]')).toBeNull();
    expect(
      fixture.nativeElement.querySelector('[data-testid="gst-filing-owner-only"]'),
    ).toBeTruthy();
    expect(fixture.nativeElement.querySelector('[data-testid="gst-filing-in-force"]')).toBeTruthy();
  });

  it('maps GstFilingProfile.RevisionConflict to its translated error key', () => {
    const { fixture, component, api } = setup();
    api.declare.mockReturnValueOnce(
      throwError(
        () =>
          new HttpErrorResponse({
            status: 409,
            error: { title: 'GstFilingProfile.RevisionConflict' },
          }),
      ),
    );

    component.effectiveMonth.set('2026-07');
    component.filingFrequency.set('Monthly');
    component.reason.set('Opt out of QRMP');
    component.confirmed.set(true);
    fixture.detectChanges();

    component.save();
    fixture.detectChanges();

    expect(component.errorKey()).toBe('errors.gstFilingProfile.revisionConflict');
  });
});
