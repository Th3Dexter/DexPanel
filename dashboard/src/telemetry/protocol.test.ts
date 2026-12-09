import { describe, expect, it } from 'vitest';
import { hwRequestMessage, parseServerMessage } from './protocol';

const hello = {
  v: 1,
  type: 'hello',
  agentVersion: '0.1.0',
  hostname: 'DEX-PC',
  sessionId: 'abc123',
  heartbeatIntervalSeconds: 10,
  enabledModules: ['cpu', 'gpu'],
  intervals: { hardwareMs: 1000, systemMs: 1000, storageNetworkMs: 1000, processesMs: 2000 },
  environment: { isWindows: true, isElevated: true, pawnIoInstalled: true, pawnIoVersion: '2.0.0' },
  sensors: { 'cpu.tempC': 'ok', 'gpu.powerW': 'unavailable' },
};

describe('parseServerMessage', () => {
  it('accepts a valid hello', () => {
    expect(parseServerMessage(JSON.stringify(hello))?.type).toBe('hello');
  });

  it('accepts ping and error', () => {
    expect(parseServerMessage('{"v":1,"type":"ping","ts":123}')?.type).toBe('ping');
    expect(parseServerMessage('{"v":1,"type":"error","code":"auth_failed","message":"x"}')?.type).toBe('error');
  });

  it.each([
    ['not json', 'nope'],
    ['array', '[]'],
    ['wrong version', JSON.stringify({ ...hello, v: 2 })],
    ['unknown type', '{"v":1,"type":"mystery"}'],
    ['hello missing hostname', JSON.stringify({ ...hello, hostname: undefined })],
    ['hello with bad intervals', JSON.stringify({ ...hello, intervals: { hardwareMs: 'fast' } })],
    ['hello with zero heartbeat', JSON.stringify({ ...hello, heartbeatIntervalSeconds: 0 })],
    ['ping without ts', '{"v":1,"type":"ping"}'],
  ])('rejects %s', (_name, raw) => {
    expect(parseServerMessage(raw)).toBeNull();
  });

  it('rejects hello without sensor environment', () => {
    expect(parseServerMessage(JSON.stringify({ ...hello, environment: undefined }))).toBeNull();
    expect(parseServerMessage(JSON.stringify({ ...hello, sensors: { x: 1 } }))).toBeNull();
  });

  const frame = {
    v: 1,
    type: 'telemetry',
    seq: 5,
    ts: 1764602400000,
    systemUptimeSeconds: 3600,
    cpu: {
      name: 'AMD Ryzen 9 7900X 12-Core Processor',
      loadPct: 12.5,
      tempC: null,
      clockMHz: 5120.3,
      maxClockMHz: 5450,
      powerW: null,
      cores: [{ index: 1, loadPct: 20, clockMHz: null }],
    },
    gpu: null,
    ram: { totalMB: 32000, usedMB: 9000, availableMB: 23000, loadPct: 28.1 },
    storage: {
      drives: [
        {
          name: 'C:',
          label: null,
          fileSystem: 'NTFS',
          totalGB: 1863,
          usedGB: 900,
          freeGB: 963,
          usedPct: 48.3,
          readBps: null,
          writeBps: 1200.5,
          activePct: 2,
        },
      ],
    },
    network: { adapters: ['Ethernet'], downloadBps: 125000, uploadBps: null, totalReceivedBytes: 1e9, totalSentBytes: 2e8 },
    processes: {
      count: 312,
      byCpu: null,
      byMemory: [{ name: 'chrome', instances: 23, cpuPct: null, memoryMB: 2450.3 }],
    },
  };

  it('accepts telemetry with null metrics and null modules', () => {
    const m = parseServerMessage(JSON.stringify(frame));
    expect(m?.type).toBe('telemetry');
  });

  it.each([
    ['string metric', { ...frame, ram: { ...frame.ram, usedMB: '9000' } }],
    ['missing module key value type', { ...frame, gpu: 'none' }],
    ['bad core entry', { ...frame, cpu: { ...frame.cpu, cores: [{ index: 'one' }] } }],
    ['missing seq', { ...frame, seq: undefined }],
    ['bad drive', { ...frame, storage: { drives: [{ name: 'C:' }] } }],
    ['string network rate', { ...frame, network: { ...frame.network, downloadBps: '1 MB/s' } }],
    ['process without memory', { ...frame, processes: { ...frame.processes, byMemory: [{ name: 'x', instances: 1, cpuPct: 1 }] } }],
    ['missing storage key', { ...frame, storage: undefined }],
  ])('rejects telemetry with %s', (_n, bad) => {
    expect(parseServerMessage(JSON.stringify(bad))).toBeNull();
  });

  it('rejects non-string frames', () => {
    expect(parseServerMessage(new ArrayBuffer(4))).toBeNull();
  });
});

