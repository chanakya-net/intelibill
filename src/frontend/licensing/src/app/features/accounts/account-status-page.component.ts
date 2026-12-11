import {
  ChangeDetectionStrategy, Component, DestroyRef, ElementRef, Injector, computed, effect, inject, signal,
  untracked, viewChild,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { SESSION_PORT } from '@intelibill/api';
import { IbButtonDirective, IbShortcutRegistryService } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucideArrowRight, LucideRefreshCw } from '@lucide/angular';
import { injectAdminLanguage, injectAdminTranslations } from '../../core/i18n/admin-languages';
import { injectFinanceUpdates } from '../../core/live/admin-finance-live';
import { WorkspaceHeaderComponent } from '../../core/ui/workspace-header.component';
import { WorkspaceTabsComponent } from '../../core/ui/workspace-tabs.component';
import { NotificationPreviewComponent } from '../notifications/notification-preview.component';
import { AccountTimelinePanelComponent } from '../overview/account-timeline-panel.component';
import {
  AccountLinkedAttentionComponent, type LinkedAttentionTarget, type LinkedBannerState,
} from './account-linked-attention.component';
import { AccountMasterListComponent, type AccountDirectoryRow } from './account-master-list.component';
import { AccountStatusApi, statusReaders } from './account-status-api.service';
import { AccountStatusReader } from './account-status-reader';
import { AccountTermsPanelComponent } from './account-terms-panel.component';
import {
  type AccountTabId, buildAccountTabs, isAccountTabId, resolveAccountTab,
} from './account-workbench-tabs';
import { ComplimentaryGrantComponent } from './complimentary-grant.component';
import { devicePermitReaders } from './device-permit-api.service';
import { DevicePermitPanelComponent } from './device-permit-panel.component';
import { accountUuidPattern, parseAccountQueryLink, type LinkedFocus, type ParsedAccountLink } from './linked-attention-link';
import { TrialExtensionComponent } from './trial-extension.component';

/**
 * Option 2 Split Master-Detail workbench for Account Access Status & Device Permits.
 * Syncs ?account= and ?tab= to the URL, respects ?focus=grant|trial|capacity, and preserves
 * read-only Security Administrator device-permits-only scope.
 */
