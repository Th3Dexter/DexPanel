import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { TelemetryClient, type Environment, type SocketLike } from './client';
import { reconnectDelay } from './backoff';

const TOKEN = 'TtaHjdcoILs-6oh2s_Z4k_IXdkAyY6aZynf4JTN7AIs';
const HELLO = JSON.stringify({
  v: 1,
  type: 'hello',
  agentVersion: '0.1.0',
  hostname: 'DEX-PC',
  sessionId: 's1',
  heartbeatIntervalSeconds: 10,
  enabledModules: ['cpu'],
  intervals: { hardwareMs: 1000, systemMs: 1000, storageNetworkMs: 1000, processesMs: 2000 },
  environment: { isWindows: true, isElevated: true, pawnIoInstalled: true, pawnIoVersion: null },
  sensors: {},
});

class FakeSocket implements SocketLike {
  readyState = 0;
  sent: string[] = [];
  closedWith: number | null = null;
  onopen: SocketLike['onopen'] = null;
  onmessage: SocketLike['onmessage'] = null;
  onclose: SocketLike['onclose'] = null;
  onerror: SocketLike['onerror'] = null;
  send(d: string) {
    this.sent.push(d);
  }
  close(code = 1000) {
    this.closedWith = code;
    this.readyState = 3;
  }
  // test helpers
  open() {
    this.readyState = 1;
    this.onopen?.({});
  }
  receive(data: string) {
    this.onmessage?.({ data });
  }
  serverClose(code = 1006) {
    this.readyState = 3;
    this.onclose?.({ code, reason: '' });
  }
}

function setup(opts: { token?: string | null; online?: boolean } = {}) {
  const sockets: FakeSocket[] = [];
  let resume: (() => void) | null = null;
  let online = opts.online ?? true;
  let token = opts.token === undefined ? TOKEN : opts.token;
  const env: Environment = {
    createSocket: () => {
      const s = new FakeSocket();
      sockets.push(s);
      return s;
    },
    isOnline: () => online,
    onResume: (l) => {
      resume = l;
      return () => (resume = null);
    },
    now: () => Date.now(),
  };
  const client = new TelemetryClient({ url: 'ws://test/ws', clientId: 'client-abc', getToken: () => token, env });
  return {
    client,
    sockets,
    last: () => sockets[sockets.length - 1]!,
    resume: () => resume?.(),
    setOnline: (v: boolean) => (online = v),
    setToken: (t: string | null) => (token = t),
  };
}

