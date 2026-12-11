import enIN from '../../../../../public/assets/i18n/en-IN.json';
import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { HttpErrorResponse } from '@angular/common/http';
import { EMPTY, of, Subject, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import type { ExpiryPolicyState } from '../services/expiry.models';
import { ExpiryPolicyFormComponent } from './expiry-policy-form.component';
import { ExpiryPolicyService, type ExpiryReadiness } from '../services/expiry-policy.service';
import { expiryPolicyState } from '../../../../tests/expiry/expiry-policy.providers';
function setup(
  role: string,
  readiness = vi.fn<ExpiryPolicyService['readiness']>(() => EMPTY),
  translated = false,
  read: ExpiryPolicyService['read'] = () => of(expiryPolicyState),
) {
  const scope = { id: 'scope-one' };
  const update = vi.fn(() => of({ ...expiryPolicyState, catalogVersion: 2 }));
  TestBed.configureTestingModule({
    imports: [
      ExpiryPolicyFormComponent,
      TranslocoTestingModule.forRoot({
        langs: { en: translated ? enIN : {} },
        translocoConfig: { defaultLang: 'en', availableLangs: ['en'] },
        preloadLangs: true,
      }),
    ],
    providers: [
      {
        provide: ExpiryPolicyService,
        useValue: {
          scopeIdentity: () => scope.id,
          read,
          businessTimeZone: () => of('Asia/Kolkata'),
          readiness,
          role: () => role,
          activeShopId: () => 'shop',
          update,
        },
      },
    ],
  });
  const fixture = TestBed.createComponent(ExpiryPolicyFormComponent);
  fixture.componentRef.setInput('shopId', 'shop');
  fixture.componentRef.setInput('canEdit', role === 'owner');
  const refusals: unknown[] = [];
  fixture.componentInstance.licenceRefused.subscribe((refusal) => refusals.push(refusal));
  fixture.detectChanges();
  return { fixture, component: fixture.componentInstance, update, scope, readiness, refusals };
}
// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('expiry policy operator form', () => {
  it('describes all undated lots without claiming optional dates are required', () => {
    const { component, fixture } = setup(
      'owner',
      vi.fn(() => of(ready(1, 3))),
      true,
    );
    expect(component.policy.mode).toBe('Ignore');
    expect(component.policy.expiryRequired).toBe(false);
    expect(fixture.nativeElement.textContent).toContain('Missing expiry dates: 3');
    expect(fixture.nativeElement.textContent).not.toContain('Missing required dates');
  });
  it('clears prior counts after save and displays only readiness for the returned catalog', () => {
    const response = new Subject<ExpiryReadiness>();
    const readiness = vi
      .fn<ExpiryPolicyService['readiness']>()
      .mockReturnValueOnce(of(ready(1, 0)))
      .mockReturnValueOnce(response);
    const { component } = setup('owner', readiness);
    expect(component.readiness()?.results.missingDateLots).toBe(0);
    component.reason = 'Require expiry';
    component.save();
    expect(component.state()?.catalogVersion).toBe(2);
    expect(component.readiness()).toBeNull();
    expect(readiness).toHaveBeenCalledTimes(2);
    response.next(ready(2, 4));
    expect(component.readiness()?.results.missingDateLots).toBe(4);
  });
  it('shows a readiness failure and retries without changing the policy draft', () => {
    const readiness = vi
      .fn<ExpiryPolicyService['readiness']>()
      .mockReturnValueOnce(throwError(() => new Error('network')))
      .mockReturnValueOnce(of(ready(1, 3)));
    const { component, fixture } = setup('owner', readiness);
    component.reason = 'Unsubmitted reason';
    fixture.changeDetectorRef.markForCheck();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[role="alert"]')?.textContent).toContain(
      'expiry.readinessFailed',
    );
    const button = Array.from(fixture.nativeElement.querySelectorAll('button')).find((x) =>
      (x as HTMLElement).textContent?.includes('expiry.retryReadiness'),
    ) as HTMLButtonElement;
    expect(button).toBeTruthy();
    button.click();
    expect(component.readiness()?.results.missingDateLots).toBe(3);
    expect(component.reason).toBe('Unsubmitted reason');
  });
  it('rejects an old readiness response after a newer policy save and after leaving scope', () => {
    const oldResponse = new Subject<ExpiryReadiness>();
    const currentResponse = new Subject<ExpiryReadiness>();
    const readiness = vi
      .fn<ExpiryPolicyService['readiness']>()
      .mockReturnValueOnce(oldResponse)
      .mockReturnValueOnce(currentResponse);
    const { component, scope } = setup('owner', readiness);
    component.reason = 'Changed';
    component.save();
    oldResponse.next(ready(1, 99));
    expect(component.readiness()).toBeNull();
    currentResponse.next(ready(2, 4));
    expect(component.readiness()?.results.missingDateLots).toBe(4);
    scope.id = 'another-scope';
    currentResponse.next(ready(2, 88));
    expect(component.readiness()?.results.missingDateLots).toBe(4);
  });
  it('does not display a successful readiness response for a different catalog revision', () => {
    const { component, fixture } = setup(
      'owner',
      vi.fn(() => of(ready(99, 88))),
    );
    expect(component.readiness()).toBeNull();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[role="alert"]')?.textContent).toContain(
      'expiry.readinessFailed',
    );
  });
  it('clears diagnostic counts when a save fails with an unknown server outcome', () => {
    const { component, update } = setup(
      'owner',
      vi.fn(() => of(ready(1, 0))),
    );
    update.mockReturnValueOnce(throwError(() => new Error('lost response')));
    component.reason = 'Changed';
    component.save();
    expect(component.message()).toBe('expiry.saveFailed');
    expect(component.readiness()).toBeNull();
  });
  it('shows policy/version while Staff edits and direct save remain disabled', () => {
    const { fixture, component, update } = setup('staff');
    expect(component.state()?.catalogVersion).toBe(1);
    expect(fixture.nativeElement.querySelector('fieldset').disabled).toBe(true);
    component.reason = 'Attempt';
    component.save();
    expect(update).not.toHaveBeenCalled();
  });
  it('refuses an unsubmitted policy draft after its owning scope epoch changes', () => {
    const { component, update, scope } = setup('owner');
    component.reason = 'Old scope edit';
    scope.id = 'scope-two';
    component.save();
    expect(update).not.toHaveBeenCalled();
  });
  it('sends only policy settings, leaving the policy version as server-owned state', () => {
    const { component, update } = setup('owner');
    component.reason = 'Require dated stock';
    component.policy = { ...component.policy, expiryRequired: true };
    component.save();
    expect(update).toHaveBeenCalledWith(
      {
        expectedCatalogVersion: 1,
        reason: 'Require dated stock',
        policy: {
          mode: 'Ignore',
          expiryRequired: true,
          sellThroughExpiryDate: true,
          warningDays: 7,
          overrideAllowed: false,
        },
      },
      undefined,
    );
  });
  it('shows the saved product policy in its collapsed disclosure and preserves the draft when reopened', () => {
    const itemState = { ...expiryPolicyState, overridePolicy: expiryPolicyState.effectivePolicy };
    const { component, fixture } = setup('owner', undefined, true, () => of(itemState));
    fixture.componentRef.setInput('itemId', 'item');
    fixture.detectChanges();
    const details: HTMLDetailsElement = fixture.nativeElement.querySelector('details');
    const summary = details.querySelector('summary');
    expect(details.open).toBe(false);
    expect(summary?.textContent).toContain('Product override');
    details.open = true;
    component.inherit = true;
    component.reason = 'Use the shop default';
    details.open = false;
    fixture.detectChanges();
    expect(summary?.textContent).toContain('Product override');
    details.open = true;
    expect(component.reason).toBe('Use the shop default');
    component.save();
    fixture.detectChanges();
    expect(summary?.textContent).toContain('Using shop policy');
  });

  it('shows pending and failed reads without claiming a product policy', () => {
    const response = new Subject<ExpiryPolicyState>();
    const { fixture } = setup('staff', undefined, true, () => response);
    fixture.componentRef.setInput('itemId', 'item');
    fixture.detectChanges();
    const summary = fixture.nativeElement.querySelector('summary');
    expect(summary.textContent).toContain('Loading');
    response.error(new Error('unavailable'));
    fixture.detectChanges();
    expect(summary.textContent).toContain('Expiry details are unavailable');
    expect(summary.textContent).not.toContain('Using shop policy');
  });

  it('requires a reason and sends the item inheritance reset with expected version', () => {
    const { fixture, component, update } = setup('owner');
    fixture.componentRef.setInput('itemId', 'item');
    fixture.detectChanges();
    component.save();
    expect(update).not.toHaveBeenCalled();
    expect(component.message()).toBe('expiry.reasonRequired');
    component.reason = ' Return to shop rule ';
    component.inherit = true;
    component.save();
    expect(update).toHaveBeenCalledWith(
      { expectedCatalogVersion: 1, policy: null, reason: 'Return to shop rule' },
      'item',
    );
    expect(component.state()?.catalogVersion).toBe(2);
    expect(component.reason).toBe('');
  });
});

