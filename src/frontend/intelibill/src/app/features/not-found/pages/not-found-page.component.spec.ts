import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { afterEach, describe, expect, it } from 'vitest';

import { NotFoundPageComponent } from './not-found-page.component';

describe('NotFoundPageComponent', () => {
  afterEach(() => TestBed.resetTestingModule());

  it('renders 404 heading and link back home', () => {
    TestBed.configureTestingModule({
      imports: [NotFoundPageComponent, TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true })],
      providers: [provideRouter([])],
    });

    const fixture = TestBed.createComponent(NotFoundPageComponent);
    fixture.detectChanges();

    const element: HTMLElement = fixture.nativeElement;
    expect(element.textContent).toContain('404');
    expect(element.textContent).toContain('notFound.title');
    expect(element.querySelector('a[href="/"]')).not.toBeNull();
  });
});
