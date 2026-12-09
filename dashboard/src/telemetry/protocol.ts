// Wire protocol v1 — mirrors agent/src/DexPanel.Contracts. See schema/telemetry.v1.md.

export const SCHEMA_VERSION = 1;

export interface MonitoringIntervals {
  hardwareMs: number;
  systemMs: number;
  storageNetworkMs: number;
  processesMs: number;
}

export type SensorStatus = 'ok' | 'unavailable' | 'requiresAdmin' | 'driverMissing' | 'disabled' | 'unsupported';

export interface SensorEnvironment {
  isWindows: boolean;
  isElevated: boolean;
  pawnIoInstalled: boolean;
  pawnIoVersion: string | null;
}

export interface HelloMessage {
  v: 1;
  type: 'hello';
  agentVersion: string;
  hostname: string;
  sessionId: string;
  heartbeatIntervalSeconds: number;
  enabledModules: string[];
  intervals: MonitoringIntervals;
  environment: SensorEnvironment;
  /** "module.metric" → availability. Missing key = not reported yet. */
  sensors: Record<string, SensorStatus | (string & {})>;
}

/** Every metric is number | null. null = the agent could not read it (never 0 as a stand-in). */
export type Metric = number | null;

export interface CoreTelemetry {
  index: number;
  loadPct: Metric;
  clockMHz: Metric;
}

export interface CpuTelemetry {
  name: string | null;
  loadPct: Metric;
  tempC: Metric;
  clockMHz: Metric;
  maxClockMHz: Metric;
  powerW: Metric;
  cores: CoreTelemetry[];
  /** CPU fan speed (motherboard header), RPM. Absent from agents before 1.3. */
  fanRpm?: Metric;
  /** Why fanRpm is missing: still finding the CPU fan, or no fan speeds readable. */
  fanState?: 'learning' | 'none' | 'unreported' | null;
}

export interface GpuTelemetry {
  name: string | null;
  loadPct: Metric;
  tempC: Metric;
  hotspotC: Metric;
  vramUsedMB: Metric;
  vramTotalMB: Metric;
  coreClockMHz: Metric;
  memoryClockMHz: Metric;
  powerW: Metric;
}

export interface RamTelemetry {
  totalMB: Metric;
  usedMB: Metric;
  availableMB: Metric;
  loadPct: Metric;
}

export interface DriveTelemetry {
  name: string;
  label: string | null;
  fileSystem: string | null;
  totalGB: Metric;
  usedGB: Metric;
  freeGB: Metric;
  usedPct: Metric;
  readBps: Metric;
  writeBps: Metric;
  activePct: Metric;
}

export interface StorageTelemetry {
  drives: DriveTelemetry[];
}

export interface NetworkTelemetry {
  adapters: string[];
  downloadBps: Metric;
  uploadBps: Metric;
  totalReceivedBytes: Metric;
  totalSentBytes: Metric;
  /** Round trip to pingTarget, ms (median of the last few replies). Absent from agents before 1.3. */
  pingMs?: Metric;
  /** Mean difference between consecutive replies, ms. */
  jitterMs?: Metric;
  /** Pings without a reply over the last 30 s, %. */
  lossPct?: Metric;
  /** Round trip to the router, ms. */
  gatewayPingMs?: Metric;
  /** Internet host being pinged; null when internet ping is off. */
  pingTarget?: string | null;
}

export interface ProcessEntry {
  name: string;
  instances: number;
  /** null when the agent could not read this process's CPU time. */
  cpuPct: Metric;
  memoryMB: number;
}

export interface ProcessesTelemetry {
  count: number;
  /** null on the first sample: CPU usage needs two samples. */
  byCpu: ProcessEntry[] | null;
  byMemory: ProcessEntry[];
}

