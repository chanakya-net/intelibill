export interface QrCodeSvgData {
  readonly size: number;
  readonly viewBox: string;
  readonly path: string;
}

interface VersionSpec {
  readonly version: number;
  readonly ecPerBlock: number;
  readonly g1Blocks: number;
  readonly g1Data: number;
  readonly g2Blocks: number;
  readonly g2Data: number;
  readonly alignment: readonly number[];
}

// ISO/IEC 18004 Error Correction Level M tables for versions 1-15 (up to 412 UTF-8 bytes).
const VERSIONS: readonly VersionSpec[] = [
  { version: 1, ecPerBlock: 10, g1Blocks: 1, g1Data: 16, g2Blocks: 0, g2Data: 0, alignment: [] },
  { version: 2, ecPerBlock: 16, g1Blocks: 1, g1Data: 28, g2Blocks: 0, g2Data: 0, alignment: [6, 18] },
  { version: 3, ecPerBlock: 26, g1Blocks: 1, g1Data: 44, g2Blocks: 0, g2Data: 0, alignment: [6, 22] },
  { version: 4, ecPerBlock: 18, g1Blocks: 2, g1Data: 32, g2Blocks: 0, g2Data: 0, alignment: [6, 26] },
  { version: 5, ecPerBlock: 24, g1Blocks: 2, g1Data: 43, g2Blocks: 0, g2Data: 0, alignment: [6, 30] },
  { version: 6, ecPerBlock: 16, g1Blocks: 4, g1Data: 27, g2Blocks: 0, g2Data: 0, alignment: [6, 34] },
  { version: 7, ecPerBlock: 18, g1Blocks: 4, g1Data: 31, g2Blocks: 0, g2Data: 0, alignment: [6, 22, 38] },
  { version: 8, ecPerBlock: 22, g1Blocks: 2, g1Data: 38, g2Blocks: 2, g2Data: 39, alignment: [6, 24, 42] },
  { version: 9, ecPerBlock: 22, g1Blocks: 3, g1Data: 36, g2Blocks: 2, g2Data: 37, alignment: [6, 26, 46] },
  { version: 10, ecPerBlock: 26, g1Blocks: 4, g1Data: 43, g2Blocks: 1, g2Data: 44, alignment: [6, 28, 50] },
  { version: 11, ecPerBlock: 30, g1Blocks: 1, g1Data: 50, g2Blocks: 4, g2Data: 51, alignment: [6, 30, 54] },
  { version: 12, ecPerBlock: 22, g1Blocks: 6, g1Data: 36, g2Blocks: 2, g2Data: 37, alignment: [6, 32, 58] },
  { version: 13, ecPerBlock: 22, g1Blocks: 8, g1Data: 37, g2Blocks: 1, g2Data: 38, alignment: [6, 34, 62] },
  { version: 14, ecPerBlock: 24, g1Blocks: 4, g1Data: 40, g2Blocks: 5, g2Data: 41, alignment: [6, 26, 46, 66] },
  { version: 15, ecPerBlock: 24, g1Blocks: 5, g1Data: 41, g2Blocks: 5, g2Data: 42, alignment: [6, 26, 48, 70] },
];

const QUIET_ZONE = 4;
const FORMAT_EC_LEVEL_M = 0b00;

export function encodeQrCodeSvg(text: string): QrCodeSvgData | null {
  if (!text) return null;
  const bytes = new TextEncoder().encode(text);
  const spec = selectVersion(bytes.length);
  if (!spec) return null;

  const codewords = buildFinalCodewords(bytes, spec);
  const size = spec.version * 4 + 17;
  const base = createBaseMatrix(size, spec);
  placeCodewords(base.modules, base.isFunction, size, codewords);

  const best = pickBestMask(base.modules, base.isFunction, size);
  return {
    size,
    viewBox: `${-QUIET_ZONE} ${-QUIET_ZONE} ${size + QUIET_ZONE * 2} ${size + QUIET_ZONE * 2}`,
    path: matrixToSvgPath(best, size),
  };
}

function selectVersion(byteLength: number): VersionSpec | null {
  for (const spec of VERSIONS) {
    const countBits = spec.version >= 10 ? 16 : 8;
    const dataBits = (spec.g1Blocks * spec.g1Data + spec.g2Blocks * spec.g2Data) * 8;
    if (4 + countBits + byteLength * 8 <= dataBits) {
      return spec;
    }
  }
  return null;
}

