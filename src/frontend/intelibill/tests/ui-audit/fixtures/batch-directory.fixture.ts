export function batchPage<T>(items: readonly T[], pageNumber = 1, pageSize = 10) {
  const start = (pageNumber - 1) * pageSize;
  return { items: items.slice(start, start + pageSize), totalCount: items.length, pageNumber, pageSize };
}

export function isBatchPageUrl(url: URL): boolean {
  return url.pathname === '/api/inventory/batches/page';
}