export interface TelemetryMessage {
  v: 1;
  type: 'telemetry';
  seq: number;
  ts: number;
  systemUptimeSeconds: number;
  cpu: CpuTelemetry | null;
  gpu: GpuTelemetry | null;
  ram: RamTelemetry | null;
  storage: StorageTelemetry | null;
  network: NetworkTelemetry | null;
  processes: ProcessesTelemetry | null;
}

export interface PingMessage {
  v: 1;
  type: 'ping';
  ts: number;
}

export type ErrorCode =
  | 'auth_required'
  | 'auth_failed'
  | 'auth_timeout'
  | 'invalid_message'
  | 'unsupported_version'
  | 'replaced'
  | 'server_full'
  | 'heartbeat_timeout';

export interface ErrorMessage {
  v: 1;
  type: 'error';
  code: ErrorCode | (string & {});
  message: string;
}

// ── media & audio (from DexPanel Companion on the PC) ──
export type MediaStatus = 'playing' | 'paused' | 'stopped';
export type RepeatMode = 'none' | 'track' | 'list';

export interface MediaMessage {
  v: 1;
  type: 'media';
  available: boolean;
  source: string | null;
  sourceName: string | null;
  title: string | null;
  artist: string | null;
  album: string | null;
  status: MediaStatus;
  positionMs: number | null;
  durationMs: number | null;
  canPlayPause: boolean;
  canNext: boolean;
  canPrevious: boolean;
  canSeek: boolean;
  canShuffle: boolean;
  canRepeat: boolean;
  shuffle: boolean | null;
  repeat: RepeatMode | null;
  artId: string | null;
}

export interface AudioMaster {
  name: string;
  volume: number;
  muted: boolean;
}

export interface AudioApp {
  id: string;
  name: string;
  volume: number;
  muted: boolean;
  active: boolean;
  hasIcon: boolean;
}

export interface AudioMessage {
  v: 1;
  type: 'audio';
  master: AudioMaster | null;
  apps: AudioApp[];
}

/** Live peak levels, 0–1 linear. */
export interface LevelsMessage {
  v: 1;
  type: 'levels';
  ts: number;
  master: number;
  apps: Record<string, number>;
}

export interface HelperMessage {
  v: 1;
  type: 'helper';
  connected: boolean;
  version: string | null;
}

/** Stream Deck buttons defined on the PC; the phone only sends "pressed <id>". */
export interface DeckButton {
  id: string;
  label: string;
  /** Built-in icon name when there is no picture. */
  icon: string | null;
  /** Picture at /api/media/icon/deck-{id}. */
  hasImage: boolean;
  color: string | null;
  /** Toggle state (microphone muted), null for plain buttons. */
  active: boolean | null;
  /** Changes with the picture (cache key for the picture URL). */
  imageKey?: string | null;
}

export interface DeckMessage {
  v: 1;
  type: 'deck';
  buttons: DeckButton[];
}

export type PeripheralKind =
  'headphones' | 'headset' | 'speaker' | 'mouse' | 'keyboard' | 'gamepad' | 'phone' | 'watch' | 'computer' | 'other';

/** A paired Bluetooth device (from DexPanel Companion). */
export interface PeripheralDevice {
  id: string;
  name: string;
  kind: PeripheralKind;
  connection: 'bluetooth' | 'bluetoothLE';
  connected: boolean;
  /** 0–100, null when the device doesn't report it. */
  batteryPct: number | null;
  /** 0–100, null when Windows doesn't know it (usual for connected devices). */
  signalPct: number | null;
}

export interface DevicesMessage {
  v: 1;
  type: 'devices';
  devices: PeripheralDevice[];
}

/** A Windows notification seen on the PC. */
export interface PcNotification {
  id: string;
  /** The app that sent it ("Discord", "Chrome"). */
  app: string;
  /** For browser notifications the website ("YouTube"), otherwise null. */
  source: string | null;
  title: string;
  body: string | null;
  /** Arrival, Unix ms. */
  time: number;
  /** Picture at /api/media/icon/notif-{id}. */
  hasImage: boolean;
}