function buildFinalCodewords(bytes: Uint8Array, spec: VersionSpec): Uint8Array {
  const totalDataBytes = spec.g1Blocks * spec.g1Data + spec.g2Blocks * spec.g2Data;
  const bits: number[] = [];
  appendBits(bits, 0b0100, 4);
  appendBits(bits, bytes.length, spec.version >= 10 ? 16 : 8);
  for (const byte of bytes) {
    appendBits(bits, byte, 8);
  }
  const capacityBits = totalDataBytes * 8;
  appendBits(bits, 0, Math.min(4, capacityBits - bits.length));
  while (bits.length % 8 !== 0) {
    bits.push(0);
  }
  const data = new Uint8Array(totalDataBytes);
  let idx = 0;
  for (let i = 0; i < bits.length; i += 8) {
    data[idx++] = bitsToByte(bits, i);
  }
  const padBytes = [0xec, 0x11];
  for (let p = 0; idx < totalDataBytes; p++) {
    data[idx++] = padBytes[p & 1];
  }
  return interleaveBlocks(data, spec);
}

function bitsToByte(bits: readonly number[], offset: number): number {
  let out = 0;
  for (let i = 0; i < 8; i++) out = (out << 1) | bits[offset + i];
  return out;
}

function appendBits(target: number[], value: number, count: number): void {
  for (let i = count - 1; i >= 0; i--) target.push((value >>> i) & 1);
}

function interleaveBlocks(data: Uint8Array, spec: VersionSpec): Uint8Array {
  const divisor = reedSolomonDivisor(spec.ecPerBlock);
  const dataBlocks: Uint8Array[] = [];
  const ecBlocks: Uint8Array[] = [];
  let offset = 0;
  const blockCount = spec.g1Blocks + spec.g2Blocks;

  for (let b = 0; b < blockCount; b++) {
    const len = b < spec.g1Blocks ? spec.g1Data : spec.g2Data;
    const block = data.subarray(offset, offset + len);
    offset += len;
    dataBlocks.push(block);
    ecBlocks.push(reedSolomonRemainder(block, divisor));
  }

  const maxDataLen = Math.max(spec.g1Data, spec.g2Data);
  const result = new Uint8Array(data.length + blockCount * spec.ecPerBlock);
  let pos = 0;
  for (let i = 0; i < maxDataLen; i++) {
    for (const block of dataBlocks) {
      if (i < block.length) result[pos++] = block[i];
    }
  }
  for (let i = 0; i < spec.ecPerBlock; i++) {
    for (const block of ecBlocks) {
      result[pos++] = block[i];
    }
  }
  return result;
}

function gfMultiply(a: number, b: number): number {
  let x = a;
  let y = b;
  let product = 0;
  for (let i = 0; i < 8; i++) {
    if ((y & 1) !== 0) product ^= x;
    const highBit = x & 0x80;
    x = (x << 1) & 0xff;
    if (highBit !== 0) x ^= 0x1d;
    y >>>= 1;
  }
  return product;
}

function reedSolomonDivisor(degree: number): Uint8Array {
  const poly = new Uint8Array(degree);
  poly[degree - 1] = 1;
  let root = 1;
  for (let i = 0; i < degree; i++) {
    for (let j = 0; j < degree; j++) {
      poly[j] = gfMultiply(poly[j], root);
      if (j + 1 < degree) poly[j] ^= poly[j + 1];
    }
    root = gfMultiply(root, 0x02);
  }
  return poly;
}

function reedSolomonRemainder(data: Uint8Array, divisor: Uint8Array): Uint8Array {
  const result = new Uint8Array(divisor.length);
  for (const byte of data) {
    const factor = byte ^ result[0];
    result.copyWithin(0, 1);
    result[result.length - 1] = 0;
    for (let i = 0; i < divisor.length; i++) {
      result[i] ^= gfMultiply(divisor[i], factor);
    }
  }
  return result;
}

