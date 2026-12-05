import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LucideArrowLeft } from '@lucide/angular';

@Component({
  selector: 'adm-workspace-header',
  standalone: true,
  imports: [LucideArrowLeft, RouterLink],
  template: `
    <header class="adm-cmd-strip">
      <div class="adm-cmd-strip__copy">
        @if (backLink() && backLabel()) {
          <a class="adm-back-link" [routerLink]="backLink()" [queryParams]="backQueryParams()">
            <svg lucideArrowLeft [size]="14" aria-hidden="true" />
            <span>{{ backLabel() }}</span>
          </a>
        }
        <div class="adm-cmd-strip__title-row">
          <h1>{{ title() }}</h1>
          <ng-content select="[admHeaderBadges]" />
        </div>
        @if (description()) {
          <p class="adm-page-desc">{{ description() }}</p>
        }
      </div>
      <div class="adm-cmd-strip__actions">
        <ng-content select="[admHeaderActions]" />
      </div>
    </header>
  `,
  styles: `
    :host {
      display: block;
      min-width: 0;
    }

    .adm-cmd-strip__actions:empty {
      display: none;
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class WorkspaceHeaderComponent {
  readonly title = input.required<string>();
  readonly description = input<string>('');
  readonly backLink = input<string | readonly string[] | null>(null);
  readonly backQueryParams = input<Record<string, string | null | undefined> | null>(null);
  readonly backLabel = input<string>('');
}
