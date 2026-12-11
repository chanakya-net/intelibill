import {
  type ElementRef,
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import {
  IbButtonDirective,
  IbCardComponent,
  IbErrorBannerComponent,
  IbKbdComponent,
  type IbKpiItem,
  IbKpiStripComponent,
  IbPageHeaderComponent,
  IbShortcutRegistryService,
} from '@intelibill/ui';
import { LucidePlus, LucideRefreshCw, LucideSearch } from '@lucide/angular';
import { merge, startWith } from 'rxjs';

import { DefinitionAccessNoticeComponent } from '../../billing/status/definition-access-notice.component';
import { OperatingAccessHintService } from '../../billing/status/operating-access-hint.service';
import { ShopPermissionsService } from '../../../core/layout/shop-permissions.service';
import {
  normalizeServiceCatalogResponse,
  type Service,
  type ServiceStatusFilter,
  type ServiceSummary,
} from '../services/service.models';
import { ServiceService } from '../services/service.service';
import { GstGapChipsComponent } from '../../../shared/gst/gst-gap-chips.component';
import {
  EMPTY_GST_GAP_COUNTS,
  type GstCatalogueGap,
  type GstGapCounts,
  parseGstCatalogueGap,
} from '../../../shared/gst/gst-supply-class';
import { ShopGstCatalogueContextService } from '../../../shared/gst/shop-gst-catalogue-context.service';
import { AddServiceOverlayComponent } from '../components/add-service-overlay.component';
import { EditServiceOverlayComponent } from '../components/edit-service-overlay.component';
import { ServicesTableComponent } from '../components/services-table.component';

interface StatusOption {
  readonly label: string;
  readonly value: ServiceStatusFilter;
}

const STATUS_FILTER_KEYS: readonly { labelKey: string; value: ServiceStatusFilter }[] = [
  { labelKey: 'common.all', value: 'all' },
  { labelKey: 'services.active', value: 'active' },
  { labelKey: 'services.inactive', value: 'inactive' },
];

const rupeeFormatter = new Intl.NumberFormat('en-IN', {
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});

@Component({
  selector: 'app-services-page',
  standalone: true,
  imports: [
    DefinitionAccessNoticeComponent,
    IbButtonDirective,
    IbCardComponent,
    IbErrorBannerComponent,
    IbKbdComponent,
    IbKpiStripComponent,
    IbPageHeaderComponent,
    LucidePlus,
    LucideRefreshCw,
    LucideSearch,
    AddServiceOverlayComponent,
    EditServiceOverlayComponent,
    GstGapChipsComponent,
    ServicesTableComponent,
    TranslocoPipe,
  ],
  templateUrl: './services-page.component.html',
  styleUrl: './services-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ServicesPageComponent {
  readonly definitionAccess = inject(OperatingAccessHintService);
  readonly gstContext = inject(ShopGstCatalogueContextService);
  private readonly serviceService = inject(ServiceService);
  private readonly permissions = inject(ShopPermissionsService);
  private readonly route = inject(ActivatedRoute, { optional: true });
  private readonly router = inject(Router, { optional: true });
  private readonly transloco = inject(TranslocoService);
  private readonly shortcuts = inject(IbShortcutRegistryService);
  private readonly destroyRef = inject(DestroyRef);

  readonly searchInput = viewChild<ElementRef<HTMLInputElement>>('searchInput');

  private readonly translationsChanged = toSignal(
    merge(this.transloco.langChanges$, this.transloco.events$).pipe(startWith(null)),
    { initialValue: null },
  );

  readonly searchValue = signal('');
  readonly statusFilter = signal<ServiceStatusFilter>('all');
  readonly gstGapFilter = signal<GstCatalogueGap | null>(
    parseGstCatalogueGap(this.route?.snapshot.queryParamMap.get('gstGap')),
  );
  readonly pageNumber = signal(1);
  readonly pageSize = signal(20);
  readonly services = signal<readonly Service[]>([]);
  readonly gstGaps = signal<GstGapCounts>(EMPTY_GST_GAP_COUNTS);
  readonly isLoading = signal(false);
  readonly loadErrorMessage = signal('');
  readonly actionErrorMessage = signal('');
  readonly isMutating = signal(false);
  readonly showAddOverlay = signal(false);
  readonly editingService = signal<Service | null>(null);

  readonly canManageServices = this.permissions.canManageServices;

  readonly statusOptions = computed<StatusOption[]>(() => {
    this.translationsChanged();
    return STATUS_FILTER_KEYS.map(({ labelKey, value }) => ({
      label: this.transloco.translate(labelKey),
      value,
    }));
  });

  readonly filteredServices = computed(() => {
    const services = this.services();
    const filter = this.statusFilter();
    if (filter === 'active') {
      return services.filter((service) => service.isActive);
    }
    if (filter === 'inactive') {
      return services.filter((service) => !service.isActive);
    }
    return services;
  });

  readonly pagedServices = computed(() => {
    const start = (this.pageNumber() - 1) * this.pageSize();
    return this.filteredServices().slice(start, start + this.pageSize());
  });

  readonly summary = computed<ServiceSummary>(() => {
    const filtered = this.filteredServices();
    return {
      totalServices: filtered.length,
      activeServices: filtered.filter((service) => service.isActive).length,
      inactiveServices: filtered.filter((service) => !service.isActive).length,
      totalValue: filtered.reduce((sum, service) => sum + service.price, 0),
    };
  });

  readonly kpiItems = computed<readonly IbKpiItem[]>(() => {
    this.translationsChanged();
    const s = this.summary();
    const currency = this.transloco.translate('common.currencySymbol');
    return [
      {
        id: 'total',
        label: this.transloco.translate('services.totalServices'),
        value: String(s.totalServices),
        tone: 'primary',
      },
      {
        id: 'active',
        label: this.transloco.translate('services.activeServices'),
        value: String(s.activeServices),
        tone: 'success',
      },
      {
        id: 'inactive',
        label: this.transloco.translate('services.inactiveServices'),
        value: String(s.inactiveServices),
        tone: s.inactiveServices > 0 ? 'warn' : 'neutral',
      },
      {
        id: 'value',
        label: this.transloco.translate('services.totalValue'),
        value: `${currency}${rupeeFormatter.format(s.totalValue)}`,
        tone: 'neutral',
      },
    ];
  });

  readonly footerStart = computed(() => {
    const total = this.filteredServices().length;
    if (total === 0) {
      return 0;
    }
    return (this.pageNumber() - 1) * this.pageSize() + 1;
  });

  readonly footerEnd = computed(() => {
    const total = this.filteredServices().length;
    if (total === 0) {
      return 0;
    }
    const end = this.pageNumber() * this.pageSize();
    return end > total ? total : end;
  });

  private searchTimeout: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    this.registerShortcuts();
    this.destroyRef.onDestroy(() => {
      if (this.searchTimeout) {
        clearTimeout(this.searchTimeout);
      }
    });
    this.loadServices();
  }

  loadServices(): void {
    this.isLoading.set(true);
    this.loadErrorMessage.set('');
    const gstGap = this.gstGapFilter();

    this.serviceService
      .getServices({
        search: this.searchValue(),
        includeInactive: this.statusFilter() !== 'active',
        ...(gstGap ? { gstGap } : {}),
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (response) => {
          const catalog = normalizeServiceCatalogResponse(response);
          this.services.set(catalog.services);
          this.gstGaps.set(catalog.gstGaps);
          this.isLoading.set(false);
          this.pageNumber.set(1);
        },
        error: () => {
          this.loadErrorMessage.set('services.loadFailed');
          this.isLoading.set(false);
        },
      });
  }

  onGstGapChange(gstGap: GstCatalogueGap | null): void {
    this.gstGapFilter.set(gstGap);
    this.pageNumber.set(1);
    void this.router?.navigate([], {
      relativeTo: this.route ?? undefined,
      queryParams: { gstGap: gstGap ?? null },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
    this.loadServices();
  }

  onSearchInput(event: Event): void {
    const target = event.target as HTMLInputElement | null;
    this.onSearchChange(target?.value ?? '');
  }

  onSearchChange(value: string): void {
    this.searchValue.set(value);
    if (this.searchTimeout) {
      clearTimeout(this.searchTimeout);
    }

    this.searchTimeout = setTimeout(() => {
      this.pageNumber.set(1);
      this.loadServices();
    }, 280);
  }

  onStatusFilterChange(statusFilter: ServiceStatusFilter): void {
    this.statusFilter.set(statusFilter);
    this.pageNumber.set(1);
    this.loadServices();
  }

  onTablePageChange(event: { page: number; rows: number }): void {
    this.pageNumber.set(event.page);
    this.pageSize.set(event.rows);
  }

  onOpenAddService(): void {
    if (!this.canManageServices() || this.definitionAccess.blockingMessage()) {
      return;
    }
    this.actionErrorMessage.set('');
    this.showAddOverlay.set(true);
  }

  onCloseAddService(): void {
    this.showAddOverlay.set(false);
  }

  onOpenEditService(service: Service): void {
    if (!this.canManageServices()) {
      return;
    }
    this.actionErrorMessage.set('');
    this.editingService.set(service);
  }

  onCloseEditService(): void {
    this.editingService.set(null);
  }

  onServiceSaved(): void {
    this.showAddOverlay.set(false);
    this.editingService.set(null);
    this.loadServices();
  }

  onToggleService(service: Service): void {
    if (!this.canManageServices()) {
      return;
    }

    this.isMutating.set(true);
    this.actionErrorMessage.set('');

    const request = service.isActive
      ? this.serviceService.deactivateService(service.serviceId)
      : this.serviceService.activateService(service.serviceId);

    request.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.isMutating.set(false);
        this.loadServices();
      },
      error: () => {
        this.actionErrorMessage.set('services.toggleFailed');
        this.isMutating.set(false);
      },
    });
  }

  private registerShortcuts(): void {
    const group = this.transloco.translate('shell.shortcutGroups.screen');
    this.shortcuts.registerMany(
      [
        {
          id: 'services-search',
          keys: '/',
          displayKeys: ['/'],
          label: this.transloco.translate('common.search'),
          group,
          run: () => this.searchInput()?.nativeElement.focus(),
        },
        {
          id: 'services-add',
          keys: 'n',
          displayKeys: ['N'],
          label: this.transloco.translate('services.addService'),
          group,
          enabled: () => this.canManageServices() && !this.definitionAccess.blockingMessage(),
          run: () => this.onOpenAddService(),
        },
        {
          id: 'services-refresh',
          keys: 'r',
          displayKeys: ['R'],
          label: this.transloco.translate('sales.offlineReconciliation.refresh'),
          group,
          run: () => this.loadServices(),
        },
      ],
      this.destroyRef,
    );
  }
}
