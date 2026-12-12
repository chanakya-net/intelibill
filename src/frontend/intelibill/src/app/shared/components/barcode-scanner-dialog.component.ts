import {
  type ElementRef,
  type OnChanges,
  type OnDestroy,
  type SimpleChanges,
  ChangeDetectionStrategy,
  Component,
  EventEmitter,
  Input,
  Output,
  ViewChild,
  inject,
  signal,
} from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { IbDialogComponent } from '@intelibill/ui';

import { type BarcodeDetection, BarcodeDetectorService } from '../../core/services/barcode-detector.service';
import { CameraStreamService } from '../../core/services/camera-stream.service';

@Component({
  selector: 'app-barcode-scanner-dialog',
  standalone: true,
  imports: [IbDialogComponent, TranslocoPipe],
  templateUrl: './barcode-scanner-dialog.component.html',
  styleUrl: './barcode-scanner-dialog.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BarcodeScannerDialogComponent implements OnChanges, OnDestroy {
  private readonly barcodeDetectorService = inject(BarcodeDetectorService);
  private readonly cameraStreamService = inject(CameraStreamService);

  @Input() visible = false;
  @Input() eyebrowKey = 'inventory.title';
  @Input() headerKey = 'inventory.scannerTitle';
  @Input() subtitleKey = 'inventory.scannerSubtitle';

  @Output() readonly visibleChange = new EventEmitter<boolean>();
  @Output() readonly detected = new EventEmitter<BarcodeDetection>();

  @ViewChild('scannerVideo')
  scannerVideo?: ElementRef<HTMLVideoElement>;

  readonly scannerError = signal('');
  readonly scannerInitializing = signal(false);

  private scannerSession?: AbortController;
  private scannerStopHandler: (() => void) | null = null;
  private lastDetectedBarcode = '';
  private lastDetectedAt = 0;

  ngOnChanges(changes: SimpleChanges): void {
    if (!changes['visible']) {
      return;
    }

    if (this.visible) {
      this.scannerError.set('');
      queueMicrotask(() => {
        const element = this.scannerVideo?.nativeElement;
        if (this.visible && element) {
          void this.startScannerSession(element);
        }
      });
      return;
    }

    const element = this.scannerVideo?.nativeElement;
    void this.stopScannerSession(element);
  }

  ngOnDestroy(): void {
    const element = this.scannerVideo?.nativeElement;
    void this.stopScannerSession(element);
  }

  onVisibleChange(visible: boolean): void {
    this.visibleChange.emit(visible);
  }

  private async startScannerSession(videoElement: HTMLVideoElement): Promise<void> {
    if (this.scannerSession) {
      return;
    }

    const session = new AbortController();
    this.scannerSession = session;
    this.scannerInitializing.set(true);
    this.scannerError.set('');

    try {
      const stream = await this.cameraStreamService.startPreferredCamera(session.signal);
      await this.cameraStreamService.attachToVideo(stream, videoElement);
      session.signal.throwIfAborted();
      const stop = await this.barcodeDetectorService.start(
        videoElement,
        (detection) => {
          if (session.signal.aborted || this.shouldIgnoreScan(detection.value)) {
            return;
          }

          this.detected.emit(detection);
        },
        () => {
          if (!session.signal.aborted) this.scannerError.set('inventory.scannerDetectionError');
        },
        session.signal,
      );
      if (session.signal.aborted) stop();
      else this.scannerStopHandler = stop;
    } catch {
      if (session.signal.aborted) return;
      await this.stopScannerSession(videoElement);
      this.scannerError.set('inventory.scannerOpenError');
    } finally {
      if (!session.signal.aborted) this.scannerInitializing.set(false);
    }
  }

  private async stopScannerSession(videoElement?: HTMLVideoElement): Promise<void> {
    this.scannerSession?.abort();
    this.scannerSession = undefined;
    this.scannerInitializing.set(false);
    try {
      this.scannerStopHandler?.();
      this.scannerStopHandler = null;

      this.cameraStreamService.detachVideo(videoElement);
    } catch {
      // Ignore teardown errors while closing dialog or destroying view.
    }

    this.cameraStreamService.stopCurrentStream();
  }

  private shouldIgnoreScan(barcode: string): boolean {
    const normalized = barcode.trim();
    if (!normalized) {
      return true;
    }

    const now = Date.now();
    if (this.lastDetectedBarcode === normalized && now - this.lastDetectedAt < 1200) {
      return true;
    }

    this.lastDetectedBarcode = normalized;
    this.lastDetectedAt = now;
    return false;
  }
}
