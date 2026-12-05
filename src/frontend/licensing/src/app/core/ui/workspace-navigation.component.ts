import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import { type IsActiveMatchOptions, RouterLink, RouterLinkActive } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideChevronDown, LucideDynamicIcon } from '@lucide/angular';

import type { ConsoleWorkspace } from '../../console-workspaces';

@Component({
  selector: 'adm-workspace-navigation',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [LucideChevronDown, LucideDynamicIcon, RouterLink, RouterLinkActive, TranslocoPipe],
  templateUrl: './workspace-navigation.component.html',
  styleUrl: './workspace-navigation.component.css',
})
export class WorkspaceNavigationComponent {
  readonly workspaces = input.required<readonly ConsoleWorkspace[]>();
  readonly url = input.required<string>();
  readonly collapsed = input(false);
  readonly navigate = output<void>();
  readonly expandRail = output<void>();

  protected readonly matchPage: IsActiveMatchOptions = {
    paths: 'exact', queryParams: 'ignored', matrixParams: 'ignored', fragment: 'ignored',
  };
  private readonly accountsOpen = signal(false);
  protected readonly showChildren = computed(() => this.accountsOpen() && !this.collapsed());
  protected readonly entries = computed(() => {
    const path = this.url().split(/[?#;]/, 1)[0];
    return this.workspaces().map(workspace => ({
      ...workspace,
      active: workspace.paths.some(prefix => path === prefix || path.startsWith(prefix + '/')),
    }));
  });

  protected toggleAccounts(): void {
    if (this.collapsed()) {
      this.expandRail.emit();
      this.accountsOpen.set(true);
      return;
    }
    this.accountsOpen.update(open => !open);
  }
}
