import { ChangeDetectionStrategy, Component } from '@angular/core';
import { RouterLink } from '@angular/router';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideArrowLeft, LucideCompass } from '@lucide/angular';

import { AuthKitStylesComponent } from '../../../shared/styles/ui-kit/auth-kit-styles.component';

@Component({
  selector: 'app-not-found-page',
  standalone: true,
  imports: [AuthKitStylesComponent, RouterLink, TranslocoPipe, IbButtonDirective, LucideArrowLeft, LucideCompass],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './not-found-page.component.html',
  styleUrl: './not-found-page.component.scss',
})
export class NotFoundPageComponent {}
