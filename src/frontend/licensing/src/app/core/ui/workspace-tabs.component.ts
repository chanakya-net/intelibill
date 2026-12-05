import { ChangeDetectionStrategy, Component, ErrorHandler, computed, inject, input, output } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, NavigationEnd, Router, RouterLink, RouterLinkActive } from '@angular/router';
import { filter } from 'rxjs';

export interface WorkspaceTabItem {
  readonly id: string;
  readonly label: string;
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
  private readonly router = inject(Router);
  private readonly activatedRoute = inject(ActivatedRoute);
  private readonly errors = inject(ErrorHandler);
  private readonly navigation = toSignal(this.router.events.pipe(filter((event) => event instanceof NavigationEnd)));

  readonly tabs = input.required<readonly WorkspaceTabItem[]>();
  readonly ariaLabel = input.required<string>();
  readonly activeId = input<string | null>(null);
  readonly flush = input(false);
  readonly tabSelected = output<string>();

  protected readonly hasRoutes = computed(() => this.tabs().some((tab) => tab.route !== undefined));
  protected readonly compact = computed(() => this.tabs().length >= 4);
  protected readonly selectedId = computed(() => {
    const tabs = this.tabs();
    const explicit = tabs.find((tab) => tab.id === this.activeId());
    if (this.compact() && this.hasRoutes()) {
      this.navigation();
      const matches = tabs.filter((tab) => {
        const url = this.tabUrl(tab);
        return url && this.router.isActive(url, tab.exact ?? false);
      });
      return matches.find((tab) => tab === explicit)?.id ?? matches[0]?.id ?? explicit?.id ?? tabs[0]?.id ?? '';
    }
    return explicit?.id ?? tabs[0]?.id ?? '';
  });

  protected async selectSection(select: HTMLSelectElement): Promise<void> {
    const tab = this.tabs().find((item) => item.id === select.value);
    if (!tab) {
      return;
    }
    const url = this.tabUrl(tab);
    if (url) {
      try {
        await this.router.navigateByUrl(url);
      } catch (error) {
        this.errors.handleError(error);
      } finally {
        select.value = this.selectedId();
      }
    } else {
      this.tabSelected.emit(tab.id);
    }
  }

  private tabUrl(tab: WorkspaceTabItem) {
    if (tab.route === undefined) {
      return null;
    }
    const commands = typeof tab.route === 'string' ? [tab.route] : tab.route;
    return this.router.createUrlTree(commands, {
      relativeTo: this.activatedRoute,
      queryParams: tab.queryParams ?? null,
    });
  }
}
