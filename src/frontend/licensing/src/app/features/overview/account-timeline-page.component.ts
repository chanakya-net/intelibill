import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';
import { map } from 'rxjs';
import { WorkspaceHeaderComponent } from '../../core/ui/workspace-header.component';
import { AdminSessionService } from '../auth/admin-session.service';
import { AdminRecordPickerComponent } from '../lookups/admin-record-picker.component';
import { reportingReaders } from './access-reporting-api.service';
import { AccountTimelinePanelComponent } from './account-timeline-panel.component';

export { paymentLink, refundLink, timelineLinks, workflowLinks, type WorkflowLink } from './account-timeline-links';

const uuid = /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;

/**
 * Standalone Account Access Timeline route wrapper with Option 2 Command Strip header,
 * inline account switcher, preserved ?account= back-link, and clearable shop filter.
 */
@Component({
  selector: 'adm-account-timeline-page',
  imports: [
    WorkspaceHeaderComponent,
    AdminRecordPickerComponent,
    AccountTimelinePanelComponent,
    TranslocoPipe,
  ],
  templateUrl: './account-timeline-page.component.html',
  styleUrls: ['../form-page.css', './account-timeline-page.component.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AccountTimelinePageComponent {
  private readonly session = inject(AdminSessionService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);

  private readonly params = toSignal(
    this.route.paramMap.pipe(map((value) => value.get('accountId') ?? '')),
    { initialValue: '' },
  );
  private readonly queries = toSignal(
    this.route.queryParamMap.pipe(map((value) => value.get('shop'))),
    { initialValue: null },
  );

  protected readonly shop = computed(() => {
    const raw = this.queries();
    return raw && uuid.test(raw) ? raw.toLowerCase() : null;
  });
  protected readonly account = computed(() => {
    const raw = this.params();
    return uuid.test(raw) && (this.queries() === null || this.shop() !== null) ? raw.toLowerCase() : null;
  });
  protected readonly mayRead = computed(
    () =>
      this.session.state() === 'authenticated' &&
      this.session.capabilities().some((grant) => (reportingReaders as readonly string[]).includes(grant)),
  );
  protected readonly backQueryParams = computed(() => {
    const id = this.account();
    return id ? { account: id } : null;
  });

  protected switchAccount(accountId: string | null): void {
    const clean = accountId?.trim().toLowerCase() ?? '';
    if (!uuid.test(clean) || clean === this.account()) {
      return;
    }
    void this.router.navigate(['/accounts', clean, 'timeline']);
  }

  protected clearShopFilter(): void {
    const id = this.account();
    if (!id) {
      return;
    }
    void this.router.navigate(['/accounts', id, 'timeline']);
  }
}
