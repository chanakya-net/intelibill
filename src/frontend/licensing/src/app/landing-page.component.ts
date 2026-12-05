import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { SESSION_PORT } from '@intelibill/api';
import { IbButtonDirective, IbTagComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideArrowRight, LucideClock, LucideDynamicIcon, LucideShield } from '@lucide/angular';

import { consoleNavGroups } from './console-navigation';
import { consoleWorkspaces } from './console-workspaces';
import { WorkspaceHeaderComponent } from './core/ui/workspace-header.component';
import { AdminSessionService } from './features/auth/admin-session.service';

@Component({
  selector: 'adm-landing-page',
  standalone: true,
  imports: [
    IbButtonDirective,
    IbTagComponent,
    LucideArrowRight,
    LucideClock,
    LucideDynamicIcon,
    LucideShield,
    RouterLink,
    TranslocoPipe,
    WorkspaceHeaderComponent,
  ],
  templateUrl: './landing-page.component.html',
  styleUrl: './landing-page.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LandingPageComponent {
  private readonly session = inject(SESSION_PORT);
  private readonly admin = inject(AdminSessionService);
  private readonly destroy = inject(DestroyRef);

  protected readonly authenticated = computed(() => this.session.state() === 'authenticated');
  protected readonly notice = this.admin.notice;
  protected readonly capabilities = this.session.capabilities;

  protected readonly workspaces = computed(() =>
    consoleWorkspaces(consoleNavGroups(this.capabilities())).map(({ id, labelKey, home }) => ({
      id,
      home,
      labelKey: id === 'accounts' ? home.landingLabelKey ?? home.labelKey : labelKey,
    })),
  );

  protected readonly grantSummaryKey = computed(() => {
    const count = this.capabilities().length;
    return count === 0 ? 'console.shell.noGrants' : count === 1 ? 'console.shell.oneGrant' : 'console.shell.grantCount';
  });

  /** A user action, so renewing here counts as activity; nothing renews in the background. */
  protected resume(): void {
    this.admin.check(true).pipe(takeUntilDestroyed(this.destroy)).subscribe();
  }
}