function createBaseMatrix(size: number, spec: VersionSpec): { modules: Uint8Array; isFunction: Uint8Array } {
  const modules = new Uint8Array(size * size);
  const isFunction = new Uint8Array(size * size);

  const setFn = (row: number, col: number, dark: boolean): void => {
    if (row < 0 || col < 0 || row >= size || col >= size) return;
    const idx = row * size + col;
    modules[idx] = dark ? 1 : 0;
    isFunction[idx] = 1;
  };

  for (let i = 0; i < size; i++) {
    setFn(6, i, i % 2 === 0);
    setFn(i, 6, i % 2 === 0);
  }

  drawFinder(setFn, 3, 3);
  drawFinder(setFn, 3, size - 4);
  drawFinder(setFn, size - 4, 3);
  drawAlignmentPatterns(setFn, spec.alignment);
  reserveFormatAndVersion(setFn, size, spec.version);
  return { modules, isFunction };
}

function drawFinder(setFn: (r: number, c: number, dark: boolean) => void, centerRow: number, centerCol: number): void {
  for (let dr = -4; dr <= 4; dr++) {
    for (let dc = -4; dc <= 4; dc++) {
      const dist = Math.max(Math.abs(dr), Math.abs(dc));
      setFn(centerRow + dr, centerCol + dc, dist !== 2 && dist !== 4);
    }
  }
}

function drawAlignmentPatterns(setFn: (r: number, c: number, dark: boolean) => void, centers: readonly number[]): void {
  const last = centers.length - 1;
  for (let i = 0; i <= last; i++) {
    for (let j = 0; j <= last; j++) {
      const onCorner = (i === 0 && j === 0) || (i === 0 && j === last) || (i === last && j === 0);
      if (onCorner) continue;
      for (let dr = -2; dr <= 2; dr++) {
        for (let dc = -2; dc <= 2; dc++) {
          setFn(centers[i] + dr, centers[j] + dc, Math.max(Math.abs(dr), Math.abs(dc)) !== 1);
        }
      }
    }
  }
}

function reserveFormatAndVersion(setFn: (r: number, c: number, dark: boolean) => void, size: number, version: number): void {
  for (let i = 0; i <= 8; i++) {
    if (i !== 6) {
      setFn(8, i, false);
      setFn(i, 8, false);
    }
  }
  for (let i = size - 8; i < size; i++) {
    setFn(8, i, false);
    setFn(i, 8, false);
  }
  setFn(size - 8, 8, true);

  if (version < 7) return;
  let rem = version;
  for (let i = 0; i < 12; i++) {
    rem = (rem << 1) ^ ((rem >>> 11) * 0x1f25);
  }
  const bits = (version << 12) | rem;
  for (let i = 0; i < 18; i++) {
    const dark = ((bits >>> i) & 1) !== 0;
    const a = size - 11 + (i % 3);
    const b = Math.floor(i / 3);
    setFn(a, b, dark);
    setFn(b, a, dark);
  }
}

function placeCodewords(modules: Uint8Array, isFunction: Uint8Array, size: number, codewords: Uint8Array): void {
  let bitIndex = 0;
  const totalBits = codewords.length * 8;
  for (let right = size - 1; right >= 1; right -= 2) {
    if (right === 6) right = 5;
    for (let vert = 0; vert < size; vert++) {
      for (let j = 0; j < 2; j++) {
        const col = right - j;
        const upward = ((right + 1) & 2) === 0;
        const row = upward ? size - 1 - vert : vert;
        const idx = row * size + col;
        if (isFunction[idx] === 0 && bitIndex < totalBits) {
          modules[idx] = (codewords[bitIndex >>> 3] >>> (7 - (bitIndex & 7))) & 1;
          bitIndex++;
        }
      }
    }
  }
}

function pickBestMask(base: Uint8Array, isFunction: Uint8Array, size: number): Uint8Array {
  let bestMask = base;
  let lowestPenalty = Number.POSITIVE_INFINITY;
  for (let mask = 0; mask < 8; mask++) {
    const candidate = applyMask(base, isFunction, size, mask);
    writeFormatBits(candidate, size, mask);
    const penalty = evaluatePenalty(candidate, size);
    if (penalty < lowestPenalty) {
      lowestPenalty = penalty;
      bestMask = candidate;
    }
  }
  return bestMask;
}

const MASK_RULES: readonly ((r: number, c: number) => boolean)[] = [
  (r, c) => (r + c) % 2 === 0,
  (r) => r % 2 === 0,
  (_, c) => c % 3 === 0,
  (r, c) => (r + c) % 3 === 0,
  (r, c) => (Math.floor(r / 2) + Math.floor(c / 3)) % 2 === 0,
  (r, c) => ((r * c) % 2) + ((r * c) % 3) === 0,
  (r, c) => (((r * c) % 2) + ((r * c) % 3)) % 2 === 0,
  (r, c) => (((r + c) % 2) + ((r * c) % 3)) % 2 === 0,
];

