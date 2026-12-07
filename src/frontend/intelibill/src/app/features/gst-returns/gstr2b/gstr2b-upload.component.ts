import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, input, output, signal } from '@angular/core';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';

import { GSTR2B_ERRORS, GSTR2B_UPLOAD_FILE_LIMIT, validateGstr2bUpload } from './gstr2b-upload';

@Component({
  selector: 'app-gstr2b-upload',
  imports: [TranslocoPipe, IbButtonDirective],
  template: `
    <form (submit)="submit($event)">
      <label for="gstr2b-file">{{ 'gstReturns.gstr2b.upload.label' | transloco }}</label>
      <p id="gstr2b-file-hint">{{ 'gstReturns.gstr2b.upload.hint' | transloco }}</p>
      <input id="gstr2b-file" type="file" accept=".json,application/json"
        aria-describedby="gstr2b-file-hint" required [disabled]="disabled() || reading()" (change)="choose($event)" />
      @if (error(); as key) {
        <p role="alert">{{ key | transloco }}</p>
      }
      <button ibButton type="submit" [disabled]="disabled() || reading() || !file()">
        {{ 'gstReturns.gstr2b.upload.submit' | transloco }}
      </button>
    </form>
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Gstr2bUploadComponent {
  readonly period = input.required<string>();
  readonly disabled = input(false);
  readonly scopeEpoch = input.required<number>();
  readonly submitted = output<string>();
  private readonly destroy = inject(DestroyRef);
  private readonly choice = signal<{ file: File; period: string; epoch: number } | null>(null);
  protected readonly file = computed(() => {
    const choice = this.choice();
    return choice && choice.period === this.period() && choice.epoch === this.scopeEpoch() ? choice.file : null;
  });
  protected readonly error = signal('');
  protected readonly reading = signal(false);

  protected choose(event: Event): void {
    const target = event.target;
    if (!(target instanceof HTMLInputElement)) return;
    const file = target.files?.item(0);
    this.choice.set(file ? { file, period: this.period(), epoch: this.scopeEpoch() } : null);
    this.error.set('');
  }

  protected async submit(event: SubmitEvent): Promise<void> {
    event.preventDefault();
    const file = this.file();
    if (this.disabled() || this.reading() || !file) return;
    if (file.size > GSTR2B_UPLOAD_FILE_LIMIT) {
      this.error.set('gstReturns.gstr2b.upload.tooLarge');
      return;
    }

    const period = this.period();
    this.reading.set(true);
    try {
      const raw = await file.text();
      if (this.destroy.destroyed || file !== this.file() || this.disabled()) return;
      const error = validateGstr2bUpload(file.name, raw, period);
      this.error.set(error);
      if (!error) this.submitted.emit(raw);
    } catch {
      if (!this.destroy.destroyed && file === this.file()) this.error.set(GSTR2B_ERRORS + 'UnreadableDocument');
    } finally {
      this.reading.set(false);
    }
  }
}
