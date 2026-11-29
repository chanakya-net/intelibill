import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { LucideLayoutDashboard, LucideLogOut } from '@lucide/angular';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { MobileNavComponent } from './mobile-nav.component';
import type { ShellNavGroup, ShellProfileAction } from './shell-menu.service';

@Component({ standalone: true, template: '' })
class EmptyPage {}

describe('MobileNavComponent', () => {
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
        },
      ],
    },
  ];

  const signOutSpy = vi.fn();
  const profileActions: ShellProfileAction[] = [
    {
      id: 'logout',
      label: 'Logout',
      icon: LucideLogOut.icon,
      danger: true,
      run: signOutSpy,
    },
  ];

  beforeEach(() => {
    signOutSpy.mockReset();

    TestBed.configureTestingModule({
      imports: [MobileNavComponent, TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true })],
      providers: [
        provideRouter([
          { path: 'dashboard', component: EmptyPage },
          { path: 'billing/status', component: EmptyPage },
        ]),
      ],
    });
  });

  it('opens the drawer from the menu trigger', async () => {
    const fixture = TestBed.createComponent(MobileNavComponent);
    const component = fixture.componentInstance;
    fixture.componentRef.setInput('navGroups', navGroups);
    fixture.detectChanges();

    expect(component.isDrawerVisible()).toBe(false);

    const trigger = fixture.nativeElement.querySelector('.mobile-menu-trigger') as HTMLButtonElement;
    trigger.click();
    fixture.detectChanges();
    await fixture.whenStable();

    expect(component.isDrawerVisible()).toBe(true);
    expect(document.querySelector('.mobile-nav-drawer')).toBeTruthy();
    fixture.destroy();
  });

  it('runs profile actions and closes the drawer', async () => {
    const fixture = TestBed.createComponent(MobileNavComponent);
    const component = fixture.componentInstance;
    fixture.componentRef.setInput('navGroups', navGroups);
    fixture.componentRef.setInput('profileActions', profileActions);
    fixture.detectChanges();

    component.onDrawerVisibleChange(true);
    fixture.detectChanges();
    await fixture.whenStable();

    const actionButton = document.querySelector('button.mobile-nav-drawer__link') as HTMLButtonElement;
    actionButton.click();
    fixture.detectChanges();

    expect(signOutSpy).toHaveBeenCalledTimes(1);
    expect(component.isDrawerVisible()).toBe(false);
    fixture.destroy();
  });

  it('closes after any navigation and returns focus to the trigger once hidden', async () => {
    const fixture = TestBed.createComponent(MobileNavComponent);
    const component = fixture.componentInstance;
    fixture.componentRef.setInput('navGroups', navGroups);
    document.body.appendChild(fixture.nativeElement);
    fixture.detectChanges();
    const trigger = fixture.nativeElement.querySelector('.mobile-menu-trigger') as HTMLButtonElement;
    trigger.click();
    fixture.detectChanges();
    expect(component.isDrawerVisible()).toBe(true);

    await TestBed.inject(Router).navigateByUrl('/billing/status');
    fixture.detectChanges();
    await fixture.whenStable();

    expect(component.isDrawerVisible()).toBe(false);
    fixture.detectChanges();
    await fixture.whenStable();
    expect(document.activeElement).toBe(trigger);
    fixture.nativeElement.remove();
  });
});
