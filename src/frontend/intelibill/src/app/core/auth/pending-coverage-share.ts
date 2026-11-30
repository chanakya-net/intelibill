const COVERAGE_SHARE_KEY = 'intelibill.coverage.share';
const COVERAGE_SHARE_PATH = /^\/billing\/share\/(shop|account)\/([a-fA-F0-9]{8}(?:-[a-fA-F0-9]{4}){3}-[a-fA-F0-9]{12})$/;

function coverageSharePath(value: string | null): string | null {
  const match = value?.match(COVERAGE_SHARE_PATH);
  return match ? `/billing/share/${match[1]}/${match[2].toLowerCase()}` : null;
}

export function rememberCoverageShare(url: string): void {
  const path = coverageSharePath(url);
  if (!path) return;
  try {
    sessionStorage.setItem(COVERAGE_SHARE_KEY, path);
  } catch {
    /* Session storage unavailable. */
  }
}

export function takeCoverageShare(): string | null {
  try {
    const path = sessionStorage.getItem(COVERAGE_SHARE_KEY);
    sessionStorage.removeItem(COVERAGE_SHARE_KEY);
    return coverageSharePath(path);
  } catch {
    return null;
  }
}
