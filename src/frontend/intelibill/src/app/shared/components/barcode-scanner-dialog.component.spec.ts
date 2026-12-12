import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { BarcodeDetectorService } from '../../core/services/barcode-detector.service';
import { CameraStreamService } from '../../core/services/camera-stream.service';
import { BarcodeScannerDialogComponent } from './barcode-scanner-dialog.component';

const enIN = JSON.parse(
  readFileSync(join(process.cwd(), 'public/assets/i18n/en-IN.json'), 'utf-8'),
) as Record<string, unknown>;

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('BarcodeScannerDialogComponent', () => {
  const stopHandler = vi.fn();
  let onDetectedCallback: (
    (detection: { value: string; format: string; engine: 'native' | 'zxing' }) => void
  ) | null = null;

  const barcodeDetectorService = {
    start: vi.fn(async (_video: HTMLVideoElement, onDetected: typeof onDetectedCallback) => {
      onDetectedCallback = onDetected;
      return stopHandler;
    }),
  };

  const cameraStreamService = {
    startPreferredCamera: vi.fn(async () => ({ id: 'stream-1' } as unknown as MediaStream)),
    attachToVideo: vi.fn(async () => undefined),
    detachVideo: vi.fn(),
    stopCurrentStream: vi.fn(),
  };

  beforeEach(() => {
    stopHandler.mockClear();
    onDetectedCallback = null;
    barcodeDetectorService.start.mockClear();
    cameraStreamService.startPreferredCamera.mockClear();
    cameraStreamService.attachToVideo.mockClear();
    cameraStreamService.detachVideo.mockClear();
    cameraStreamService.stopCurrentStream.mockClear();

    TestBed.configureTestingModule({
      imports: [
        BarcodeScannerDialogComponent,
        TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true }),
      ],
      providers: [
        { provide: BarcodeDetectorService, useValue: barcodeDetectorService },
        { provide: CameraStreamService, useValue: cameraStreamService },
      ],
    });
  });

  afterEach(() => {
    TestBed.resetTestingModule();
  });

  it('emits detected QR once after scanner starts', async () => {
    const fixture = TestBed.createComponent(BarcodeScannerDialogComponent);
    const component = fixture.componentInstance;
    const detectedSpy = vi.fn();
    component.detected.subscribe(detectedSpy);
    const video = document.createElement('video');

    await component['startScannerSession'](video);

    expect(barcodeDetectorService.start).toHaveBeenCalledTimes(1);

    onDetectedCallback?.({ value: 'QR-001', format: 'QR-CODE', engine: 'native' });
    onDetectedCallback?.({ value: 'QR-001', format: 'QR-CODE', engine: 'native' });

    expect(detectedSpy).toHaveBeenCalledTimes(1);
    expect(detectedSpy).toHaveBeenCalledWith({
      value: 'QR-001',
      format: 'QR-CODE',
      engine: 'native',
    });
  });

  it('disposes a detector that finishes loading after close', async () => {
    const fixture = TestBed.createComponent(BarcodeScannerDialogComponent);
    const component = fixture.componentInstance;
    const video = document.createElement('video');
    let finishLoading: () => void = () => undefined;
    barcodeDetectorService.start.mockImplementationOnce(() => new Promise((resolve) => {
      finishLoading = () => resolve(stopHandler);
    }));

    const start = component['startScannerSession'](video);
    await vi.waitFor(() => expect(barcodeDetectorService.start).toHaveBeenCalledOnce());
    await component['stopScannerSession'](video);
    finishLoading();
    await start;

    expect(stopHandler).toHaveBeenCalledOnce();
    expect(component.scannerError()).toBe('');
  });

  it('stops scanner resources when dialog closes', async () => {
    const fixture = TestBed.createComponent(BarcodeScannerDialogComponent);
    const component = fixture.componentInstance;
    const video = document.createElement('video');

    await component['startScannerSession'](video);
    await component['stopScannerSession'](video);

    expect(stopHandler).toHaveBeenCalledTimes(1);
    expect(cameraStreamService.detachVideo).toHaveBeenCalledTimes(1);
    expect(cameraStreamService.stopCurrentStream).toHaveBeenCalledTimes(1);
  });

  it('keeps the scanner open and shows an error when camera fails to open', async () => {
    cameraStreamService.startPreferredCamera.mockRejectedValueOnce(new Error('camera unavailable'));

    const fixture = TestBed.createComponent(BarcodeScannerDialogComponent);
    const component = fixture.componentInstance;
    const visibleSpy = vi.fn();
    component.visibleChange.subscribe(visibleSpy);
    const video = document.createElement('video');

    await component['startScannerSession'](video);

    expect(component.scannerError()).toBe('inventory.scannerOpenError');
    expect(visibleSpy).not.toHaveBeenCalledWith(false);
  });

  it('cleans up acquired camera resources when startup fails after camera opens', async () => {
    cameraStreamService.attachToVideo.mockRejectedValueOnce(new Error('preview unavailable'));

    const fixture = TestBed.createComponent(BarcodeScannerDialogComponent);
    const component = fixture.componentInstance;
    const visibleSpy = vi.fn();
    component.visibleChange.subscribe(visibleSpy);
    const video = document.createElement('video');

    await component['startScannerSession'](video);

    expect(component.scannerError()).toBe('inventory.scannerOpenError');
    expect(visibleSpy).not.toHaveBeenCalledWith(false);
    expect(cameraStreamService.detachVideo).toHaveBeenCalledWith(video);
    expect(cameraStreamService.stopCurrentStream).toHaveBeenCalledTimes(1);
  });
});