function applyMask(base: Uint8Array, isFunction: Uint8Array, size: number, mask: number): Uint8Array {
  const out = new Uint8Array(base);
  const invert = MASK_RULES[mask];
  for (let r = 0; r < size; r++) {
    for (let c = 0; c < size; c++) {
      const idx = r * size + c;
      if (isFunction[idx] === 0 && invert(r, c)) out[idx] ^= 1;
    }
  }
  return out;
}

function writeFormatBits(modules: Uint8Array, size: number, mask: number): void {
  const data = (FORMAT_EC_LEVEL_M << 3) | mask;
  let rem = data;
  for (let i = 0; i < 10; i++) {
    rem = (rem << 1) ^ ((rem >>> 9) * 0x537);
  }
  const bits = ((data << 10) | rem) ^ 0x5412;
  const set = (r: number, c: number, bitPos: number): void => {
    modules[r * size + c] = (bits >>> bitPos) & 1;
  };
  for (let i = 0; i <= 5; i++) set(8, i, 14 - i);
  set(8, 7, 8);
  set(8, 8, 7);
  set(7, 8, 6);
  for (let i = 9; i < 15; i++) set(14 - i, 8, 14 - i);
  for (let i = 0; i < 8; i++) set(8, size - 1 - i, i);
  for (let i = 8; i < 15; i++) set(size - 15 + i, 8, i);
}

function evaluatePenalty(modules: Uint8Array, size: number): number {
  let score = 0;
  let darkCount = 0;
  for (let r = 0; r < size; r++) {
    score += linePenalty(modules, size, r, true);
    score += linePenalty(modules, size, r, false);
    for (let c = 0; c < size; c++) {
      const value = modules[r * size + c];
      darkCount += value;
      if (r + 1 < size && c + 1 < size) {
        const same = value === modules[r * size + c + 1]
          && value === modules[(r + 1) * size + c]
          && value === modules[(r + 1) * size + c + 1];
        if (same) score += 3;
      }
    }
  }
  const k = Math.floor(Math.abs(darkCount * 20 - size * size * 10) / (size * size));
  return score + k * 10;
}

function linePenalty(modules: Uint8Array, size: number, index: number, horizontal: boolean): number {
  let score = 0;
  let runColor = -1;
  let runLength = 0;
  const runs: number[] = [];

  for (let i = 0; i < size; i++) {
    const color = horizontal ? modules[index * size + i] : modules[i * size + index];
    if (color === runColor) {
      runLength++;
      if (runLength === 5) score += 3;
      else if (runLength > 5) score += 1;
    } else {
      if (runLength > 0) runs.push(runLength);
      runColor = color;
      runLength = 1;
    }
  }
  if (runLength > 0) runs.push(runLength);

  const initialColor = horizontal ? modules[index * size] : modules[index];
  return score + finderPatternPenalty(runs, initialColor);
}

// Finder-like 1:1:3:1:1 ratio bounded by 4 light modules on either side.
function finderPatternPenalty(runs: readonly number[], initialColor: number): number {
  let score = 0;
  let color = initialColor;
  for (let i = 0; i + 4 < runs.length; i++, color ^= 1) {
    if (color !== 1) continue;
    const n = runs[i];
    const matchesRatio = runs[i + 1] === n && runs[i + 2] === 3 * n && runs[i + 3] === n && runs[i + 4] === n;
    if (!matchesRatio) continue;
    const leftLight = i > 0 ? runs[i - 1] : 0;
    const rightLight = i + 5 < runs.length ? runs[i + 5] : 0;
    if (leftLight >= 4 * n || rightLight >= 4 * n) score += 40;
  }
  return score;
}

function matrixToSvgPath(modules: Uint8Array, size: number): string {
  const segments: string[] = [];
  for (let r = 0; r < size; r++) {
    for (let c = 0; c < size; c++) {
      if (modules[r * size + c] === 0) continue;
      const start = c;
      while (c + 1 < size && modules[r * size + c + 1] === 1) c++;
      segments.push(`M${start} ${r}h${c - start + 1}v1h-${c - start + 1}z`);
    }
  }
  return segments.join('');
}
