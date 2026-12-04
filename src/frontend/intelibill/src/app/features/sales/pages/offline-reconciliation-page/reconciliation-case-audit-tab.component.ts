import { CommonModule } from '@angular/common';
import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';

import { LocaleInstantPipe } from '../../../../shared/pipes/locale-instant.pipe';
import type {
  ReconciliationCase,
  ReconciliationPerson,
} from '../../services/offline-reconciliation.models';
import {
  actionLabelKey,
  caseStatusLabelKey,
  submissionSourceLabelKey,
} from './offline-reconciliation-page.messages';

@Component({
  selector: 'app-reconciliation-case-audit-tab',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CommonModule, LocaleInstantPipe, TranslocoPipe],
  templateUrl: './reconciliation-case-audit-tab.component.html',
  styleUrl: './reconciliation-case-audit-tab.component.scss',
})
export class ReconciliationCaseAuditTabComponent {
  readonly detail = input.required<ReconciliationCase>();

  readonly actionLabelKey = actionLabelKey;
  readonly caseStatusLabelKey = caseStatusLabelKey;
  readonly submissionSourceLabelKey = submissionSourceLabelKey;

  personName(person: ReconciliationPerson | null): string | null {
    const name = person?.displayName.trim() ?? '';
    return name.length > 0 ? name : null;
  }
}
