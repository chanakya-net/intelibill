import { inflateSync } from 'node:zlib';

export interface PdfPageArtifact {
  readonly width: number;
  readonly height: number;
  readonly text: string;
}

type FontToUnicodeMap = ReadonlyMap<string, string>;

interface PdfObjectRecord {
  readonly objectId: number;
  readonly dictionary: string;
  readonly stream?: string;
}

export function parsePdfPages(pdfText: string): PdfPageArtifact[] {
  const objects = parsePdfObjects(pdfText);
  const objectsById = new Map(
    objects.map((object): [number, PdfObjectRecord] => [object.objectId, object]),
  );
  const toUnicodeCache = new Map<number, FontToUnicodeMap | null>();
  const pageRecords = objects
    .filter((object) => /\/Type\s*\/Page\b/.test(object.dictionary))
    .sort((a, b) => a.objectId - b.objectId);

  return pageRecords
    .map((pageRecord) => {
      const mediaBox = extractMediaBox(pageRecord.dictionary) ?? {
        width: 0,
        height: 0,
      };
      const contents = parseContents(pageRecord.dictionary)
        .map((objectId) => objectsById.get(objectId))
        .filter((object): object is PdfObjectRecord => Boolean(object));
      const fontMap = buildPageFontMaps(
        extractFontResourceIds(pageRecord.dictionary, objectsById),
        objectsById,
        toUnicodeCache,
      );

      const text = normalizePdfText(
        contents
          .map((content) =>
            content.stream
              ? normalizePdfText(extractPdfTextContent(content, content.dictionary, fontMap))
              : '',
          )
          .join(' '),
      );
      return { ...mediaBox, text };
    })
    .filter((page) => page.width > 0 && page.height > 0);
}

function parsePdfObjects(pdfText: string): PdfObjectRecord[] {
  const objectPattern = /(\d+)\s+\d+\s+obj([\s\S]*?)(?=endobj)/g;
  const objects: PdfObjectRecord[] = [];
  let objectMatch: RegExpExecArray | null;

  while ((objectMatch = objectPattern.exec(pdfText)) !== null) {
    const [, objectId, rawBody] = objectMatch;
    const streamMatch = /stream\r?\n([\s\S]*?)\r?\nendstream/.exec(rawBody);
    objects.push({
      objectId: Number(objectId),
      dictionary: rawBody,
      stream: streamMatch?.[1],
    });
  }
  return objects;
}

function parseContents(pageDictionary: string): number[] {
  const contents = /\/Contents\s+(\[[^\]]*\]|\d+\s+\d+\s+R)/.exec(pageDictionary);
  if (!contents) {
    return [];
  }

  const referenceBlock = contents[1];
  const referenceMatch = Array.from(referenceBlock.matchAll(/(\d+)\s+\d+\s+R/g));
  if (referenceMatch.length > 0) {
    return referenceMatch.map((match) => Number(match[1]));
  }

  const single = /(\d+)\s+\d+\s+R/.exec(referenceBlock);
  return single ? [Number(single[1])] : [];
}

function extractMediaBox(pageDictionary: string): { width: number; height: number } | null {
  const mediaMatch = /\/MediaBox\s*\[([^\]]+)\]/.exec(pageDictionary);
  const values =
    mediaMatch?.[1]
      ?.split(/\s+/)
      .map((value) => Number.parseFloat(value))
      ?.filter((value) => Number.isFinite(value)) ?? [];
  if (values.length < 4) {
    return null;
  }
  return { width: values[2] - values[0], height: values[3] - values[1] };
}

function extractFontResourceIds(
  pageDictionary: string,
  objectsById: Map<number, PdfObjectRecord>,
): Map<string, number> {
  let currentDictionary: string | undefined = pageDictionary;
  const visitedPages = new Set<number>();
  while (currentDictionary) {
    const inlineFontMatch = /\/Font\s*<<([\s\S]*?)>>/.exec(currentDictionary);
    if (inlineFontMatch) {
      return parseFontRefs(inlineFontMatch[1]);
    }

    const resourcesMatch = /\/Resources\s+(\d+)\s+\d+\s+R/.exec(currentDictionary);
    const resourcesObject = resourcesMatch ? objectsById.get(Number(resourcesMatch[1])) : undefined;
    if (resourcesObject) {
      const fontMatch = /\/Font\s*<<([\s\S]*?)>>/.exec(resourcesObject.dictionary);
      if (fontMatch) {
        return parseFontRefs(fontMatch[1]);
      }
      currentDictionary = resourcesObject.dictionary;
      continue;
    }

    const parentObjectId = /\/Parent\s+(\d+)\s+\d+\s+R/.exec(currentDictionary)?.[1];
    if (!parentObjectId) {
      return new Map();
    }

    const parentObject = objectsById.get(Number(parentObjectId));
    if (!parentObject || visitedPages.has(parentObject.objectId)) {
      return new Map();
    }

    visitedPages.add(parentObject.objectId);
    currentDictionary = parentObject.dictionary;
  }
  return new Map();
}

