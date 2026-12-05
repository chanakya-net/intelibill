import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';

export interface WorkspaceTabItem {
  readonly id: string;
  readonly label: string;
  readonly purpose?: string;
  readonly route?: string | readonly string[];
  readonly queryParams?: Record<string, string | null | undefined>;
  readonly exact?: boolean;
  readonly count?: number | null;
}

@Component({
  selector: 'adm-workspace-tabs',
  standalone: true,
  imports: [RouterLink, RouterLinkActive],
  templateUrl: './workspace-tabs.component.html',
  styleUrl: './workspace-tabs.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class WorkspaceTabsComponent {
  readonly tabs = input.required<readonly WorkspaceTabItem[]>();
  readonly ariaLabel = input.required<string>();
  readonly activeId = input<string | null>(null);
  readonly purpose = input<string>('');
  readonly flush = input(false);
  readonly tabSelected = output<string>();

  protected readonly hasRoutes = computed(() => this.tabs().some((tab) => tab.route !== undefined));

  protected readonly resolvedPurpose = computed(() => {
    const explicit = this.purpose().trim();
    if (explicit) {
      return explicit;
    }
    const active = this.activeId();
    if (!active) {
      return '';
    }
    return this.tabs().find((tab) => tab.id === active)?.purpose ?? '';
  });
}
