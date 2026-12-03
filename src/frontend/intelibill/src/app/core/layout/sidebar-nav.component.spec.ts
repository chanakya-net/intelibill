import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { LucideLayers, LucideLayoutDashboard } from '@lucide/angular';
import { beforeEach, describe, expect, it } from 'vitest';

import type { ShellNavGroup } from './shell-menu.service';
import { SidebarNavComponent } from './sidebar-nav.component';

describe('SidebarNavComponent', () => {
  const navGroups: ShellNavGroup[] = [
    {
      id: 'counter',
      label: 'Counter',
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
      id: 'stock-supply',
      label: 'Stock & Supply',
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
    globalThis.localStorage?.removeItem('intelibill.sidebar.openGroups.v1');
    TestBed.configureTestingModule({
      imports: [
        SidebarNavComponent,
        TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true }),
      ],
      providers: [provideRouter([{ path: 'inventory/batches', children: [] }])],
    });
  });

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

    const trigger = fixture.nativeElement.querySelector('[data-nav-group="stock-supply"]') as HTMLButtonElement;
    const content = fixture.nativeElement.querySelector('ul[brnCollapsibleContent]') as HTMLUListElement;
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
  });

  it('hides group labels and sets aria-label on icon links when collapsed', () => {
    const fixture = TestBed.createComponent(SidebarNavComponent);
    fixture.componentRef.setInput('navGroups', navGroups);
    fixture.componentRef.setInput('collapsed', true);
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelectorAll('.ib-nav-group__label').length).toBe(0);
    const firstLink = fixture.nativeElement.querySelector('a.ib-nav-link') as HTMLAnchorElement;
    expect(firstLink.getAttribute('aria-label')).toBe('Dashboard');
  });
});