function parseFontRefs(fontSection: string): Map<string, number> {
  const entries = new Map<string, number>();
  const fontMatch = /\/([A-Za-z0-9#]+)\s+(\d+)\s+\d+\s+R/g;
  let fontMatchResult: RegExpExecArray | null;
  while ((fontMatchResult = fontMatch.exec(fontSection)) !== null) {
    const [, fontName, objectId] = fontMatchResult;
    entries.set(fontName, Number(objectId));
  }

  return entries;
}

function buildPageFontMaps(
  fontReferences: Map<string, number>,
  objectsById: Map<number, PdfObjectRecord>,
  toUnicodeCache: Map<number, FontToUnicodeMap | null>,
): Map<string, FontToUnicodeMap> {
  const fontMaps = new Map<string, FontToUnicodeMap>();
  for (const [fontName, fontObjectId] of fontReferences) {
    const unicodeMap = getFontToUnicodeMap(fontObjectId, objectsById, toUnicodeCache);
    if (unicodeMap) {
      fontMaps.set(fontName, unicodeMap);
    }
  }
  return fontMaps;
}

function getFontToUnicodeMap(
  fontObjectId: number,
  objectsById: Map<number, PdfObjectRecord>,
  toUnicodeCache: Map<number, FontToUnicodeMap | null>,
): FontToUnicodeMap | null {
  const cached = toUnicodeCache.get(fontObjectId);
  if (cached !== undefined) {
    return cached;
  }

  const fontObject = objectsById.get(fontObjectId);
  const toUnicodeMatch = /\/ToUnicode\s+(\d+)\s+\d+\s+R/.exec(fontObject?.dictionary ?? '');
  if (!toUnicodeMatch) {
    toUnicodeCache.set(fontObjectId, null);
    return null;
  }

  const toUnicodeObject = objectsById.get(Number(toUnicodeMatch[1]));
  if (!toUnicodeObject) {
    toUnicodeCache.set(fontObjectId, null);
    return null;
  }

  const map = parseToUnicodeMap(toUnicodeObject);
  toUnicodeCache.set(fontObjectId, map.size > 0 ? map : null);
  return map.size > 0 ? map : null;
}

function extractPdfTextContent(
  content: PdfObjectRecord,
  dictionary: string,
  fontMaps: Map<string, FontToUnicodeMap>,
): string {
  const isFlate = /\/Filter\s*\/?\[?[^\]]*\/FlateDecode/.test(dictionary);
  const raw = content.stream ? Buffer.from(content.stream, 'latin1') : Buffer.alloc(0);
  const decoded = isFlate ? inflateSync(raw) : raw;
  const contentText = decoded.toString('latin1');
  const tokenPattern =
    /\/([^\s]+)\s+\d+(?:\.\d+)?\s+Tf|<([0-9A-Fa-f\s]+)>\s+Tj|(\((?:\\.|[^\\)])*\))\s+Tj|\[(.*?)\]\s+TJ|<([0-9A-Fa-f\s]+)>\s+TJ/g;
  const tokens = contentText.matchAll(tokenPattern);
  const textParts: string[] = [];
  let activeFont: string | undefined;
  for (const tokenMatch of tokens) {
    const [, fontName, hexText, literalText, arrayContent, tjHexText] = tokenMatch;
    if (fontName) {
      activeFont = fontName;
      continue;
    }

    if (hexText) {
      textParts.push(decodePdfHexTextByFont(hexText, activeFont, fontMaps));
      continue;
    }

    if (literalText) {
      textParts.push(decodePdfLiteralText(literalText));
      continue;
    }

    const values = tjHexText ? [decodePdfHexTextByFont(tjHexText, activeFont, fontMaps)] : [];
    if (arrayContent) {
      const inlineHexes = Array.from(
        arrayContent.matchAll(/<([0-9A-Fa-f\s]+)>|\((?:\\.|[^\\)])*\)/g),
      );
      const decodedArrayText = inlineHexes
        .map((inlineMatch) =>
          inlineMatch[1]
            ? decodePdfHexTextByFont(inlineMatch[1], activeFont, fontMaps)
            : decodePdfLiteralText(inlineMatch[0]),
        )
        .filter((fragment) => fragment.length > 0)
        .join(' ');
      if (decodedArrayText.length > 0) {
        values.push(decodedArrayText);
      }
    }

    textParts.push(values.filter(Boolean).join(' '));
  }

  return textParts.filter(Boolean).join(' ');
}

