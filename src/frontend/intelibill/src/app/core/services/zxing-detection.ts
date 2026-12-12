import { BrowserMultiFormatReader } from '@zxing/browser';
import {
  BarcodeFormat,
  ChecksumException,
  DecodeHintType,
  FormatException,
  NotFoundException,
} from '@zxing/library';

import type { BarcodeDetection } from './barcode-detector.service';

const zxingFormats: BarcodeFormat[] = [
  BarcodeFormat.CODE_128,
  BarcodeFormat.CODE_39,
  BarcodeFormat.EAN_13,
  BarcodeFormat.EAN_8,
  BarcodeFormat.QR_CODE,
  BarcodeFormat.UPC_A,
  BarcodeFormat.UPC_E,
];

export async function startZxingDetection(
  videoElement: HTMLVideoElement,
  onDetected: (detection: BarcodeDetection) => void,
  onFailure: (message: string) => void,
): Promise<() => void> {
  const hints = new Map<DecodeHintType, BarcodeFormat[]>();
  hints.set(DecodeHintType.POSSIBLE_FORMATS, zxingFormats);

  const reader = new BrowserMultiFormatReader(hints);
  let reportedFailure = false;

  const controls = await reader.decodeFromVideoElement(videoElement, (result, error) => {
    if (result) {
      onDetected({
        value: result.getText(),
        format: normalizeZxingFormat(result.getBarcodeFormat()),
        engine: 'zxing',
      });
      return;
    }

    if (!reportedFailure && error && !isIgnorableZxingError(error)) {
      reportedFailure = true;
      onFailure('ZXing could not keep decoding the video stream.');
    }
  });

  return () => {
    controls.stop();
  };
}

function normalizeZxingFormat(format: BarcodeFormat): string {
  return BarcodeFormat[format]?.replaceAll('_', '-') ?? 'Unknown';
}

function isIgnorableZxingError(error: unknown): boolean {
  return (
    error instanceof NotFoundException ||
    error instanceof ChecksumException ||
    error instanceof FormatException
  );
}
