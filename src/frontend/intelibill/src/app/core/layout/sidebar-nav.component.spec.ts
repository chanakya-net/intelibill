import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { LucideLayers, LucideLayoutDashboard } from '@lucide/angular';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import type { ShellNavGroup } from './shell-menu.service';
import { SidebarNavComponent } from './sidebar-nav.component';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('SidebarNavComponent', () => {
  const navGroups: ShellNavGroup[] = [
    {
      id: 'sales',
      label: 'Sales',
      items: [
        {
          id: 'dashboard',
          label: 'Dashboard',
          route: '/dashboard',
          icon: LucideLayoutDashboard.icon,
          shortcut: ['Alt', 'D'],
        },
      ],
    },
    {
      id: 'inventory',
      label: 'Inventory',
      items: [
        {
          id: 'batches',
          label: 'Batches',
          route: '/inventory/batches',
          icon: LucideLayers.icon,
        },
      ],
    },
  ];

  beforeEach(() => {
    const storage = new Map<string, string>();
    vi.stubGlobal('localStorage', {
      getItem: (key: string) => storage.get(key) ?? null,
      setItem: (key: string, value: string) => storage.set(key, value),
    });
    TestBed.configureTestingModule({
      imports: [
        SidebarNavComponent,
        TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true }),
      ],
      providers: [provideRouter([{ path: 'inventory/batches', children: [] }])],
    });
  });

  afterEach(() => vi.unstubAllGlobals());

  it('renders semantic navigation groups and links with keyboard hints', () => {
    const fixture = TestBed.createComponent(SidebarNavComponent);
    fixture.componentRef.setInput('navGroups', navGroups);
    fixture.detectChanges();

    const links = fixture.nativeElement.querySelectorAll('a.ib-nav-link') as NodeListOf<HTMLAnchorElement>;
    expect(links.length).toBe(2);
    expect(links[0].getAttribute('href')).toBe('/dashboard');
    expect(links[0].textContent).toContain('Dashboard');
    expect(fixture.nativeElement.querySelectorAll('kbd.ib-kbd').length).toBe(2);
  });

  it('opens the active route group and allows its trigger to close and reopen it', async () => {
    await TestBed.inject(Router).navigateByUrl('/inventory/batches');
    const fixture = TestBed.createComponent(SidebarNavComponent);
    fixture.componentRef.setInput('navGroups', navGroups);
    fixture.detectChanges();

    const trigger = fixture.nativeElement.querySelector('[data-nav-group="inventory"]') as HTMLButtonElement;
    const content = fixture.nativeElement.querySelector('#ib-nav-list-inventory') as HTMLUListElement;
    expect(trigger.getAttribute('aria-expanded')).toBe('true');
    expect(content.hidden).toBe(false);

    trigger.click();
    fixture.detectChanges();
    expect(trigger.getAttribute('aria-expanded')).toBe('false');
    expect(content.hidden).toBe(true);

    trigger.click();
    fixture.detectChanges();
    expect(trigger.getAttribute('aria-expanded')).toBe('true');
    expect(content.hidden).toBe(false);

    trigger.click();
    fixture.detectChanges();
    await TestBed.inject(Router).navigateByUrl('/inventory/batches?page=2');
    fixture.detectChanges();
    expect(trigger.getAttribute('aria-expanded')).toBe('true');
  });

  it('reopens the selected group from the icon rail', () => {
    const fixture = TestBed.createComponent(SidebarNavComponent);
    fixture.componentRef.setInput('navGroups', navGroups);
    fixture.componentRef.setInput('collapsed', true);
    let expandCount = 0;
    fixture.componentInstance.expandRequested.subscribe(() => {
      expandCount += 1;
      fixture.componentRef.setInput('collapsed', false);
    });
    fixture.detectChanges();

    const trigger = fixture.nativeElement.querySelector('[data-nav-group="inventory"]') as HTMLButtonElement;
    expect(trigger.getAttribute('aria-label')).toBe('Inventory');
    expect(trigger.getAttribute('aria-expanded')).toBe('false');
    trigger.click();
    fixture.detectChanges();
    expect(expandCount).toBe(1);
    expect(trigger.getAttribute('aria-expanded')).toBe('true');
  });

  it('keeps the inventory section open when Stock & Supply was expanded before the update', () => {
    localStorage.setItem('intelibill.sidebar.openGroups.v1', JSON.stringify(['stock-supply']));
    const fixture = TestBed.createComponent(SidebarNavComponent);
    fixture.componentRef.setInput('navGroups', navGroups);
    fixture.detectChanges();

    const trigger = fixture.nativeElement.querySelector('[data-nav-group="inventory"]') as HTMLButtonElement;
    expect(trigger.getAttribute('aria-expanded')).toBe('true');
  });
});