function decodePdfHexTextByFont(
  value: string,
  activeFont: string | undefined,
  fontMaps: Map<string, FontToUnicodeMap>,
): string {
  const map = activeFont ? fontMaps.get(activeFont) : undefined;
  if (!map || map.size === 0) {
    return decodePdfHexText(value);
  }

  const normalized = value.replace(/\s+/g, '').toUpperCase();
  if (normalized.length === 0) {
    return '';
  }
  const keyLength = map.keys().next().value?.length ?? 4;
  const hexChunks = chunkHexString(normalized, keyLength);
  const decoded = hexChunks
    .map((chunk) => map.get(chunk) ?? map.get(chunk.padEnd(keyLength, '0')))
    .filter((value) => value !== undefined)
    .join('');
  if (decoded.length > 0) {
    return decoded;
  }

  const utf16Text = decodePdfHexUtf16(value);
  return utf16Text.length > 0 ? utf16Text : decodePdfHexText(value);
}

function chunkHexString(value: string, chunkLength: number): string[] {
  const chunks: string[] = [];
  for (let index = 0; index + chunkLength <= value.length; index += chunkLength) {
    chunks.push(value.slice(index, index + chunkLength));
  }
  return chunks;
}

function parseToUnicodeMap(object: PdfObjectRecord): FontToUnicodeMap {
  const isFlate = /\/Filter\s*\/?\[?[^\]]*\/FlateDecode/.test(object.dictionary);
  const raw = object.stream ? Buffer.from(object.stream, 'latin1') : Buffer.alloc(0);
  const decoded = isFlate ? inflateSync(raw) : raw;
  const cmapText = decoded.toString('latin1');
  const map = new Map<string, string>();
  parseToUnicodeBfchar(cmapText, map);
  parseToUnicodeBfrange(cmapText, map);
  return map;
}

function parseToUnicodeBfchar(cmapText: string, map: Map<string, string>): void {
  const bfcharPattern = /beginbfchar\s*([\s\S]*?)endbfchar/g;
  let blockMatch: RegExpExecArray | null;

  while ((blockMatch = bfcharPattern.exec(cmapText)) !== null) {
    const block = blockMatch[1];
    const mappingPattern = /<([0-9A-Fa-f]+)>\s+<([0-9A-Fa-f]+)>/g;
    let mappingMatch: RegExpExecArray | null;
    while ((mappingMatch = mappingPattern.exec(block)) !== null) {
      const [, source, mapped] = mappingMatch;
      map.set(source.toUpperCase(), decodeUnicodeHexToText(mapped));
    }
  }
}

function parseToUnicodeBfrange(cmapText: string, map: Map<string, string>): void {
  const bfrangePattern = /beginbfrange\s*([\s\S]*?)endbfrange/g;
  let blockMatch: RegExpExecArray | null;

  while ((blockMatch = bfrangePattern.exec(cmapText)) !== null) {
    const block = blockMatch[1];
    const lines = block.split(/\r?\n/);
    for (const line of lines) {
      addUnicodeRange(line, map);
    }
  }
}

function addUnicodeRange(line: string, map: Map<string, string>): void {
  const tokens = line.match(/<[^>]+>|\[[^\]]*\]/g);
  if (!tokens || tokens.length < 3) {
    return;
  }

  const sourceStart = tokens[0]?.replace(/[<>]/g, '');
  const sourceEnd = tokens[1]?.replace(/[<>]/g, '');
  if (!sourceStart || !sourceEnd) {
    return;
  }

  const destinationRange = tokens[2];
  const rangeStart = Number.parseInt(sourceStart, 16);
  const rangeEnd = Number.parseInt(sourceEnd, 16);
  if (!Number.isFinite(rangeStart) || !Number.isFinite(rangeEnd) || rangeStart > rangeEnd) {
    return;
  }

  const destinationTokens = destinationRange.startsWith('[')
    ? Array.from(destinationRange.matchAll(/<([^>]+)>/g)).map((match) => match[1])
    : [destinationRange.replace(/[<>]/g, '')];
  if (destinationTokens.length === 0) {
    return;
  }

  for (let sourceCode = rangeStart; sourceCode <= rangeEnd; sourceCode += 1) {
    const target = normalizeBfrangeDestination(destinationTokens, sourceCode, rangeStart);
    if (target.length > 0) {
      map.set(sourceCode.toString(16).toUpperCase().padStart(sourceStart.length, '0'), target);
    }
  }
}

