import { ChangeDetectionStrategy, Component, ViewEncapsulation } from '@angular/core';

/**
 * Delivers the shared UI kit stylesheets (the `ib-` classes) to the document.
 *
 * It renders nothing. With `ViewEncapsulation.None`, Angular adds its styles to the document,
 * unscoped, when the first instance is created, and builds them into the chunk of whoever renders
 * it: `ShellComponent` and the standalone/print pages outside the shell. The login page therefore
 * never downloads the kit, and the offline pack picks it up as one more hashed chunk.
 *
 * Every family file puts its rules in `@layer ib-kit`, which `ui-kit-layer-order.css` places
 * after PrimeNG's `primeng` layer: the kit beats PrimeNG, and unlayered component styles beat the
 * kit. Keep each family file under the `anyComponentStyle` budget (angular.json).
 *
 * See src/frontend/intelibill/architecture_doc/architecture.md § Shared Styles.
 */
@Component({
  selector: 'app-ui-kit-styles',
  standalone: true,
  template: '',
  styleUrls: [
    './ui-kit-layer-order.css',
    './ib-overlay.css',
    './ib-page-heading.css',
    './ib-summary-cards.css',
    './ib-panel.css',
    './ib-chips.css',
    './ib-form-section.css',
    './ib-search-shell.css',
    './ib-editor-dialog.css',
    './ib-controls.css',
    './ib-segmented.css',
    './ib-table.css',
    './ib-overlays.css',
    './ib-command-palette.css',
    './ib-record-picker.css',
  ],
  encapsulation: ViewEncapsulation.None,
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { hidden: '', 'aria-hidden': 'true' },
})
export class UiKitStylesComponent {}