describe('scanner accessibility', () => {
  it('announces initialization and a safe localized camera failure once', async () => {
    let reject!: (reason: unknown) => void;
    const camera = { startPreferredCamera: () => new Promise<MediaStream>((_resolve, failure) => {
      reject = failure;
    }), detachVideo: vi.fn(), stopCurrentStream: vi.fn() };
    TestBed.configureTestingModule({ imports: [
      BarcodeScannerDialogComponent,
      TranslocoTestingModule.forRoot({ langs: { en: {} }, preloadLangs: true })
    ], providers: [
      { provide: CameraStreamService, useValue: camera }, { provide: BarcodeDetectorService, useValue: {} },
    ] });
    const fixture = TestBed.createComponent(BarcodeScannerDialogComponent);
    fixture.componentRef.setInput('visible', true);
    fixture.detectChanges();
    await Promise.resolve();
    fixture.detectChanges();
    expect(document.querySelector('[role="dialog"] [role="status"]')?.textContent).toContain('inventory.scannerStarting');
    reject(new Error('private camera diagnostics'));
    await vi.waitFor(() => expect(fixture.componentInstance.scannerError()).toBe('inventory.scannerOpenError'));
    fixture.detectChanges();
    const statuses = document.querySelectorAll('[role="dialog"] [role="status"]');
    expect(statuses).toHaveLength(1);
    expect(statuses[0].textContent).toContain('inventory.scannerOpenError');
    expect(document.querySelector('[role="dialog"]')?.textContent).not.toContain('private camera diagnostics');
  });

  it('renders translated eyebrow, title, and subtitle for custom copy keys', async () => {
    const camera = {
      startPreferredCamera: vi.fn(async () => ({ id: 'stream-1' }) as unknown as MediaStream),
      attachToVideo: vi.fn(async () => undefined),
      detachVideo: vi.fn(),
      stopCurrentStream: vi.fn(),
    };
    const detector = {
      start: vi.fn(async () => vi.fn()),
    };

    TestBed.configureTestingModule({
      imports: [
        BarcodeScannerDialogComponent,
        TranslocoTestingModule.forRoot({
          langs: { 'en-IN': enIN },
          translocoConfig: { defaultLang: 'en-IN', availableLangs: ['en-IN'] },
          preloadLangs: true,
        }),
      ],
      providers: [
        { provide: CameraStreamService, useValue: camera },
        { provide: BarcodeDetectorService, useValue: detector },
      ],
    });

    const fixture = TestBed.createComponent(BarcodeScannerDialogComponent);
    fixture.componentRef.setInput('eyebrowKey', 'sales.newSale.scanner.eyebrow');
    fixture.componentRef.setInput('headerKey', 'sales.newSale.scanner.title');
    fixture.componentRef.setInput('subtitleKey', 'sales.newSale.scanner.subtitle');
    fixture.componentRef.setInput('visible', true);
    fixture.detectChanges();

    const dialog = document.querySelector('[role="dialog"]');
    expect(dialog?.querySelector('.ib-modal__eyebrow-pill')?.textContent?.trim()).toBe('New sale');
    expect(dialog?.querySelector('.ib-modal__title')?.textContent?.trim()).toBe('Scan items');
    expect(dialog?.querySelector('.ib-modal__subtitle')?.textContent?.trim()).toBe(
      'Point the camera at each barcode. A scanned item is added to the sale.',
    );

    TestBed.resetTestingModule();
  });
});
