import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { SESSION_PORT } from '@intelibill/api';
import { IbButtonDirective, IbKbdComponent, IbTagComponent } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import {
  LucideArrowLeftRight,
  LucideArrowRight,
  LucideBan,
  LucideBuilding,
  LucideCircleCheck,
  LucideClock,
  LucideFileText,
  LucideHistory,
  LucideKeyRound,
  LucideMail,
  LucideMonitor,
  LucideRefreshCw,
  LucideShield,
  LucideSmartphone,
  LucideTags,
  LucideUndo2,
  LucideUsers,
  LucideWallet,
} from '@lucide/angular';

import { ADMIN_NOTIFICATION_LANGUAGES, injectAdminLanguage } from './core/i18n/admin-languages';
import { adminGrants, manageAdminAccess, type AdminGrant } from './features/admin-users/admin-capabilities-api.service';
import { statusReaders } from './features/accounts/account-status-api.service';
import { devicePermitReaders } from './features/accounts/device-permit-api.service';
import { identityAuditCapability } from './features/audit/admin-audit-api.service';
import { AdminSessionService } from './features/auth/admin-session.service';
import { licensingManager } from './features/catalogue/catalogue-api.service';

const invitationCapability = 'admin.invitations.manage';
const recoveryCapability = 'admin.recovery.review';

@Component({
  selector: 'adm-landing-page',
  imports: [
    IbButtonDirective,
    IbKbdComponent,
    IbTagComponent,
    LucideArrowLeftRight,
    LucideArrowRight,
    LucideBan,
    LucideBuilding,
    LucideCircleCheck,
    LucideClock,
    LucideFileText,
    LucideHistory,
    LucideKeyRound,
    LucideMail,
    LucideMonitor,
    LucideRefreshCw,
    LucideShield,
    LucideSmartphone,
    LucideTags,
    LucideUndo2,
    LucideUsers,
    LucideWallet,
    RouterLink,
    TranslocoPipe,
  ],
  templateUrl: './landing-page.component.html',
  styleUrl: './landing-page.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LandingPageComponent {
  private readonly session = inject(SESSION_PORT);
  private readonly admin = inject(AdminSessionService);
  private readonly destroy = inject(DestroyRef);
  private readonly transloco = inject(TranslocoService);
  protected readonly languages = ADMIN_NOTIFICATION_LANGUAGES;
  protected readonly language = injectAdminLanguage();
  protected readonly authenticated = computed(() => this.session.state() === 'authenticated');
  protected readonly notice = this.admin.notice;
  protected readonly capabilities = this.session.capabilities;
  protected readonly invitationCapability = invitationCapability;
  protected readonly auditCapability = identityAuditCapability;
  protected readonly recoveryCapability = recoveryCapability;
  protected readonly accessManagementCapability = manageAdminAccess;
  protected readonly licensingManager = licensingManager;
  protected readonly accountsShortcut = ['Alt', 'A'] as const;
  protected readonly auditShortcut = ['Alt', 'L'] as const;
  protected readonly paymentsShortcut = ['Alt', 'P'] as const;
  protected readonly catalogueShortcut = ['Alt', 'C'] as const;

  protected readonly canReadStatus = computed(() =>
    this.capabilities().some((grant) => (statusReaders as readonly string[]).includes(grant)),
  );
  protected readonly canReadDevicePermitsOnly = computed(
    () =>
      !this.canReadStatus() &&
      this.capabilities().some((grant) => (devicePermitReaders as readonly string[]).includes(grant)),
  );

  protected readonly grantSummaryKey = computed(() => {
    const count = this.capabilities().length;
    return count === 0 ? 'console.shell.noGrants' : count === 1 ? 'console.shell.oneGrant' : 'console.shell.grantCount';
  });

  protected onLanguageChange(event: Event): void {
    this.transloco.setActiveLang((event.target as HTMLSelectElement).value);
  }

  protected capabilityLabel(capability: string): string {
    return adminGrants[capability as AdminGrant] ?? capability;
  }

  /** A user action, so renewing here counts as activity; nothing renews in the background. */
  protected resume(): void {
    this.admin.check(true).pipe(takeUntilDestroyed(this.destroy)).subscribe();
  }
}