function normalizeBfrangeDestination(
  destinations: readonly string[],
  sourceCode: number,
  rangeStart: number,
): string {
  if (destinations.length > 1) {
    const destination = destinations[sourceCode - rangeStart];
    return destination ? decodeUnicodeHexToText(destination) : '';
  }

  const destinationText = destinations[0] ? decodeUnicodeHexToText(destinations[0]) : '';
  if (destinationText.length <= 1) {
    const offsetCode = destinationText.codePointAt(0);
    return offsetCode === undefined
      ? ''
      : String.fromCodePoint(offsetCode + (sourceCode - rangeStart));
  }

  if (sourceCode === rangeStart) {
    return destinationText;
  }

  return '';
}

function decodeUnicodeHexToText(value: string): string {
  const cleaned = value.replace(/\s+/g, '');
  let decoded = '';
  for (let index = 0; index + 3 < cleaned.length; index += 4) {
    const code = Number.parseInt(cleaned.slice(index, index + 4), 16);
    if (!Number.isNaN(code)) {
      decoded += String.fromCodePoint(code);
    }
  }
  return decoded;
}

function decodePdfLiteralText(token: string): string {
  const raw = token.slice(1, -1);
  let value = '';

  for (let index = 0; index < raw.length; index += 1) {
    const char = raw[index];
    if (char !== '\\') {
      value += char;
      continue;
    }

    const escape = raw[index + 1];
    if (!escape) {
      break;
    }

    index += 1;
    if (/\d/.test(escape)) {
      const octal = `${escape}${raw[index + 1] ?? ''}${raw[index + 2] ?? ''}`.replace(
        /[^0-7].*/,
        '',
      );
      index += octal.length - 1;
      value += String.fromCharCode(Number.parseInt(octal, 8));
      continue;
    }

    value +=
      {
        n: '\n',
        r: '\r',
        t: '\t',
        b: '\b',
        f: '\f',
        '(': '(',
        ')': ')',
        '\\': '\\',
      }[escape] ?? escape;
  }
  return value;
}

function decodePdfHexText(value: string): string {
  const tokens = value.replace(/\s+/g, '');
  const pairs = tokens.length % 2 === 0 ? tokens : `${tokens}0`;
  let decoded = '';
  for (let index = 0; index < pairs.length; index += 2) {
    const byte = Number.parseInt(pairs.slice(index, index + 2), 16);
    decoded += Number.isNaN(byte) ? '' : String.fromCharCode(byte);
  }
  return decoded;
}

function decodePdfHexUtf16(value: string): string {
  const tokens = value.replace(/\s+/g, '');
  if (tokens.length % 4 !== 0) {
    return '';
  }

  let decoded = '';
  for (let index = 0; index + 3 < tokens.length; index += 4) {
    const codePoint = Number.parseInt(tokens.slice(index, index + 4), 16);
    if (!Number.isNaN(codePoint)) {
      decoded += String.fromCodePoint(codePoint);
    }
  }
  return decoded;
}

export function normalizePdfText(text: string): string {
  return text
    .replaceAll('\u0000', '')
    .replace(/\s+/g, '')
    .trim();
}

interface PdfPageBox {
  readonly width: number;
  readonly height: number;
}

export function extractMediaBoxesPt(pdfText: string): PdfPageBox[] {
  const pattern = /\/MediaBox\s*\[\s*([\d.]+)\s+([\d.]+)\s+([\d.]+)\s+([\d.]+)\s*\]/g;
  const boxes: PdfPageBox[] = [];
  let match: RegExpExecArray | null;
  while ((match = pattern.exec(pdfText)) !== null) {
    const [, x0, y0, x1, y1] = match;
    boxes.push({ width: Number(x1) - Number(x0), height: Number(y1) - Number(y0) });
  }
  return boxes;
}
