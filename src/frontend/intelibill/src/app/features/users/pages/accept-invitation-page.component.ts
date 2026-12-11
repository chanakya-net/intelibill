import { Location } from '@angular/common';
import { type OnInit, ChangeDetectionStrategy, Component, DestroyRef, inject, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { IbButtonDirective, IbThemeToggleComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideArrowRight, LucideCircleCheck, LucideMail, LucideShieldCheck } from '@lucide/angular';
import { Subject, catchError, finalize, map, of, switchMap } from 'rxjs';

import type { ApiErrorPayload } from '../../../core/auth/auth.models';
import { AuthService } from '../../../core/auth/auth.service';
import {
  type PendingInvitation,
  clearPendingInvitation,
  parseInvitationFragment,
  readPendingInvitation,
  storePendingInvitation,
} from '../../../core/auth/pending-invitation';
import { AuthKitStylesComponent } from '../../../shared/styles/ui-kit/auth-kit-styles.component';
import { InvitationSetPasswordFormComponent } from '../components/invitation-set-password-form.component';
import { type InvitationOnboardingAction, type Membership, UserAccountService } from '../services/user-account.service';

type LinkCheckRequest = { readonly link: PendingInvitation; readonly generation: number };

/**
 * Redeems a shop invitation either by setting a first password for a pending invited account or
 * from an existing account's signed-in session.
 *
 * The page never reveals the shop, role, or email before activation or acceptance succeeds.
 */
@Component({
  selector: 'app-accept-invitation-page',
  standalone: true,
  imports: [
    AuthKitStylesComponent,
    InvitationSetPasswordFormComponent,
    RouterLink,
    TranslocoPipe,
    IbButtonDirective,
    IbThemeToggleComponent,
    LucideArrowRight,
    LucideCircleCheck,
    LucideMail,
    LucideShieldCheck,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './accept-invitation-page.component.html',
  styleUrl: './accept-invitation-page.component.scss',
})
export class AcceptInvitationPageComponent implements OnInit {
  private readonly route = inject(ActivatedRoute);
  private readonly location = inject(Location);
  private readonly router = inject(Router);
  private readonly users = inject(UserAccountService);
  private readonly destroyRef = inject(DestroyRef);
  readonly auth = inject(AuthService);

  private readonly passwordForm = viewChild(InvitationSetPasswordFormComponent);
  private readonly linkChecks$ = new Subject<LinkCheckRequest>();

  private invitationId: string | null = null;
  private token: string | null = null;
  private linkGeneration = 0;

  readonly checking = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly accepted = signal<Membership | null>(null);
  readonly onboardingAction = signal<InvitationOnboardingAction | null>(null);
  readonly requiresSignInNotice = signal(false);
  readonly wrongAccount = signal(false);

  /** True once a usable link is in hand; the token itself is never rendered. */
  readonly ready = signal(false);

  ngOnInit(): void {
    this.linkChecks$
      .pipe(
        switchMap(({ link, generation }) => {
          this.checking.set(true);
          return this.users.getInvitationOnboardingContext(link.invitationId, link.token).pipe(
            map((context) => ({ ok: true as const, context, generation })),
            catchError((response: { error?: ApiErrorPayload }) =>
              of({ ok: false as const, error: response?.error, generation }),
            ),
            finalize(() => {
              if (generation === this.linkGeneration) {
                this.checking.set(false);
              }
            }),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((outcome) => {
        if (outcome.generation !== this.linkGeneration) {
          return;
        }
        if (outcome.ok) {
          this.onboardingAction.set(outcome.context.action);
          this.ready.set(true);
          return;
        }
        this.handleContextError(outcome.error);
      });

    const fragment$ = this.route.fragment ?? of(this.route.snapshot.fragment);
    fragment$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((fragment) => {
      this.loadFragment(fragment);
    });
  }

  onSetPassword(password: string): void {
    if (this.busy() || !this.invitationId || !this.token) {
      return;
    }

    const generation = this.linkGeneration;
    this.error.set('');
    this.busy.set(true);

    this.auth
      .completeInvitationOnboarding(this.invitationId, this.token, password)
      .pipe(
        finalize(() => {
          if (generation === this.linkGeneration) {
            this.busy.set(false);
            this.passwordForm()?.reset();
          }
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: () => {
          if (generation !== this.linkGeneration) {
            return;
          }
          this.clearActiveLink();
          void this.router.navigate(['/']);
        },
        error: (response: { error?: ApiErrorPayload }) => {
          if (generation !== this.linkGeneration) {
            return;
          }
          this.handleSetPasswordError(response?.error);
        },
      });
  }

  onAccept(): void {
    if (this.busy() || !this.invitationId || !this.token) {
      return;
    }

    const generation = this.linkGeneration;
    this.error.set('');
    this.wrongAccount.set(false);
    this.busy.set(true);

    this.users
      .acceptInvitation(this.invitationId, this.token)
      .pipe(
        switchMap((membership) =>
          this.auth.refreshAccessToken().pipe(
            catchError(() => of(null)),
            map(() => membership),
          ),
        ),
        finalize(() => {
          if (generation === this.linkGeneration) {
            this.busy.set(false);
          }
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (membership) => {
          if (generation !== this.linkGeneration) {
            return;
          }
          this.accepted.set(membership);
          this.clearActiveLink();
        },
        error: (response: { error?: ApiErrorPayload }) => {
          if (generation !== this.linkGeneration) {
            return;
          }
          const code = errorCode(response?.error);
          this.wrongAccount.set(code === 'Users.InvitationWrongAccount');
          this.error.set(acceptInvitationError(response?.error));
        },
      });
  }

  onSwitchAccountForSetPassword(): void {
    this.error.set('');
    this.auth.clearSession();
  }

  onSwitchAccountForSignIn(): void {
    this.error.set('');
    this.wrongAccount.set(false);
    this.auth.clearSession();
    void this.router.navigate(['/login']);
  }

  onContinue(): void {
    void this.router.navigate(['/']);
  }

  private loadFragment(fragment: string | null): void {
    this.linkGeneration += 1;
    const generation = this.linkGeneration;
    this.resetViewState();

    // Strip the single-use token from the address bar immediately while holding it in sessionStorage
    // for this tab so sign-in or account switching preserves the invitation.
    const hasFragment = typeof fragment === 'string' && fragment.length > 0;
    const link = hasFragment ? parseInvitationFragment(fragment) : readPendingInvitation();
    this.location.replaceState('/invitations/accept');

    if (link === null) {
      this.invitationId = null;
      this.token = null;
      this.error.set('users.invitationLinkInvalid');
      return;
    }

    this.invitationId = link.invitationId;
    this.token = link.token;
    storePendingInvitation(link);
    this.linkChecks$.next({ link, generation });
  }

  private handleContextError(payload: ApiErrorPayload | undefined): void {
    if (errorCode(payload) === 'Users.InvitationOnboardingUnavailable') {
      this.clearActiveLink();
    }
    this.error.set('users.invitationUnavailable');
  }

  private handleSetPasswordError(payload: ApiErrorPayload | undefined): void {
    const code = errorCode(payload);
    if (code === 'Users.InvitationRequiresSignIn') {
      this.onboardingAction.set('SignIn');
      this.requiresSignInNotice.set(true);
      this.error.set('');
      return;
    }
    if (code === 'Licence.MemberCapacityReached') {
      this.error.set('users.invitationShopFull');
      return;
    }
    if (code === 'Users.InvitationOnboardingUnavailable') {
      this.clearActiveLink();
      this.error.set('users.invitationUnavailable');
      return;
    }
    this.error.set('users.invitationUnavailable');
  }

  private resetViewState(): void {
    this.checking.set(false);
    this.busy.set(false);
    this.error.set('');
    this.accepted.set(null);
    this.onboardingAction.set(null);
    this.requiresSignInNotice.set(false);
    this.wrongAccount.set(false);
    this.ready.set(false);
    this.passwordForm()?.reset();
  }

  private clearActiveLink(): void {
    this.invitationId = null;
    this.token = null;
    this.ready.set(false);
    clearPendingInvitation();
  }
}

const ACCEPT_INVITATION_ERRORS: Readonly<Record<string, string>> = {
  'Users.InvitationWrongAccount': 'users.invitationWrongAccount',
  'Users.InvitationRequiresVerifiedEmail': 'users.invitationRequiresVerifiedEmail',
  'Users.InvitationNotAcceptable': 'users.invitationNotAcceptable',
  'Users.InvitationNotFound': 'users.invitationNotFound',
  'Licence.MemberCapacityReached': 'users.invitationShopFull',
};

function errorCode(error: ApiErrorPayload | undefined): string {
  return error?.code ?? error?.title ?? '';
}

function acceptInvitationError(error: ApiErrorPayload | undefined): string {
  return ACCEPT_INVITATION_ERRORS[errorCode(error)] ?? 'users.invitationUnavailable';
}