describe('devices message', () => {
  const ok = {
    v: 1,
    type: 'devices',
    devices: [
      { id: 'a1', name: 'WH-1000XM4', kind: 'headphones', connection: 'bluetooth', connected: true, batteryPct: 80, signalPct: null },
    ],
  };
  it('accepts a valid list', () => {
    expect(parseServerMessage(JSON.stringify(ok))?.type).toBe('devices');
  });
  it('rejects unknown kinds and out-of-range battery', () => {
    const bad = (patch: object) => JSON.stringify({ ...ok, devices: [{ ...ok.devices[0], ...patch }] });
    expect(parseServerMessage(bad({ kind: 'toaster' }))).toBeNull();
    expect(parseServerMessage(bad({ batteryPct: 120 }))).toBeNull();
    expect(parseServerMessage(bad({ connection: 'usb' }))).toBeNull();
  });
});

describe('hardware summary', () => {
  const report = {
    v: 1,
    type: 'hwReport',
    generatedAt: 1,
    system: {
      os: 'Windows 11 Pro',
      version: '24H2',
      build: 26100,
      manufacturer: null,
      model: null,
      isLaptop: false,
      powerPlan: 'balanced',
      uptimeHours: 2,
    },
    cpu: { name: 'Ryzen', cores: 8, threads: 16, maxClockMHz: 4200, socket: 'AM5' },
    gpus: [
      { name: 'RTX 4070', vramMB: 12282, driverVersion: '1', driverDate: '2026-10-01', pcieWidth: 16, pcieMaxWidth: 16, primary: true },
    ],
    board: null,
    memory: { totalMB: 32768, kind: 'DDR5', slots: 4, channels: 'dual', modules: [] },
    disks: [{ model: 'Samsung', kind: 'nvme', sizeGB: 2000, health: 'ok', wearPct: 3, tempC: 40, system: true, volumes: [] }],
    power: { peakCpuW: 100, peakGpuW: 200, estimatedLoadW: 350, recommendedW: 500, psuW: null },
    findings: [{ id: 'memory.channels', severity: 'good', area: 'memory', title: 'Dual-channel memory', detail: '…' }],
    score: 100,
    games: [
      {
        id: 'worldoftanks',
        name: 'World of Tanks',
        state: 'testing',
        minutes: 12,
        testMinutes: 20,
        lastPlayed: 1,
        score: 88,
        rating: 'excellent',
        avgFps: 159,
        lowFps: 57,
        refreshHz: 165,
        gpu: { avg: 95, max: 99 },
        cpu: { avg: 24, max: 37 },
        coreMax: 80,
        ram: { avg: 68, max: 70 },
        gpuTempMax: 72,
        cpuTempMax: 82,
        gpuPct: 91,
        cpuPct: 0,
        otherPct: 9,
        verdict: null,
      },
    ],
    gameTesting: true,
  };

  it('accepts a valid report and rejects broken ones', () => {
    expect(parseServerMessage(JSON.stringify(report))?.type).toBe('hwReport');
    expect(parseServerMessage(JSON.stringify({ ...report, score: '100' }))).toBeNull();
    expect(
      parseServerMessage(JSON.stringify({ ...report, findings: [{ id: 'x', severity: 'awful', area: 'a', title: 't', detail: 'd' }] })),
    ).toBeNull();
    expect(parseServerMessage(JSON.stringify({ ...report, games: [{ ...report.games[0], state: 'running' }] }))).toBeNull();
  });

  it('asks for it with only the options given', () => {
    expect(JSON.parse(hwRequestMessage())).toEqual({ v: 1, type: 'hwRequest' });
    expect(JSON.parse(hwRequestMessage({ gameTesting: true, retest: 'cs2' }))).toEqual({
      v: 1,
      type: 'hwRequest',
      gameTesting: true,
      target: 'cs2',
    });
  });
});
