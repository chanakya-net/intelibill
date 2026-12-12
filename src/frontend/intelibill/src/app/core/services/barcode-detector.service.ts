import { Injectable } from '@angular/core';

export type DetectionEngine = 'native' | 'zxing';

export interface BarcodeDetection {
  value: string;
  format: string;
  engine: DetectionEngine;
}

type NativeBarcodeFormat = 'code_128' | 'code_39' | 'ean_13' | 'ean_8' | 'qr_code' | 'upc_a' | 'upc_e';

interface NativeDetectedBarcode {
  rawValue?: string;
  format?: string;
}

interface NativeBarcodeDetectorInstance {
  detect(source: HTMLVideoElement): Promise<NativeDetectedBarcode[]>;
}

interface NativeBarcodeDetectorConstructor {
  new (options?: { formats?: NativeBarcodeFormat[] }): NativeBarcodeDetectorInstance;
  getSupportedFormats?: () => Promise<string[]>;
}

@Injectable({
  providedIn: 'root',
})
export class BarcodeDetectorService {
  private readonly nativeFormats: NativeBarcodeFormat[] = [
    'code_128',
    'code_39',
    'ean_13',
    'ean_8',
    'qr_code',
    'upc_a',
    'upc_e',
  ];

  private lastEngine: DetectionEngine = this.supportsNativeDetection() ? 'native' : 'zxing';

  get preferredEngine(): DetectionEngine {
    return this.lastEngine;
  }

  get preferredEngineLabel(): string {
    return this.lastEngine === 'native' ? 'Native detector' : 'ZXing fallback';
  }

  async start(
    videoElement: HTMLVideoElement,
    onDetected: (detection: BarcodeDetection) => void,
    onFailure: (message: string) => void,
    signal?: AbortSignal,
  ): Promise<() => void> {
    const nativeDetector = await this.createNativeDetector();
    signal?.throwIfAborted();

    if (nativeDetector) {
      this.lastEngine = 'native';
      return this.startNativeDetection(videoElement, nativeDetector, onDetected, onFailure);
    }

    this.lastEngine = 'zxing';
    const { startZxingDetection } = await import('./zxing-detection');
    signal?.throwIfAborted();
    return startZxingDetection(videoElement, onDetected, onFailure);
  }

  private async createNativeDetector(): Promise<NativeBarcodeDetectorInstance | null> {
    const BarcodeDetectorConstructor = (globalThis as { BarcodeDetector?: NativeBarcodeDetectorConstructor })
      .BarcodeDetector;

    if (!BarcodeDetectorConstructor) {
      return null;
    }

    let requestedFormats = this.nativeFormats;

    if (typeof BarcodeDetectorConstructor.getSupportedFormats === 'function') {
      const supportedFormats = await BarcodeDetectorConstructor.getSupportedFormats();
      requestedFormats = this.nativeFormats.filter((format) => supportedFormats.includes(format));

      if (requestedFormats.length === 0) {
        return null;
      }
    }

    return new BarcodeDetectorConstructor({ formats: requestedFormats });
  }

  private startNativeDetection(
    videoElement: HTMLVideoElement,
    detector: NativeBarcodeDetectorInstance,
    onDetected: (detection: BarcodeDetection) => void,
    onFailure: (message: string) => void,
  ): () => void {
    let active = true;
    let frameHandle = 0;
    let detectionInFlight = false;
    let lastAttemptTime = 0;
    let reportedFailure = false;

    const scanFrame = async (): Promise<void> => {
      if (!active) {
        return;
      }

      frameHandle = requestAnimationFrame(() => {
        void scanFrame();
      });

      if (detectionInFlight || videoElement.readyState < HTMLMediaElement.HAVE_CURRENT_DATA) {
        return;
      }

      const now = performance.now();
      if (now - lastAttemptTime < 80) {
        return;
      }

      lastAttemptTime = now;
      detectionInFlight = true;

      try {
        const detection = (await detector.detect(videoElement)).find((entry) => !!entry.rawValue?.trim());

        if (detection?.rawValue) {
          onDetected({
            value: detection.rawValue,
            format: this.normalizeNativeFormat(detection.format),
            engine: 'native',
          });
        }
      } catch (error) {
        if (!reportedFailure && !this.isIgnorableNativeError(error)) {
          reportedFailure = true;
          onFailure('Native barcode detection failed on this browser.');
        }
      } finally {
        detectionInFlight = false;
      }
    };

    frameHandle = requestAnimationFrame(() => {
      void scanFrame();
    });

    return () => {
      active = false;
      cancelAnimationFrame(frameHandle);
    };
  }

  private supportsNativeDetection(): boolean {
    return typeof (globalThis as { BarcodeDetector?: unknown }).BarcodeDetector !== 'undefined';
  }

  private normalizeNativeFormat(format?: string): string {
    if (!format) {
      return 'Unknown';
    }

    return format.replaceAll('_', '-').toUpperCase();
  }

  private isIgnorableNativeError(error: unknown): boolean {
    return (
      error instanceof DOMException &&
      (error.name === 'AbortError' || error.name === 'InvalidStateError' || error.name === 'NotSupportedError')
    );
  }
}