function ready(catalogVersion: number, missingDateLots: number): ExpiryReadiness {
  return {
    catalogVersion,
    businessDate: '2026-11-09',
    results: {
      totalLots: 10,
      missingDateLots,
      expiredLots: 0,
      quarantinedLots: 0,
      physicalQuantity: 10,
      quarantinedQuantity: 0,
      items: [],
    },
  };
}

describe('ExpiryPolicyFormComponent licence refusals', () => {
  it.each([
    ['Licence.SecuritySuspended', true],
    ['Licence.TradingRestricted', false],
  ])('reports %s from a save for its shop', (code, securitySuspended) => {
    const { component, update } = setup('owner');
    const refusals: unknown[] = [];
    component.licenceRefused.subscribe((refusal) => refusals.push(refusal));
    update.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 403, error: { code } })));
    component.reason = 'Change';

    component.save();

    expect(refusals).toEqual([expect.objectContaining({ shopId: 'shop', securitySuspended })]);
    expect(component.message()).not.toBe('expiry.saveFailed');
  });

  it('keeps an ordinary save failure local', () => {
    const { component, update } = setup('owner');
    const refusals: unknown[] = [];
    component.licenceRefused.subscribe((refusal) => refusals.push(refusal));
    update.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 500 })));
    component.reason = 'Change';

    component.save();

    expect(refusals).toEqual([]);
    expect(component.message()).toBe('expiry.saveFailed');
  });

  const refused = (code: string) => throwError(() => new HttpErrorResponse({ status: 403, error: { code } }));

  it('reports a security refusal from the policy read for its shop', () => {
    const { component, refusals } = setup('owner', undefined, false, () => refused('Licence.SecuritySuspended'));

    expect(refusals).toEqual([expect.objectContaining({ shopId: 'shop', securitySuspended: true })]);
    expect(component.message()).toBe('billing.status.suspension.enforcedSecurity');
    expect(component.state()).toBeNull();
  });

  it('reports a security refusal from the readiness read and withdraws the loaded policy', () => {
    const { component, refusals } = setup('owner', vi.fn(() => refused('Licence.SecuritySuspended')));

    expect(refusals).toEqual([expect.objectContaining({ shopId: 'shop', securitySuspended: true })]);
    expect(component.state()).toBeNull();
    expect(component.message()).toBe('billing.status.suspension.enforcedSecurity');
  });

  it.each(['Licence.TradingRestricted', 'Licence.Busy', 'Other.Failure'])(
    'keeps a %s read failure local and retryable', (code) => {
      const read = setup('owner', undefined, false, () => refused(code));
      expect(read.refusals).toEqual([]);
      expect(read.component.message()).toBe('expiry.loadFailed');
      TestBed.resetTestingModule();

      const readiness = setup('owner', vi.fn(() => refused(code)));
      expect(readiness.refusals).toEqual([]);
      expect(readiness.component.readinessError()).toBe('expiry.readinessFailed');
      expect(readiness.component.state()).not.toBeNull();
    });
});
