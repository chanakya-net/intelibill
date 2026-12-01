import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

export type PageSkeletonVariant = 'dashboard' | 'table' | 'cards' | 'kpi' | 'detail' | 'panel';

@Component({
  selector: 'app-page-skeleton',
  standalone: true,
  templateUrl: './page-skeleton.component.html',
  styleUrl: './page-skeleton.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PageSkeletonComponent {
  readonly variant = input<PageSkeletonVariant>('panel');
  readonly rows = input<number>(5);
  readonly label = input<string>('');

  protected readonly rowIndexes = computed(() =>
    Array.from({ length: Math.max(1, Math.min(this.rows(), 10)) }, (_, index) => index),
  );
  protected readonly kpiIndexes = [0, 1, 2, 3] as const;
  protected readonly summaryIndexes = [0, 1, 2] as const;
}
