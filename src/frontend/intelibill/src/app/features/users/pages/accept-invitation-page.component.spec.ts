import { Location } from '@angular/common';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router } from '@angular/router';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { BehaviorSubject, Subject, of, throwError } from 'rxjs';
import { vi } from 'vitest';

import { AuthService } from '../../../core/auth/auth.service';
import { clearPendingInvitation, readPendingInvitation } from '../../../core/auth/pending-invitation';
import type { InvitationOnboardingContext } from '../services/user-account.service';
import { UserAccountService } from '../services/user-account.service';
import { AcceptInvitationPageComponent } from './accept-invitation-page.component';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('AcceptInvitationPageComponent', () => {
  const acceptInvitation = vi.fn();
  const getInvitationOnboardingContext = vi.fn();
  const completeInvitationOnboarding = vi.fn();
  const clearSession = vi.fn();
  const replaceState = vi.fn();
  const navigate = vi.fn();
  const refreshAccessToken = vi.fn();

  const authService = {
    session: signal<{ activeShopId: string | null } | null>({ activeShopId: 's1' }),
    refreshAccessToken,
    completeInvitationOnboarding,
    clearSession,
  };

  function setup(fragment: string | null): {
    component: AcceptInvitationPageComponent;
    fragment$: BehaviorSubject<string | null>;
    detectChanges: () => void;
    nativeElement: HTMLElement;
  } {
    const fragment$ = new BehaviorSubject<string | null>(fragment);
    TestBed.configureTestingModule({
      imports: [
        AcceptInvitationPageComponent,
        TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true }),
      ],
      providers: [
        { provide: ActivatedRoute, useValue: { snapshot: { fragment }, fragment: fragment$.asObservable() } },
        { provide: Location, useValue: { replaceState } },
        { provide: Router, useValue: { navigate } },
        { provide: AuthService, useValue: authService },
        { provide: UserAccountService, useValue: { acceptInvitation, getInvitationOnboardingContext } },
      ],
    });

    const fixture = TestBed.createComponent(AcceptInvitationPageComponent);
    fixture.detectChanges();
    return {
      component: fixture.componentInstance,
      fragment$,
      detectChanges: () => fixture.detectChanges(),
      nativeElement: fixture.nativeElement as HTMLElement,
    };
  }

  beforeEach(() => {
    acceptInvitation.mockReset();
    getInvitationOnboardingContext.mockReset();
    completeInvitationOnboarding.mockReset();
    clearSession.mockReset();
    replaceState.mockReset();
    navigate.mockReset();
    refreshAccessToken.mockReset();
    getInvitationOnboardingContext.mockReturnValue(of({ action: 'SignIn' } satisfies InvitationOnboardingContext));
    refreshAccessToken.mockReturnValue(of({ activeShopId: 's2' }));
    clearSession.mockImplementation(() => authService.session.set(null));
    authService.session.set({ activeShopId: 's1' });
    clearPendingInvitation();
  });

  afterAll(() => clearPendingInvitation());

  afterEach(() => TestBed.resetTestingModule());

  it('acceptInviteShowsWrongAccountWithoutLeakingDestinationAndOffersSwitchAccount', () => {
    acceptInvitation.mockReturnValue(
      throwError(() => ({ error: { code: 'Users.InvitationWrongAccount' } })),
    );

    const { component } = setup('invitationId=i1&token=SECRET&purpose=shop-invitation');
    component.onAccept();

    expect(component.error()).toBe('users.invitationWrongAccount');
    expect(component.wrongAccount()).toBe(true);
    expect(component.accepted()).toBeNull();

    component.onSwitchAccountForSignIn();
    expect(clearSession).toHaveBeenCalledTimes(1);
    expect(navigate).toHaveBeenCalledWith(['/login']);
    expect(readPendingInvitation()).toEqual({ invitationId: 'i1', token: 'SECRET' });
  });

  it('strips the single-use token out of the address bar before anything else', () => {
    setup('invitationId=i1&token=SECRET&purpose=shop-invitation');

    expect(replaceState).toHaveBeenCalledWith('/invitations/accept');
  });

  it('reports an incomplete link rather than calling the API', () => {
    const { component } = setup('invitationId=i1');

    expect(component.error()).toBe('users.invitationLinkInvalid');
    expect(component.ready()).toBe(false);
    expect(getInvitationOnboardingContext).not.toHaveBeenCalled();

    component.onAccept();
    expect(acceptInvitation).not.toHaveBeenCalled();
  });

  it('refuses a link carrying two tokens', () => {
    const { component } = setup('invitationId=i1&token=A&token=B');

    expect(component.error()).toBe('users.invitationLinkInvalid');
    expect(component.ready()).toBe(false);
    expect(getInvitationOnboardingContext).not.toHaveBeenCalled();
  });

  it('shows the joined role once acceptance succeeds and spends the link', () => {
    const membership = {
      userId: 'u9',
      shopId: 's2',
      displayName: 'Invited Person',
      role: 'Manager',
      status: 'Active',
      version: 0,
    };
    acceptInvitation.mockReturnValue(of(membership));

    const { component } = setup('invitationId=i1&token=SECRET');
    component.onAccept();

    expect(acceptInvitation).toHaveBeenCalledWith('i1', 'SECRET');
    expect(component.accepted()).toEqual(membership);
    expect(component.error()).toBe('');

    component.onAccept();
    expect(acceptInvitation).toHaveBeenCalledTimes(1);
  });

  it('maps a withdrawn or expired invitation to its own message', () => {
    acceptInvitation.mockReturnValue(
      throwError(() => ({ error: { code: 'Users.InvitationNotAcceptable' } })),
    );

    const { component } = setup('invitationId=i1&token=SECRET');
    component.onAccept();

    expect(component.error()).toBe('users.invitationNotAcceptable');
  });

  it('keeps the invitation redeemable when the shop has no free seat', () => {
    const membership = {
      userId: 'u9',
      shopId: 's2',
      displayName: 'Invited Person',
      role: 'Staff',
      status: 'Active',
      version: 0,
    };
    acceptInvitation.mockReturnValueOnce(
      throwError(() => ({
        status: 409,
        error: { code: 'Licence.MemberCapacityReached', title: 'Licence.MemberCapacityReached' },
      })),
    );
    acceptInvitation.mockReturnValueOnce(of(membership));

    const { component } = setup('invitationId=i1&token=SECRET');
    component.onAccept();

    expect(component.error()).toBe('users.invitationShopFull');
    expect(component.ready()).toBe(true);
    expect(component.accepted()).toBeNull();
    expect(readPendingInvitation()).toEqual({ invitationId: 'i1', token: 'SECRET' });

    component.onAccept();
    expect(acceptInvitation).toHaveBeenCalledTimes(2);
    expect(component.accepted()).toEqual(membership);
    expect(component.error()).toBe('');
  });

  it('keeps the link usable when it is opened before signing in', () => {
    authService.session.set(null);

    const { component } = setup('invitationId=i1&token=SECRET&purpose=shop-invitation');

    expect(replaceState).toHaveBeenCalledWith('/invitations/accept');
    expect(component.error()).toBe('');
    expect(component.onboardingAction()).toBe('SignIn');
    expect(readPendingInvitation()).toEqual({ invitationId: 'i1', token: 'SECRET' });
  });

  it('picks the held link up again after the person signs in', () => {
    authService.session.set(null);
    setup('invitationId=i1&token=SECRET');
    TestBed.resetTestingModule();

    authService.session.set({ activeShopId: 's1' });
    acceptInvitation.mockReturnValue(
      of({ userId: 'u9', shopId: 's2', displayName: 'Invited', role: 'Manager', status: 'Active', version: 0 }),
    );

    const { component } = setup(null);
    expect(component.ready()).toBe(true);
    expect(component.error()).toBe('');

    component.onAccept();
    expect(acceptInvitation).toHaveBeenCalledWith('i1', 'SECRET');
    expect(readPendingInvitation()).toBeNull();
  });

  it('completes first-password onboarding and navigates straight into the invited shop', () => {
    authService.session.set(null);
    getInvitationOnboardingContext.mockReturnValue(of({ action: 'SetPassword' }));
    completeInvitationOnboarding.mockReturnValue(of({ activeShopId: 'shop-invited' }));

    const { component } = setup('invitationId=i-new&token=SECRET-NEW');
    expect(component.onboardingAction()).toBe('SetPassword');
    expect(component.ready()).toBe(true);

    component.onSetPassword('NewPassword123!');

    expect(completeInvitationOnboarding).toHaveBeenCalledWith('i-new', 'SECRET-NEW', 'NewPassword123!');
    expect(navigate).toHaveBeenCalledWith(['/']);
    expect(readPendingInvitation()).toBeNull();
    expect(component.ready()).toBe(false);
  });

  it('switches to SignIn branch while retaining the invite on Users.InvitationRequiresSignIn', () => {
    authService.session.set(null);
    getInvitationOnboardingContext.mockReturnValue(of({ action: 'SetPassword' }));
    completeInvitationOnboarding.mockReturnValue(
      throwError(() => ({ status: 409, error: { code: 'Users.InvitationRequiresSignIn' } })),
    );

    const { component } = setup('invitationId=i-race&token=SECRET-RACE');
    component.onSetPassword('NewPassword123!');

    expect(component.onboardingAction()).toBe('SignIn');
    expect(component.requiresSignInNotice()).toBe(true);
    expect(component.ready()).toBe(true);
    expect(readPendingInvitation()).toEqual({ invitationId: 'i-race', token: 'SECRET-RACE' });
  });

  it('keeps SetPassword onboarding retryable when shop member capacity is reached', () => {
    authService.session.set(null);
    getInvitationOnboardingContext.mockReturnValue(of({ action: 'SetPassword' }));
    completeInvitationOnboarding.mockReturnValue(
      throwError(() => ({ status: 409, error: { code: 'Licence.MemberCapacityReached' } })),
    );

    const { component } = setup('invitationId=i-full&token=SECRET-FULL');
    component.onSetPassword('NewPassword123!');

    expect(component.error()).toBe('users.invitationShopFull');
    expect(component.onboardingAction()).toBe('SetPassword');
    expect(component.ready()).toBe(true);
    expect(readPendingInvitation()).toEqual({ invitationId: 'i-full', token: 'SECRET-FULL' });
  });

  it('offers explicit sign-out for a mismatched active session on a SetPassword invite while keeping the invite', () => {
    authService.session.set({ activeShopId: 'other-shop' });
    getInvitationOnboardingContext.mockReturnValue(of({ action: 'SetPassword' }));

    const { component } = setup('invitationId=i-new&token=SECRET-NEW');
    expect(component.onboardingAction()).toBe('SetPassword');

    component.onSwitchAccountForSetPassword();
    expect(clearSession).toHaveBeenCalledTimes(1);
    expect(authService.session()).toBeNull();
    expect(component.onboardingAction()).toBe('SetPassword');
    expect(component.ready()).toBe(true);
    expect(readPendingInvitation()).toEqual({ invitationId: 'i-new', token: 'SECRET-NEW' });
  });

  it('handles a fresh link on an already-mounted route and ignores stale responses from the earlier link', () => {
    authService.session.set(null);
    const firstContext$ = new Subject<InvitationOnboardingContext>();
    const secondContext$ = new Subject<InvitationOnboardingContext>();
    getInvitationOnboardingContext
      .mockReturnValueOnce(firstContext$.asObservable())
      .mockReturnValueOnce(secondContext$.asObservable());

    const { component, fragment$ } = setup('invitationId=old&token=OLD');
    expect(component.checking()).toBe(true);

    // User opens a fresh invitation link while the first link's context request is still in flight.
    fragment$.next('invitationId=fresh&token=FRESH');
    expect(readPendingInvitation()).toEqual({ invitationId: 'fresh', token: 'FRESH' });

    // Stale answer from the old link arrives late and must be ignored.
    firstContext$.next({ action: 'SignIn' });
    firstContext$.complete();
    expect(component.onboardingAction()).toBeNull();

    // Fresh link's answer arrives and activates SetPassword.
    secondContext$.next({ action: 'SetPassword' });
    secondContext$.complete();
    expect(component.onboardingAction()).toBe('SetPassword');
    expect(component.ready()).toBe(true);
  });

  it('clears the held invite when the onboarding context reports unavailable', () => {
    authService.session.set(null);
    getInvitationOnboardingContext.mockReturnValue(
      throwError(() => ({ status: 400, error: { code: 'Users.InvitationOnboardingUnavailable' } })),
    );

    const { component } = setup('invitationId=dead&token=DEAD');

    expect(component.error()).toBe('users.invitationUnavailable');
    expect(component.ready()).toBe(false);
    expect(readPendingInvitation()).toBeNull();
  });

  it('renews the session on success so the new shop is usable at once', () => {
    acceptInvitation.mockReturnValue(
      of({ userId: 'u9', shopId: 's2', displayName: 'Invited', role: 'Manager', status: 'Active', version: 0 }),
    );

    const { component } = setup('invitationId=i1&token=SECRET');
    component.onAccept();

    expect(refreshAccessToken).toHaveBeenCalledTimes(1);
    expect(component.accepted()).not.toBeNull();
  });

  it('still reports success when the session renewal itself fails', () => {
    acceptInvitation.mockReturnValue(
      of({ userId: 'u9', shopId: 's2', displayName: 'Invited', role: 'Manager', status: 'Active', version: 0 }),
    );
    refreshAccessToken.mockReturnValue(throwError(() => new Error('offline')));

    const { component } = setup('invitationId=i1&token=SECRET');
    component.onAccept();

    expect(component.accepted()).not.toBeNull();
    expect(component.error()).toBe('');
  });
});