describe('TelemetryClient', () => {
  beforeEach(() => {
    vi.useFakeTimers();
    vi.spyOn(Math, 'random').mockReturnValue(0.5); // no jitter
  });
  afterEach(() => {
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  it('is unpaired without a token and opens no socket', () => {
    const t = setup({ token: null });
    t.client.start();
    expect(t.client.getSnapshot().status).toBe('unpaired');
    expect(t.sockets).toHaveLength(0);
  });

  it('authenticates on open and becomes connected on hello', () => {
    const t = setup();
    t.client.start();
    t.last().open();
    expect(JSON.parse(t.last().sent[0]!)).toEqual({ v: 1, type: 'auth', token: TOKEN, clientId: 'client-abc' });
    t.last().receive(HELLO);
    const s = t.client.getSnapshot();
    expect(s.status).toBe('connected');
    expect(s.hello?.hostname).toBe('DEX-PC');
  });

  it('answers ping with pong', () => {
    const t = setup();
    t.client.start();
    t.last().open();
    t.last().receive(HELLO);
    t.last().receive('{"v":1,"type":"ping","ts":42}');
    expect(JSON.parse(t.last().sent.at(-1)!)).toEqual({ v: 1, type: 'pong', ts: 42 });
  });

  it('publishes telemetry on its own channel without touching connection state', () => {
    const t = setup();
    t.client.start();
    t.last().open();
    t.last().receive(HELLO);
    const before = t.client.getSnapshot();
    let telemetryEvents = 0;
    t.client.subscribeTelemetry(() => telemetryEvents++);
    const frame = (seq: number, ts: number) =>
      JSON.stringify({ v: 1, type: 'telemetry', seq, ts, systemUptimeSeconds: 1, cpu: null, gpu: null, ram: null, storage: null, network: null, processes: null });

    t.last().receive(frame(1, 1000));
    t.last().receive(frame(2, 2000));
    t.last().receive(frame(2, 2000)); // duplicate ignored

    expect(telemetryEvents).toBe(2);
    expect(t.client.getTelemetry()?.seq).toBe(2);
    expect(t.client.getSnapshot().status).toBe(before.status);
  });

  it('ignores malformed frames', () => {
    const t = setup();
    t.client.start();
    t.last().open();
    t.last().receive('{"v":1,"type":"hello"}');
    t.last().receive('garbage');
    expect(t.client.getSnapshot().status).toBe('connecting');
  });

  it('reconnects with backoff after the socket drops', () => {
    const t = setup();
    t.client.start();
    t.last().open();
    t.last().receive(HELLO);
    t.last().serverClose(1006);

    expect(t.client.getSnapshot().status).toBe('reconnecting');
    expect(t.sockets).toHaveLength(1);
    vi.advanceTimersByTime(reconnectDelay(0) - 1);
    expect(t.sockets).toHaveLength(1);
    vi.advanceTimersByTime(1);
    expect(t.sockets).toHaveLength(2);
  });

  it('never holds more than one socket, even when resume fires repeatedly', () => {
    const t = setup();
    t.client.start();
    t.last().serverClose(1006);
    t.resume();
    t.resume();
    t.resume();
    expect(t.sockets).toHaveLength(2);
    vi.advanceTimersByTime(5_000);
    expect(t.sockets).toHaveLength(2); // pending retry was cancelled by the resume
  });

  it('gives up on a socket that opens but never answers, then retries', () => {
    const t = setup();
    t.client.start();
    t.last().open(); // auth sent, but no hello ever arrives
    vi.advanceTimersByTime(11_000);
    expect(t.sockets[0]!.closedWith).toBe(4000);
    expect(t.client.getSnapshot().lastError).toBe('Agent did not respond.');
  });

  it('stops retrying when the token is rejected', () => {
    const t = setup();
    t.client.start();
    t.last().open();
    t.last().receive('{"v":1,"type":"error","code":"auth_failed","message":"Invalid pairing token."}');
    t.last().serverClose(1008);
    expect(t.client.getSnapshot().status).toBe('unauthorized');
    vi.advanceTimersByTime(60_000);
    expect(t.sockets).toHaveLength(1);
  });

  it('does not fight another window after being replaced', () => {
    const t = setup();
    t.client.start();
    t.last().open();
    t.last().receive(HELLO);
    t.last().receive('{"v":1,"type":"error","code":"replaced","message":"x"}');
    t.last().serverClose(1000);
    vi.advanceTimersByTime(60_000);
    expect(t.client.getSnapshot().status).toBe('replaced');
    expect(t.sockets).toHaveLength(1);
  });

  it('detects a silently dead socket via the heartbeat watchdog', () => {
    const t = setup();
    t.client.start();
    t.last().open();
    t.last().receive(HELLO);
    vi.advanceTimersByTime(26_000); // > 2.5 × 10 s heartbeat with no ping
    expect(t.last().closedWith).toBe(4000);
    expect(t.client.getSnapshot().status).toBe('reconnecting');
  });

  it('heartbeats keep the connection alive', () => {
    const t = setup();
    t.client.start();
    t.last().open();
    t.last().receive(HELLO);
    for (let i = 0; i < 6; i++) {
      vi.advanceTimersByTime(10_000);
      t.last().receive(`{"v":1,"type":"ping","ts":${i}}`);
    }
    expect(t.client.getSnapshot().status).toBe('connected');
    expect(t.sockets).toHaveLength(1);
  });

  it('waits for the network when offline and reconnects on resume', () => {
    const t = setup({ online: false });
    t.client.start();
    expect(t.client.getSnapshot().status).toBe('offline');
    expect(t.sockets).toHaveLength(0);
    t.setOnline(true);
    t.resume();
    expect(t.sockets).toHaveLength(1);
  });

  it('re-pairing resets an unauthorized client', () => {
    const t = setup();
    t.client.start();
    t.last().open();
    t.last().receive('{"v":1,"type":"error","code":"auth_failed","message":"x"}');
    t.last().serverClose(1008);
    t.client.reconnectNow();
    expect(t.sockets).toHaveLength(2);
    expect(t.client.getSnapshot().status).toBe('connecting');
  });
});

describe('reconnectDelay', () => {
  it('grows exponentially and caps at 10 s', () => {
    const noJitter = () => 0.5;
    expect(reconnectDelay(0, noJitter)).toBe(500);
    expect(reconnectDelay(1, noJitter)).toBe(1000);
    expect(reconnectDelay(4, noJitter)).toBe(8000);
    expect(reconnectDelay(10, noJitter)).toBe(10_000);
  });

  it('applies at most ±20 % jitter', () => {
    expect(reconnectDelay(2, () => 0)).toBe(1600);
    expect(reconnectDelay(2, () => 0.999999)).toBe(2400);
  });
});