export interface NotificationsMessage {
  v: 1;
  type: 'notifications';
  /** Newest first. */
  items: PcNotification[];
}

export interface CalendarEvent {
  id: string;
  title: string;
  /** Unix ms; all-day events start at local midnight. */
  start: number;
  /** Unix ms, exclusive. */
  end: number;
  allDay: boolean;
  location: string | null;
  calendar: string | null;
  color: string | null;
}

export interface CalendarMessage {
  v: 1;
  type: 'calendar';
  /** False until a calendar link is added in the DexPanel app. */
  configured: boolean;
  events: CalendarEvent[];
}

/** An app with a window Windows marks "Not responding". */
export interface HungApp {
  /** Process name, as in the process list. */
  name: string;
  title: string;
  /** Unix ms when it was first seen not responding. */
  since: number;
}

export interface HungMessage {
  v: 1;
  type: 'hung';
  apps: HungApp[];
}

/** Reply to endProcess. */
export interface EndProcessResultMessage {
  v: 1;
  type: 'endProcessResult';
  name: string;
  ended: number;
  error: string | null;
}

// ── hardware summary (hwReport; built by the agent on request) ──

export type HwSeverity = 'good' | 'info' | 'warn' | 'bad';

export interface HwFinding {
  id: string;
  severity: HwSeverity;
  area: string;
  title: string;
  detail: string;
}

export interface HwLoad {
  avg: number | null;
  max: number | null;
}

/** A game's test: measured during its first testMinutes minutes of play, then kept. */
export interface HwGame {
  id: string;
  name: string;
  state: 'testing' | 'done';
  minutes: number;
  testMinutes: number;
  lastPlayed: number;
  score: number | null;
  rating: 'excellent' | 'good' | 'ok' | 'poor' | null;
  avgFps: number | null;
  lowFps: number | null;
  refreshHz: number | null;
  gpu: HwLoad;
  cpu: HwLoad;
  coreMax: number | null;
  ram: HwLoad;
  gpuTempMax: number | null;
  cpuTempMax: number | null;
  gpuPct: number;
  cpuPct: number;
  otherPct: number;
  verdict: 'gpu' | 'cpu' | 'headroom' | 'mixed' | null;
}

export interface HardwareReport {
  v: 1;
  type: 'hwReport';
  generatedAt: number;
  system: {
    os: string | null;
    version: string | null;
    build: number | null;
    manufacturer: string | null;
    model: string | null;
    isLaptop: boolean;
    powerPlan: string | null;
    uptimeHours: number | null;
  };
  cpu: { name: string | null; cores: number | null; threads: number | null; maxClockMHz: number | null; socket: string | null } | null;
  gpus: {
    name: string;
    vramMB: number | null;
    driverVersion: string | null;
    driverDate: string | null;
    pcieWidth: number | null;
    pcieMaxWidth: number | null;
    primary: boolean;
  }[];
  board: { manufacturer: string | null; product: string | null; biosVersion: string | null; biosDate: string | null } | null;
  memory: {
    totalMB: number;
    kind: string | null;
    slots: number | null;
    channels: 'single' | 'dual' | 'multi' | 'unknown';
    modules: {
      slot: string | null;
      capacityMB: number;
      ratedMTs: number | null;
      configuredMTs: number | null;
      manufacturer: string | null;
      partNumber: string | null;
    }[];
  } | null;
  disks: {
    model: string;
    kind: 'nvme' | 'ssd' | 'hdd' | 'usb' | 'unknown';
    sizeGB: number;
    health: 'ok' | 'warning' | 'failing' | 'unknown';
    wearPct: number | null;
    tempC: number | null;
    system: boolean;
    volumes: { letter: string; totalGB: number; freeGB: number; system: boolean }[];
  }[];
  power: {
    peakCpuW: number | null;
    peakGpuW: number | null;
    estimatedLoadW: number | null;
    recommendedW: number | null;
    psuW: number | null;
  };
  findings: HwFinding[];
  score: number;
  games: HwGame[] | null;
  gameTesting: boolean;
}

