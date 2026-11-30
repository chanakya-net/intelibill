interface Page<Row> {
  readonly items: readonly Row[];
  readonly nextCursor: string | null;
}

/** Follow the new continuation chain until the previously visible rows have been replaced. */
export async function readVisibleFinancePages<T extends Page<unknown>>(
  count: number,
  read: (cursor: string | null) => Promise<T>,
  current: () => boolean,
) {
  let cursor: string | null = null;
  const seen = new Set<string>();
  const items: T['items'][number][] = [];
  do {
    const page = await read(cursor);
    if (!current()) return null;
    items.push(...page.items);
    cursor = page.nextCursor;
    if (cursor && seen.has(cursor)) throw new Error('Repeated finance page');
    if (!cursor || !page.items.length || items.length >= count) return { page, items };
    seen.add(cursor);
  } while (current());
  return null;
}
