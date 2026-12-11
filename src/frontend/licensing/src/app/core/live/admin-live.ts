import { HttpTransportType, HubConnectionBuilder, LogLevel } from '@microsoft/signalr';

const channelGrants = {
  '/api/admin/live/finance': 'billing',
  '/api/admin/live/registered-shops': 'shop-registrations.read',
} as const;
type Channel = keyof typeof channelGrants;
type AuthorityLoss = 'session' | 'grant';

export async function probeAdminLiveAccess(path: Channel, sessionId: string, signal: AbortSignal): Promise<AuthorityLoss | null> {
  const status = await fetch('/api/admin/auth/session', { credentials: 'same-origin', cache: 'no-store', signal });
  if (status.status === 401 || status.status === 403) return 'session';
  if (!status.ok) return null;
  const snapshot = await status.json();
  if (snapshot.sessionId !== sessionId) return 'session';
  return snapshot.capabilities?.includes(channelGrants[path]) ? null : 'grant';
}

/** Only the authorized HTTP read returns records. Every fresh WebSocket subscription receives a catch-up hint. */
export function connectAdminLive(
  path: Channel,
  sessionId: string,
  changed: () => void,
  accessEnded: (loss: AuthorityLoss) => void,
): () => void {
  const socket = new HubConnectionBuilder()
    .withUrl(path, { transport: HttpTransportType.WebSockets, skipNegotiation: true })
    .configureLogging(LogLevel.None)
    .build();
  let stopped = false;
  let retry: ReturnType<typeof setTimeout> | undefined;
  let failures = 0;
  const checks = new AbortController();
  let connecting = false;

  function ended(loss: AuthorityLoss): void {
    if (stopped) return;
    stop();
    accessEnded(loss);
  }

  async function reconnect(): Promise<void> {
    if (stopped || retry !== undefined || connecting) return;
    // A refused WebSocket upgrade hides its HTTP status. Check the current cookie without triggering an idle session renewal.
    try {
      const loss = await probeAdminLiveAccess(path, sessionId, checks.signal);
      if (loss) {
        ended(loss);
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
  socket.onclose(() => {
    void reconnect();
  });
  void start();
  return stop;
}
