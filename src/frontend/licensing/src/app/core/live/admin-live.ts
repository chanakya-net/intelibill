import { HttpTransportType, HubConnectionBuilder, LogLevel } from '@microsoft/signalr';

/** Only the authorized HTTP read returns records. Every fresh WebSocket subscription receives a catch-up hint. */
export function connectAdminLive(path: string, sessionId: string, changed: () => void, accessEnded: () => void): () => void {
  const socket = new HubConnectionBuilder()
    .withUrl(path, { transport: HttpTransportType.WebSockets, skipNegotiation: true })
    .configureLogging(LogLevel.None)
    .build();
  let stopped = false;
  let retry: ReturnType<typeof setTimeout> | undefined;
  let failures = 0;
  const checks = new AbortController();
  let connecting = false;

  function ended(): void {
    if (stopped) return;
    stop();
    accessEnded();
  }

  async function reconnect(): Promise<void> {
    if (stopped || retry !== undefined || connecting) return;
    // A refused WebSocket upgrade hides its HTTP status. Check the current cookie without triggering an idle session renewal.
    try {
      const status = await fetch('/api/admin/auth/session', { credentials: 'same-origin', cache: 'no-store', signal: checks.signal });
      if (stopped) return;
      if (status.status === 401 || status.status === 403 || (status.ok && (await status.json()).sessionId !== sessionId)) {
        ended();
        return;
      }
    } catch {
      // A disconnected browser catches up from the durable cursor when the route becomes reachable again.
    }
    if (stopped || retry !== undefined) return;
    const delay = Math.min(30000, 500 * 2 ** Math.min(failures++, 6));
    retry = setTimeout(() => {
      retry = undefined;
      void start();
    }, delay);
  }

  async function start(): Promise<void> {
    if (stopped || connecting) return;
    connecting = true;
    try {
      await socket.start();
      if (stopped) {
        await socket.stop();
        return;
      }
      await socket.send('Subscribe', sessionId);
    } catch {
      await socket.stop();
    } finally {
      connecting = false;
      if (socket.state === 'Disconnected') void reconnect();
    }
  }

  function stop(): void {
    stopped = true;
    checks.abort();
    clearTimeout(retry);
    void socket.stop();
  }

  socket.on('Changed', () => {
    if (stopped) return;
    failures = 0;
    changed();
  });
  socket.on('AccessEnded', ended);
  socket.onclose(() => { void reconnect(); });
  void start();
  return stop;
}
