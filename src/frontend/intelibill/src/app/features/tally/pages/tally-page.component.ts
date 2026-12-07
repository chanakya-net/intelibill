import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import {
  IbButtonDirective,
  IbErrorBannerComponent,
  IbPageHeaderComponent,
  IbSegmentedControlComponent,
  IbTagComponent,
  type IbSegmentedOption,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import {
  LucideAlertTriangle,
  LucideCheckCircle2,
  LucideInfo,
  LucideSettings,
} from '@lucide/angular';

import { ShopPermissionsService } from '../../../core/layout/shop-permissions.service';
import { PageSkeletonComponent } from '../../../shared/components/page-skeleton/page-skeleton.component';
import { TallyExportPanelComponent } from '../components/tally-export-panel.component';
import { TallyHistoryTableComponent } from '../components/tally-history-table.component';
import { TallyLedgerMappingTableComponent } from '../components/tally-ledger-mapping-table.component';
import { TallyProfileFormComponent } from '../components/tally-profile-form.component';
import { TallyWorkspaceService, type TallyTab } from '../services/tally-workspace.service';

const TABS: readonly TallyTab[] = ['export', 'history', 'settings'];

@Component({
  selector: 'app-tally-page',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    IbButtonDirective,
    IbErrorBannerComponent,
    IbPageHeaderComponent,
    IbSegmentedControlComponent,
    IbTagComponent,
    LucideAlertTriangle,
    LucideCheckCircle2,
    LucideInfo,
    LucideSettings,
    PageSkeletonComponent,
    TallyExportPanelComponent,
    TallyHistoryTableComponent,
    TallyLedgerMappingTableComponent,
    TallyProfileFormComponent,
    TranslocoPipe,
  ],
  providers: [TallyWorkspaceService],
  templateUrl: './tally-page.component.html',
  styleUrl: './tally-page.component.scss',
})
export class TallyPageComponent {
  protected readonly workspace = inject(TallyWorkspaceService);
  protected readonly canEdit = inject(ShopPermissionsService).isOwnerOfActiveShop;
  private readonly transloco = inject(TranslocoService);
  private readonly language = toSignal(this.transloco.langChanges$, {
    initialValue: this.transloco.getActiveLang(),
  });

  protected readonly tabs = computed<readonly IbSegmentedOption<TallyTab>[]>(() => {
    const language = this.language();
    return TABS.map((value) => ({
      value,
      label: this.transloco.translate('tally.tabs.' + value, {}, language),
    }));
  });

  protected readonly scope = computed(() => {
    const owner = this.workspace.scope();
    return owner ? [owner] : [];
  });

  protected readonly profile = computed(() =>
    this.workspace.profile.hasValue() ? this.workspace.profile.value() : null,
  );
  protected readonly history = computed(() =>
    this.workspace.history.hasValue() ? this.workspace.history.value() : null,
  );
  protected readonly sources = computed(() =>
    this.workspace.mappingSources.hasValue() ? this.workspace.mappingSources.value() : null,
  );
  protected readonly ready = computed(() => !!this.profile()?.companyName);
  protected readonly profileError = computed(() =>
    this.workspace.errorFor(this.workspace.profile.error()),
  );
  protected readonly historyError = computed(() =>
    this.workspace.errorFor(this.workspace.history.error()),
  );
  protected readonly sourcesError = computed(() =>
    this.workspace.errorFor(this.workspace.mappingSources.error()),
  );
  protected readonly operationRetry = computed(() =>
    this.workspace.operation().error?.messageKey === 'apiErrors.tallyVersionConflict'
      ? 'tally.profile.reload'
      : '',
  );

  constructor() {
    if (inject(ActivatedRoute).snapshot.queryParamMap.get('tab') === 'settings') {
      this.workspace.selectTab('settings');
    }
  }
}