export type MediaServerMessage =
  | MediaMessage
  | AudioMessage
  | LevelsMessage
  | HelperMessage
  | DeckMessage
  | DevicesMessage
  | NotificationsMessage
  | CalendarMessage
  | HungMessage
  | EndProcessResultMessage
  | HardwareReport;

export type ServerMessage = HelloMessage | PingMessage | ErrorMessage | TelemetryMessage | MediaServerMessage;

// ── client → server ──
export const authMessage = (token: string, clientId: string) => JSON.stringify({ v: SCHEMA_VERSION, type: 'auth', token, clientId });

export const pongMessage = (ts: number) => JSON.stringify({ v: SCHEMA_VERSION, type: 'pong', ts });

export type MediaAction =
  | { action: 'playPause' | 'next' | 'previous' }
  | { action: 'seek'; positionMs: number }
  | { action: 'shuffle'; shuffle: boolean }
  | { action: 'repeat'; repeat: RepeatMode };

export const mediaCommand = (a: MediaAction) => JSON.stringify({ v: SCHEMA_VERSION, type: 'media', ...a });

export const volumeCommand = (target: string, change: { volume: number } | { muted: boolean }) =>
  JSON.stringify({ v: SCHEMA_VERSION, type: 'volume', target, ...change });

export const deckPressMessage = (button: string) => JSON.stringify({ v: SCHEMA_VERSION, type: 'deck', button });

/** Dismiss one notification (by id), or all of them (no id). */
export const notificationMessage = (id: string | null) =>
  JSON.stringify(
    id === null
      ? { v: SCHEMA_VERSION, type: 'notification', action: 'clear' }
      : { v: SCHEMA_VERSION, type: 'notification', action: 'dismiss', target: id },
  );

/** Ask the PC to end every process with this name (only the user's own apps; Windows refuses the rest). */
export const endProcessMessage = (name: string) => JSON.stringify({ v: SCHEMA_VERSION, type: 'endProcess', target: name });

/** Asks for the hardware summary; optionally turns game testing on/off or tests a game again first. */
export const hwRequestMessage = (opts: { gameTesting?: boolean; retest?: string } = {}) =>
  JSON.stringify({
    v: SCHEMA_VERSION,
    type: 'hwRequest',
    ...(opts.gameTesting !== undefined && { gameTesting: opts.gameTesting }),
    ...(opts.retest !== undefined && { target: opts.retest }),
  });

export const subscribeMessage = (levels: boolean) => JSON.stringify({ v: SCHEMA_VERSION, type: 'subscribe', levels });

// ── validation ──
type Obj = Record<string, unknown>;
const isObj = (x: unknown): x is Obj => typeof x === 'object' && x !== null && !Array.isArray(x);
const isStr = (x: unknown): x is string => typeof x === 'string';
const isNum = (x: unknown): x is number => typeof x === 'number' && Number.isFinite(x);

const isMetric = (x: unknown): x is Metric => x === null || isNum(x);
const isOptStr = (x: unknown) => x === null || isStr(x);
const metrics = (o: Obj, keys: readonly string[]) => keys.every((k) => isMetric(o[k]));

function isIntervals(x: unknown): x is MonitoringIntervals {
  return isObj(x) && isNum(x.hardwareMs) && isNum(x.systemMs) && isNum(x.storageNetworkMs) && isNum(x.processesMs);
}

function isEnvironment(x: unknown): x is SensorEnvironment {
  return (
    isObj(x) &&
    typeof x.isWindows === 'boolean' &&
    typeof x.isElevated === 'boolean' &&
    typeof x.pawnIoInstalled === 'boolean' &&
    isOptStr(x.pawnIoVersion)
  );
}

const isStringMap = (x: unknown): x is Record<string, string> => isObj(x) && Object.values(x).every(isStr);

