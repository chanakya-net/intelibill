import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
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
      id: 'stock',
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
    TestBed.configureTestingModule({
      imports: [
        SidebarNavComponent,
        TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true }),
      ],
      providers: [provideRouter([])],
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
