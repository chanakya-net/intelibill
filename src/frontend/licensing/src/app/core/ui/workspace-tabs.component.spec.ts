import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { describe, expect, it } from 'vitest';
import { WorkspaceTabsComponent, type WorkspaceTabItem } from './workspace-tabs.component';

@Component({ template: '' })
class WorkspaceRoute {}

const tabs: readonly WorkspaceTabItem[] = [
  { id: 'payments', label: 'Payments' },
  { id: 'review', label: 'Review' },
  { id: 'documents', label: 'Documents' },
  { id: 'report', label: 'Report' },
];

async function createWorkspace(items: readonly WorkspaceTabItem[], activeId: string | null = null) {
  TestBed.configureTestingModule({
    providers: [provideRouter([{ path: ':section', component: WorkspaceRoute }])],
  });
  const router = TestBed.inject(Router);
  const fixture = TestBed.createComponent(WorkspaceTabsComponent);
  fixture.componentRef.setInput('tabs', items);
  fixture.componentRef.setInput('ariaLabel', 'Workspace sections');
  fixture.componentRef.setInput('activeId', activeId);
  fixture.detectChanges();
  const host: HTMLElement = fixture.nativeElement;
  return { fixture, router, host, select: host.querySelector('select') };
}

describe('Workspace sections', () => {
  it('shows the active local section and emits the selected section identity', async () => {
    const { fixture, select } = await createWorkspace(tabs, 'documents');
    const selected: string[] = [];
    fixture.componentInstance.tabSelected.subscribe((id) => {
      selected.push(id);
      fixture.componentRef.setInput('activeId', id);
    });

    expect(select?.getAttribute('aria-label')).toBe('Workspace sections');
    expect(select?.value).toBe('documents');
    if (select) {
      select.value = 'report';
      select.dispatchEvent(new Event('change'));
    }
    fixture.detectChanges();
    expect(selected).toEqual(['report']);
    expect(select?.value).toBe('report');
  });

  it('matches the active route and preserves each destination query when changing section', async () => {
    const routed = tabs.map((tab) => ({
      ...tab,
      route: ['/workspace'],
      queryParams: { section: tab.id, account: 'shop-account' },
      exact: true,
    }));
    const { fixture, router, select } = await createWorkspace(routed);

    await router.navigateByUrl('/workspace?section=review&account=shop-account');
    fixture.detectChanges();
    expect(select?.value).toBe('review');
    if (select) {
      select.value = 'documents';
      select.dispatchEvent(new Event('change'));
    }
    await fixture.whenStable();
    expect(router.url).toBe('/workspace?section=documents&account=shop-account');
    expect(select?.value).toBe('documents');
  });

  it('retains only the tablist when fewer than four sections are available', async () => {
    const { host, select } = await createWorkspace(tabs.slice(0, 3), 'payments');

    expect(select).toBeNull();
    expect(host.querySelector('[role="tablist"]')?.getAttribute('aria-label')).toBe('Workspace sections');
    expect(host.querySelector('[aria-selected="true"]')?.textContent).toContain('Payments');
  });
});