function isCpu(x: unknown): x is CpuTelemetry {
  return (
    isObj(x) &&
    isOptStr(x.name) &&
    metrics(x, ['loadPct', 'tempC', 'clockMHz', 'maxClockMHz', 'powerW']) &&
    (x.fanRpm === undefined || isMetric(x.fanRpm)) &&
    (x.fanState === undefined ||
      x.fanState === null ||
      x.fanState === 'learning' ||
      x.fanState === 'none' ||
      x.fanState === 'unreported') &&
    Array.isArray(x.cores) &&
    x.cores.every((c) => isObj(c) && isNum(c.index) && isMetric(c.loadPct) && isMetric(c.clockMHz))
  );
}

const isGpu = (x: unknown): x is GpuTelemetry =>
  isObj(x) &&
  isOptStr(x.name) &&
  metrics(x, ['loadPct', 'tempC', 'hotspotC', 'vramUsedMB', 'vramTotalMB', 'coreClockMHz', 'memoryClockMHz', 'powerW']);

const isRam = (x: unknown): x is RamTelemetry => isObj(x) && metrics(x, ['totalMB', 'usedMB', 'availableMB', 'loadPct']);

const isDrive = (x: unknown): x is DriveTelemetry =>
  isObj(x) &&
  isStr(x.name) &&
  isOptStr(x.label) &&
  isOptStr(x.fileSystem) &&
  metrics(x, ['totalGB', 'usedGB', 'freeGB', 'usedPct', 'readBps', 'writeBps', 'activePct']);

const isStorage = (x: unknown): x is StorageTelemetry => isObj(x) && Array.isArray(x.drives) && x.drives.every(isDrive);

const isNetwork = (x: unknown): x is NetworkTelemetry =>
  isObj(x) &&
  Array.isArray(x.adapters) &&
  x.adapters.every(isStr) &&
  metrics(x, ['downloadBps', 'uploadBps', 'totalReceivedBytes', 'totalSentBytes']) &&
  (['pingMs', 'jitterMs', 'lossPct', 'gatewayPingMs'] as const).every((k) => x[k] === undefined || isMetric(x[k])) &&
  (x.pingTarget === undefined || isOptStr(x.pingTarget));

const isProcessEntry = (x: unknown): x is ProcessEntry =>
  isObj(x) && isStr(x.name) && isNum(x.instances) && isMetric(x.cpuPct) && isNum(x.memoryMB);

const isProcesses = (x: unknown): x is ProcessesTelemetry =>
  isObj(x) &&
  isNum(x.count) &&
  (x.byCpu === null || (Array.isArray(x.byCpu) && x.byCpu.every(isProcessEntry))) &&
  Array.isArray(x.byMemory) &&
  x.byMemory.every(isProcessEntry);

const isBool = (x: unknown): x is boolean => typeof x === 'boolean';
const isOptBool = (x: unknown) => x === null || isBool(x);
const isOptNum = (x: unknown) => x === null || isNum(x);

const isMedia = (x: Obj) =>
  isBool(x.available) &&
  ['source', 'sourceName', 'title', 'artist', 'album', 'artId'].every((k) => isOptStr(x[k])) &&
  (x.status === 'playing' || x.status === 'paused' || x.status === 'stopped') &&
  isOptNum(x.positionMs) &&
  isOptNum(x.durationMs) &&
  ['canPlayPause', 'canNext', 'canPrevious', 'canSeek', 'canShuffle', 'canRepeat'].every((k) => isBool(x[k])) &&
  isOptBool(x.shuffle) &&
  (x.repeat === null || x.repeat === 'none' || x.repeat === 'track' || x.repeat === 'list');

const isAudioApp = (x: unknown): x is AudioApp =>
  isObj(x) && isStr(x.id) && isStr(x.name) && isNum(x.volume) && isBool(x.muted) && isBool(x.active) && isBool(x.hasIcon);

