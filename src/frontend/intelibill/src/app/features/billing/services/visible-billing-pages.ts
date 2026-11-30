export interface VisibleBillingPage<T, Cursor> {
  readonly items: readonly T[];
  readonly next: Cursor;
}

/** Re-reads at least the number of rows already visible, following fresh cursors from the first page. */
export async function readVisibleBillingPages<T, Cursor>(
  initial: Cursor,
  minimum: number,
  read: (cursor: Cursor) => Promise<VisibleBillingPage<T, Cursor>>,
  current: () => boolean,
): Promise<VisibleBillingPage<T, Cursor>> {
  const visited = new Set([initial]);
  const items: T[] = [];
  let cursor = initial;
  do {
    const page = await read(cursor);
    items.push(...page.items);
    cursor = page.next;
    if (cursor == null) break;
    if (visited.has(cursor)) throw new Error('Repeated billing page');
    visited.add(cursor);
  } while (current() && items.length < minimum);
  return { items, next: cursor };
}