@Component({
  selector: 'adm-account-status-page',
  imports: [
    WorkspaceHeaderComponent, WorkspaceTabsComponent, AccountMasterListComponent,
    AccountLinkedAttentionComponent, AccountTermsPanelComponent, AccountTimelinePanelComponent,
    ComplimentaryGrantComponent, TrialExtensionComponent, DevicePermitPanelComponent,
    NotificationPreviewComponent, TranslocoPipe, IbButtonDirective,
    LucideArrowRight, LucideRefreshCw, RouterLink,
  ],
  templateUrl: './account-status-page.component.html',
  styleUrls: ['../form-page.css', './account-status-page.component.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(window:focus)': 'revalidate()', '(document:visibilitychange)': 'revalidate()' },
})
export class AccountStatusPageComponent {
  private readonly finance = injectFinanceUpdates();
  private readonly route = inject(ActivatedRoute, { optional: true });
  private readonly router = inject(Router, { optional: true });
  private readonly session = inject(SESSION_PORT);
  private readonly transloco = inject(TranslocoService);
  private readonly shortcuts = inject(IbShortcutRegistryService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly masterList = viewChild<AccountMasterListComponent>('masterListEl');
  private readonly reader = new AccountStatusReader(
    inject(AccountStatusApi),
    this.destroyRef,
    inject<ElementRef<HTMLElement>>(ElementRef),
    inject(Injector),
  );

  protected readonly language = injectAdminLanguage();
  protected readonly mayRead = computed(() =>
    this.session.state() === 'authenticated'
    && this.session.capabilities().some((grant) => (statusReaders as readonly string[]).includes(grant)),
  );
  protected readonly mayReadDevicePermits = computed(() =>
    this.session.state() === 'authenticated'
    && this.session.capabilities().some((grant) => (devicePermitReaders as readonly string[]).includes(grant)),
  );
  protected readonly mayLookup = computed(() => this.mayRead() || this.mayReadDevicePermits());
  protected readonly mayGrant = computed(() => this.mayRead() && this.session.capabilities().includes('licensing-manager'));
  protected readonly mayRestrictions = computed(() =>
    this.session.state() === 'authenticated'
    && this.session.capabilities().some((grant) => grant === 'support' || grant === 'security-administrator'),
  );

  protected readonly accountId = signal('');
  protected readonly selected = signal<string | null>(null);
  protected readonly selectedMeta = signal<AccountDirectoryRow | null>(null);
  protected readonly activeTab = signal<AccountTabId>('overview');
  protected readonly timelineShop = signal<string | null>(null);
  protected readonly focusedSection = signal<LinkedFocus | null>(null);
  protected readonly focusedTerm = signal<string | null>(null);
  protected readonly linkedTarget = signal<LinkedAttentionTarget | null>(null);
  protected readonly linkedStaticState = signal<LinkedBannerState>('none');

  protected readonly status = this.reader.status;
  protected readonly closures = this.reader.closures;
  protected readonly closureUnavailable = this.reader.closureUnavailable;
  protected readonly outcome = this.reader.outcome;
  protected readonly trialShops = this.reader.trialShops;
  protected readonly accountShops = this.reader.accountShops;
  protected readonly accountEnforced = this.reader.accountEnforced;

  private readonly tabTranslations = injectAdminTranslations();
  protected readonly tabs = computed(() => {
    this.tabTranslations();
    return buildAccountTabs(this.transloco, {
      mayRead: this.mayRead(), mayReadDevicePermits: this.mayReadDevicePermits(),
      mayGrant: this.mayGrant(), mayRestrictions: this.mayRestrictions(),
    });
  });
  protected readonly resolvedTab = computed<AccountTabId>(() => {
    const allowed = this.tabs();
    const current = this.activeTab();
    return allowed.some((tab) => tab.id === current) ? current : ((allowed[0]?.id as AccountTabId) ?? 'overview');
  });

  private readonly queryParams = this.route ? toSignal(this.route.queryParamMap) : signal(null);
  private selectedAccount?: string;
  private authSignature = '';

  constructor() {
    effect(() => {
      const nextAuth = `${this.session.state()}:${this.session.capabilities().join('|')}`;
      const params = this.queryParams();
      untracked(() => {
        const authChanged = nextAuth !== this.authSignature;
        this.authSignature = nextAuth;
        if (authChanged) this.clearSelection();
        if (params) this.applyQueryLink(params, authChanged);
      });
    });
    effect(() => {
      const { version, denied } = this.finance();
      if (!version) return;
      untracked(() => {
        const account = this.selectedAccount;
        if (denied) this.reader.reset();
        if (account && this.mayRead()) this.reader.read(account, undefined, !denied);
      });
    });
    this.shortcuts.registerMany([{
      id: 'accounts-focus-search', keys: '/', displayKeys: ['/'],
      label: this.transloco.translate('resolution.common.accountId'),
      group: this.transloco.translate('resolution.account.title'),
      run: () => this.masterList()?.focusPicker(),
    }], this.destroyRef);
  }

  protected changeAccount(id: string): void {
    if (id === this.accountId()) return;
    this.clearSelection();
    this.accountId.set(id);
  }

  protected selectFromDirectory(row: AccountDirectoryRow): void {
    const account = row.id.trim().toLowerCase();
    if (!accountUuidPattern.test(account) || !this.mayLookup()) return;
    this.selectedMeta.set(row);
    this.activateAccount(account, true);
  }

  protected lookup(event: Event): void {
    event.preventDefault();
    const account = this.accountId().trim().toLowerCase();
    if (!accountUuidPattern.test(account) || !this.mayLookup()) return;
    if (this.selectedMeta()?.id.toLowerCase() !== account) this.selectedMeta.set(null);
    this.activateAccount(account, true);
  }

  protected selectTab(tabId: string): void {
    if (!isAccountTabId(tabId)) return;
    this.activeTab.set(tabId);
    if (tabId !== 'timeline') this.timelineShop.set(null);
    this.syncUrl(this.selected(), tabId);
  }

  protected openShopTimeline(shopId: string): void {
    this.timelineShop.set(shopId);
    this.activeTab.set('timeline');
    this.syncUrl(this.selected(), 'timeline');
  }

  protected clearTimelineShop(): void {
    this.timelineShop.set(null);
  }

  protected reload(trigger?: HTMLElement): void {
    const account = this.selectedAccount;
    if (account && this.mayRead()) this.reader.read(account, trigger);
  }

  protected revalidate(): void {
    const account = this.selectedAccount;
    if (!account || account !== this.accountId().trim().toLowerCase() || !this.mayRead()) return;
    if (document.visibilityState !== 'visible' || this.reader.inFlight) return;
    this.reader.read(account);
  }

  private activateAccount(account: string, syncUrl: boolean): void {
    this.clearLink();
    this.accountId.set(account);
    this.selectedAccount = account;
    this.selected.set(account);
    this.timelineShop.set(null);
    const defaultTab: AccountTabId = this.mayRead() ? this.resolvedTab() : 'devices';
    this.activeTab.set(defaultTab);
    if (syncUrl) this.syncUrl(account, defaultTab);
    if (this.mayRead()) this.reader.read(account);
  }

  private syncUrl(account: string | null, tab: AccountTabId): void {
    if (!this.router || !this.route || !account) return;
    void this.router.navigate([], { relativeTo: this.route, queryParams: { account, tab }, replaceUrl: true });
  }

  private applyQueryLink(params: { get(name: string): string | null }, authChanged: boolean): void {
    const rawTab = params.get('tab')?.trim() ?? null;
    const parsed = parseAccountQueryLink(params);
    if (parsed.state === 'empty') {
      if (isAccountTabId(rawTab)) {
        this.activeTab.set(rawTab);
      }
      return;
    }
    if (parsed.state === 'invalid') {
      this.clearSelection();
      this.linkedStaticState.set('invalid');
      return;
    }

    this.activeTab.set(resolveAccountTab(rawTab, parsed.focus, this.mayRead()));
    if (!authChanged && this.isSelectedLink(parsed)) {
      return;
    }

    this.clearSelection();
    this.accountId.set(parsed.account);
    this.focusedSection.set(parsed.focus);
    this.focusedTerm.set(parsed.term);
    if (!this.mayLookup()) {
      this.linkedStaticState.set(this.session.state() === 'authenticated' ? 'denied' : 'session');
      return;
    }

    this.selectedAccount = parsed.account;
    this.selected.set(parsed.account);
    if (!this.mayRead()) {
      this.activeTab.set('devices');
      if (parsed.kind && parsed.item) {
        this.linkedStaticState.set('denied');
      }
      return;
    }

    this.reader.read(parsed.account);
    if (parsed.kind && parsed.item) {
      this.linkedTarget.set({ kind: parsed.kind, itemId: parsed.item, accountId: parsed.account });
    }
  }

  private isSelectedLink(parsed: Extract<ParsedAccountLink, { state: 'valid' }>): boolean {
    return this.selectedAccount === parsed.account
      && this.focusedSection() === parsed.focus && this.focusedTerm() === parsed.term
      && (this.linkedTarget()?.itemId ?? null) === parsed.item;
  }

  private clearSelection(): void {
    this.selectedAccount = undefined;
    this.selected.set(null);
    this.selectedMeta.set(null);
    this.timelineShop.set(null);
    this.reader.reset();
    this.clearLink();
  }

  private clearLink(): void {
    this.focusedSection.set(null);
    this.focusedTerm.set(null);
    this.linkedTarget.set(null);
    this.linkedStaticState.set('none');
  }
}