const isAudio = (x: Obj) =>
  (x.master === null || (isObj(x.master) && isStr(x.master.name) && isNum(x.master.volume) && isBool(x.master.muted))) &&
  Array.isArray(x.apps) &&
  x.apps.every(isAudioApp);

const isDeckButton = (x: unknown): x is DeckButton =>
  isObj(x) &&
  isStr(x.id) &&
  isStr(x.label) &&
  isOptStr(x.icon) &&
  isBool(x.hasImage) &&
  isOptStr(x.color) &&
  isOptBool(x.active) &&
  (x.imageKey === undefined || isOptStr(x.imageKey));

const PERIPHERAL_KINDS = new Set([
  'headphones',
  'headset',
  'speaker',
  'mouse',
  'keyboard',
  'gamepad',
  'phone',
  'watch',
  'computer',
  'other',
]);
const isPct = (x: unknown) => x === null || (isNum(x) && x >= 0 && x <= 100);
const isPeripheral = (x: unknown): x is PeripheralDevice =>
  isObj(x) &&
  isStr(x.id) &&
  isStr(x.name) &&
  isStr(x.kind) &&
  PERIPHERAL_KINDS.has(x.kind) &&
  (x.connection === 'bluetooth' || x.connection === 'bluetoothLE') &&
  isBool(x.connected) &&
  isPct(x.batteryPct) &&
  isPct(x.signalPct);

const isNotification = (x: unknown): x is PcNotification =>
  isObj(x) &&
  isStr(x.id) &&
  isStr(x.app) &&
  isOptStr(x.source) &&
  isStr(x.title) &&
  isOptStr(x.body) &&
  isNum(x.time) &&
  isBool(x.hasImage);
const isHungApp = (x: unknown): x is HungApp => isObj(x) && isStr(x.name) && isStr(x.title) && isNum(x.since);

const SEVERITIES = ['good', 'info', 'warn', 'bad'];
const isFinding = (x: unknown): x is HwFinding =>
  isObj(x) && isStr(x.id) && isStr(x.severity) && SEVERITIES.includes(x.severity) && isStr(x.area) && isStr(x.title) && isStr(x.detail);
const isLoad = (x: unknown): x is HwLoad => isObj(x) && isOptNum(x.avg) && isOptNum(x.max);
const isGame = (x: unknown): x is HwGame =>
  isObj(x) &&
  isStr(x.id) &&
  isStr(x.name) &&
  (x.state === 'testing' || x.state === 'done') &&
  isNum(x.minutes) &&
  isNum(x.testMinutes) &&
  isNum(x.lastPlayed) &&
  isOptNum(x.score) &&
  isOptStr(x.rating) &&
  isOptNum(x.avgFps) &&
  isOptNum(x.lowFps) &&
  isOptNum(x.refreshHz) &&
  isLoad(x.gpu) &&
  isLoad(x.cpu) &&
  isOptNum(x.coreMax) &&
  isLoad(x.ram) &&
  isOptNum(x.gpuTempMax) &&
  isOptNum(x.cpuTempMax) &&
  isNum(x.gpuPct) &&
  isNum(x.cpuPct) &&
  isNum(x.otherPct) &&
  isOptStr(x.verdict);
const isOptObj = (x: unknown) => x === null || isObj(x);
const isHwReport = (x: Obj) =>
  isNum(x.generatedAt) &&
  isObj(x.system) &&
  isOptObj(x.cpu) &&
  Array.isArray(x.gpus) &&
  x.gpus.every((g) => isObj(g) && isStr(g.name)) &&
  isOptObj(x.board) &&
  (x.memory === null || (isObj(x.memory) && isNum(x.memory.totalMB) && Array.isArray(x.memory.modules))) &&
  Array.isArray(x.disks) &&
  x.disks.every((d) => isObj(d) && isStr(d.model) && Array.isArray(d.volumes)) &&
  isObj(x.power) &&
  Array.isArray(x.findings) &&
  x.findings.every(isFinding) &&
  isNum(x.score) &&
  (x.games === null || x.games === undefined || (Array.isArray(x.games) && x.games.every(isGame))) &&
  isBool(x.gameTesting);

