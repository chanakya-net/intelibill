import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  PendingTasks,
  effect,
  inject,
  input,
  signal,
  untracked,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { IbButtonDirective, ZonedInstantComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { defer, filter, firstValueFrom, retry, throwError, timer } from 'rxjs';
import { AccessAttentionApi, type AccessAttentionItem } from '../attention/access-attention-api.service';
import { restoreTriggerFocus } from '../attention/attention-focus';
import {
  linkedAttentionFocusSelectors,
  type LinkedFocus,
  type LinkedKind,
} from './linked-attention-link';

export type LinkedBannerState =
  | 'none'
  | 'loading'
  | 'open'
  | 'resolved'
  | 'invalid'
  | 'denied'
  | 'session'
  | 'unavailable';

export interface LinkedAttentionTarget {
  readonly kind: LinkedKind;
  readonly itemId: string;
  readonly accountId: string;
}

/**
 * Revalidates a linked access-attention item for the selected account (with one 503 retry)
 * and renders the corresponding accessible status or alert banner.
 */
@Component({
  selector: 'adm-account-linked-attention',
  imports: [IbButtonDirective, ZonedInstantComponent, TranslocoPipe],
  templateUrl: './account-linked-attention.component.html',
  styleUrl: './account-status-page.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AccountLinkedAttentionComponent {
  private readonly attentionApi = inject(AccessAttentionApi, { optional: true });
  private readonly tasks = inject(PendingTasks);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  private readonly destroyRef = inject(DestroyRef);

  readonly target = input<LinkedAttentionTarget | null>(null);
  readonly staticState = input<LinkedBannerState>('none');
  readonly focusedSection = input<LinkedFocus | null>(null);
  readonly mayRead = input(false);
  readonly language = input.required<string>();

  protected readonly state = signal<LinkedBannerState>('none');
  protected readonly item = signal<AccessAttentionItem | null>(null);

  private generation = 0;

  constructor() {
    effect(() => {
      const target = this.target();
      const forced = this.staticState();
      const canRead = this.mayRead();
      untracked(() => {
        this.generation++;
        this.item.set(null);
        if (forced !== 'none') {
          this.state.set(forced);
          return;
        }
        if (!target || !canRead || !this.attentionApi) {
          this.state.set('none');
          return;
        }
        void this.revalidate(target);
      });
    });
    this.destroyRef.onDestroy(() => {
      this.generation++;
    });
  }

  protected retry(trigger?: HTMLElement): void {
    const target = this.target();
    if (!target || !this.mayRead() || !this.attentionApi) {
      return;
    }
    void this.revalidate(target, trigger);
  }

  private async revalidate(target: LinkedAttentionTarget, trigger?: HTMLElement): Promise<void> {
    const api = this.attentionApi;
    if (!api) {
      return;
    }
    const generation = ++this.generation;
    this.state.set('loading');
    const done = this.tasks.add();
    try {
      const result = await firstValueFrom(
        defer(() => api.readItem(target.kind, target.itemId, target.accountId)).pipe(
          retry({
            count: 1,
            delay: (error: unknown) =>
              error instanceof HttpErrorResponse && error.status === 503
                ? timer(150).pipe(filter(() => generation === this.generation))
                : throwError(() => error),
          }),
          takeUntilDestroyed(this.destroyRef),
        ),
      );
      if (generation !== this.generation) {
        return;
      }
      const found = result.items.find((entry) => entry.itemId.toLowerCase() === target.itemId) ?? null;
      this.item.set(found);
      this.state.set(found ? 'open' : 'resolved');
      restoreTriggerFocus(this.host.nativeElement, this.injector, trigger, linkedAttentionFocusSelectors);
    } catch (error: unknown) {
      if (generation !== this.generation) {
        return;
      }
      const code = error instanceof HttpErrorResponse ? error.status : 0;
      this.state.set(code === 401 ? 'session' : code === 403 ? 'denied' : 'unavailable');
      restoreTriggerFocus(this.host.nativeElement, this.injector, trigger, linkedAttentionFocusSelectors);
    } finally {
      done();
    }
  }
}
