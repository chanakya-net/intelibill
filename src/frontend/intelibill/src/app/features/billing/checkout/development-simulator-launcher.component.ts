import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import type { SimulatorOutcome } from './checkout-payment.models';

/** Development-only payment simulator. Shown only when the server declares the simulator flow. */
@Component({
  selector: 'app-development-simulator-launcher',
  standalone: true,
  imports: [IbButtonDirective, TranslocoPipe],
  templateUrl: './development-simulator-launcher.component.html',
  styleUrl: '../_billing-shared.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DevelopmentSimulatorLauncherComponent {
  readonly busy = input(false);
  readonly simulate = output<SimulatorOutcome>();
  readonly returnWithoutCapture = output<void>();
}