const isCalendarEvent = (x: unknown): x is CalendarEvent =>
  isObj(x) &&
  isStr(x.id) &&
  isStr(x.title) &&
  isNum(x.start) &&
  isNum(x.end) &&
  isBool(x.allDay) &&
  isOptStr(x.location) &&
  isOptStr(x.calendar) &&
  isOptStr(x.color);

const isLevels = (x: Obj) => isNum(x.ts) && isNum(x.master) && isObj(x.apps) && Object.values(x.apps).every(isNum);

/** Parses and validates one server frame. Returns null for anything malformed or unknown. */
export function parseServerMessage(raw: unknown): ServerMessage | null {
  if (!isStr(raw)) return null;
  let data: unknown;
  try {
    data = JSON.parse(raw);
  } catch {
    return null;
  }
  if (!isObj(data) || data.v !== SCHEMA_VERSION) return null;

  switch (data.type) {
    case 'hello':
      return isStr(data.agentVersion) &&
        isStr(data.hostname) &&
        isStr(data.sessionId) &&
        isNum(data.heartbeatIntervalSeconds) &&
        data.heartbeatIntervalSeconds > 0 &&
        Array.isArray(data.enabledModules) &&
        data.enabledModules.every(isStr) &&
        isIntervals(data.intervals) &&
        isEnvironment(data.environment) &&
        isStringMap(data.sensors)
        ? (data as unknown as HelloMessage)
        : null;
    case 'telemetry':
      return isNum(data.seq) &&
        isNum(data.ts) &&
        isNum(data.systemUptimeSeconds) &&
        (data.cpu === null || isCpu(data.cpu)) &&
        (data.gpu === null || isGpu(data.gpu)) &&
        (data.ram === null || isRam(data.ram)) &&
        (data.storage === null || isStorage(data.storage)) &&
        (data.network === null || isNetwork(data.network)) &&
        (data.processes === null || isProcesses(data.processes))
        ? (data as unknown as TelemetryMessage)
        : null;
    case 'ping':
      return isNum(data.ts) ? (data as unknown as PingMessage) : null;
    case 'error':
      return isStr(data.code) && isStr(data.message) ? (data as unknown as ErrorMessage) : null;
    case 'media':
      return isMedia(data) ? (data as unknown as MediaMessage) : null;
    case 'audio':
      return isAudio(data) ? (data as unknown as AudioMessage) : null;
    case 'levels':
      return isLevels(data) ? (data as unknown as LevelsMessage) : null;
    case 'deck':
      return Array.isArray(data.buttons) && data.buttons.every(isDeckButton) ? (data as unknown as DeckMessage) : null;
    case 'notifications':
      return Array.isArray(data.items) && data.items.every(isNotification) ? (data as unknown as NotificationsMessage) : null;
    case 'calendar':
      return isBool(data.configured) && Array.isArray(data.events) && data.events.every(isCalendarEvent)
        ? (data as unknown as CalendarMessage)
        : null;
    case 'hung':
      return Array.isArray(data.apps) && data.apps.every(isHungApp) ? (data as unknown as HungMessage) : null;
    case 'endProcessResult':
      return isStr(data.name) && isNum(data.ended) && isOptStr(data.error) ? (data as unknown as EndProcessResultMessage) : null;
    case 'devices':
      return Array.isArray(data.devices) && data.devices.every(isPeripheral) ? (data as unknown as DevicesMessage) : null;
    case 'helper':
      return isBool(data.connected) && isOptStr(data.version) ? (data as unknown as HelperMessage) : null;
    case 'hwReport':
      return isHwReport(data) ? (data as unknown as HardwareReport) : null;
    default:
      return null;
  }
}
