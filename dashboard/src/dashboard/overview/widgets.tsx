import type { ReactNode } from 'react';
import {
  ArrowDown,
  ArrowUp,
  Cpu,
  DiscAlbum,
  Fan,
  Gauge,
  Gpu,
  HardDrive,
  MemoryStick,
  Music2,
  Network,
  Pause,
  Play,
  RotateCcw,
  ShieldCheck,
  Gamepad2,
  MonitorCheck,
  SkipBack,
  SkipForward,
  Timer,
  type LucideIcon,
} from 'lucide-react';
import { fmtGBValue, shortHwName } from '../../lib/format';
import { chipHeadroom, health, peakAvg, trend, type HealthTone, type Trend } from '../../lib/health';
import type { TileSize, WidgetId } from '../../lib/overviewLayout';
import { resetSession, useSession } from '../../lib/session';
import { cpuTempLimit, gpuTempLimits } from '../../lib/tempLimits';
import { cpuTempLevel, diskFullLevel, gpuHotspotLevel, gpuTempLevel, loadLevel, worstLevel, type Level } from '../../lib/thresholds';
import { fRate } from '../../lib/tweenFormats';
import { mediaStore, useAuthedImage, useMediaState } from '../../media/mediaStore';
import { history, shallowEqual, useTelemetrySelector } from '../../telemetry/connection';
import type { SeriesKey } from '../../telemetry/history';
import type { TelemetryMessage } from '../../telemetry/protocol';
import { Num } from '../../ui/AnimatedNumber';
import { Sparkline } from '../../ui/Sparkline';
import { Meter, Tile, TileHead } from '../../ui/Tile';
import { useBoxSize } from '../../ui/useBoxSize';
import { useSensorReason } from '../useSensorReason';
import { useHardware } from '../../hardware/hardwareStore';
import {
  fmtFps,
  fpsColor,
  gameVerdict,
  latestGame,
  ratingColor,
  ratingText,
  scoreColor,
  setupSummary,
  setupVerdict,
} from '../../lib/hardware';

const r0 = (v: number | null | undefined) => (v == null ? null : Math.round(v));
const gb = (mb: number | null | undefined) => (mb == null ? null : Math.round((mb / 1024) * 10) / 10);
const fInt = (n: number) => String(Math.round(n));
const fRpm = (n: number) => Math.round(n).toLocaleString('en-US');
const levelColor: Record<Level, string> = { normal: '', warn: 'text-warn', crit: 'text-crit' };

export const selectOverview = (t: TelemetryMessage | null) => ({
  cpuTemp: r0(t?.cpu?.tempC),
  cpuLoad: r0(t?.cpu?.loadPct),
  cpuName: t?.cpu?.name ?? null,
  cpuClock: t?.cpu?.clockMHz == null ? null : Math.round(t.cpu.clockMHz / 100) / 10,
  cpuPower: r0(t?.cpu?.powerW),
  cpuFan: r0(t?.cpu?.fanRpm),
  fanState: t?.cpu?.fanState ?? null,
  gpuTemp: r0(t?.gpu?.tempC),
  gpuHotspot: r0(t?.gpu?.hotspotC),
  gpuLoad: r0(t?.gpu?.loadPct),
  gpuName: t?.gpu?.name ?? null,
  gpuPower: r0(t?.gpu?.powerW),
  vramUsed: gb(t?.gpu?.vramUsedMB),
  vramTotal: gb(t?.gpu?.vramTotalMB),
  ramPct: r0(t?.ram?.loadPct),
  ramUsed: gb(t?.ram?.usedMB),
  ramTotal: gb(t?.ram?.totalMB),
});
export type OverviewValues = ReturnType<typeof selectOverview>;

/** One Overview tile at the given size. */
export function Widget({ id, size, v }: { id: WidgetId; size: TileSize; v: OverviewValues }) {
  switch (id) {
    case 'health':
      return <HealthTile v={v} size={size} />;
    case 'cpu':
      return (
        <ChipTile
          size={size}
          icon={Cpu}
          label="CPU"
          series="cpuTemp"
          temp={v.cpuTemp}
          load={v.cpuLoad}
          level={cpuTempLevel(v.cpuTemp, v.cpuName)}
          limit={cpuTempLimit(v.cpuName).maxC}
          sensor="cpu.tempC"
          name={shortHwName(v.cpuName)}
          detail={[v.cpuClock !== null ? `${v.cpuClock.toFixed(1)} GHz` : null, v.cpuPower !== null ? `${v.cpuPower} W` : null]}
        />
      );
    case 'gpu':
      return (
        <ChipTile
          size={size}
          icon={Gpu}
          label="GPU"
          series="gpuTemp"
          temp={v.gpuTemp}
          load={v.gpuLoad}
          level={worstLevel(gpuTempLevel(v.gpuTemp, v.gpuName), gpuHotspotLevel(v.gpuHotspot, v.gpuName))}
          limit={gpuTempLimits(v.gpuName).core?.maxC ?? 90}
          sensor="gpu.tempC"
          name={shortHwName(v.gpuName)}
          detail={[v.gpuHotspot !== null ? `Hot spot ${v.gpuHotspot}°` : null, v.gpuPower !== null ? `${v.gpuPower} W` : null]}
        />
      );
    case 'cooling':
      return <CoolingTile rpm={v.cpuFan} state={v.fanState} />;
    case 'memory':
      return <MemoryTile v={v} />;
    case 'session':
      return <SessionTile />;
    case 'network':
      return <NetworkTile size={size} />;
    case 'disks':
      return <DisksTile size={size} />;
    case 'media':
      return <MediaTile size={size} />;
    case 'setup':
      return <SetupTile size={size} />;
    case 'games':
      return <GamesTile size={size} />;
  }
}

// ─────────────────────────────────────────────── health

const toneColor: Record<HealthTone, string> = { ok: 'var(--color-ok)', warn: 'var(--color-warn)', crit: 'var(--color-crit)' };

function HealthTile({ v, size }: { v: OverviewValues; size: TileSize }) {
  const input = {
    cpuTemp: v.cpuTemp,
    cpuName: v.cpuName,
    gpuTemp: v.gpuTemp,
    gpuHotspot: v.gpuHotspot,
    gpuName: v.gpuName,
    ramPct: v.ramPct,
  };
  const h = health(input);
  const room = chipHeadroom(input);
  const why = useSensorReason();
  const color = toneColor[h.tone];
  const label = (
    <div className="text-[19px] font-bold leading-tight" style={{ color: h.score === null || h.tone === 'ok' ? undefined : color }}>
      {h.label}
    </div>
  );
  const sub = h.headroomC === null ? why('cpu.tempC') : `${h.headroomC}° of headroom · ${h.limitedBy}`;
  const perChip = (
    <div className="flex gap-6 text-[12px] text-muted tabular-nums">
      <span>
        CPU <b className="font-semibold text-text">{room.cpu === null ? '—' : `${Math.round(room.cpu)}°`}</b> left
      </span>
      <span>
        GPU <b className="font-semibold text-text">{room.gpu === null ? '—' : `${Math.round(room.gpu)}°`}</b> left
      </span>
    </div>
  );

  if (size === 'S')
    return (
      <Tile className="items-center justify-between py-3">
        <TileHead icon={ShieldCheck} label="Health" />
        <FillRing score={h.score} color={color} min={72} max={170} />
        <div className="text-[13px] font-semibold leading-none" style={{ color: h.tone === 'ok' ? undefined : color }}>
          {h.label}
        </div>
      </Tile>
    );
  if (size === 'W')
    return (
      <Tile>
        <TileHead icon={ShieldCheck} label="Health" />
        <div className="flex flex-1 items-center gap-5">
          <div className="flex h-full w-[42%] flex-none">
            <FillRing score={h.score} color={color} min={80} max={220} />
          </div>
          <div className="flex min-w-0 flex-col gap-1.5">
            {label}
            <div className="text-[12px] text-muted">{sub}</div>
            <div className="text-[12px] text-muted tabular-nums">
              CPU <b className="font-semibold text-text">{room.cpu === null ? '—' : `${Math.round(room.cpu)}°`}</b> · GPU{' '}
              <b className="font-semibold text-text">{room.gpu === null ? '—' : `${Math.round(room.gpu)}°`}</b> left
            </div>
          </div>
        </div>
      </Tile>
    );
  return (
    <Tile className="items-center justify-between py-4">
      <TileHead icon={ShieldCheck} label="Health" />
      <FillRing score={h.score} color={color} min={110} max={340} className="my-2" />
      <div className="text-center leading-tight">
        {label}
        <div className="mt-0.5 text-[12px] text-muted">{sub}</div>
      </div>
      {size === 'L' && perChip}
    </Tile>
  );
}

/** A score ring as large as its space allows (within min…max). */
export function FillRing({
  score,
  color,
  min,
  max,
  caption = 'Health',
  display,
  className = '',
}: {
  score: number | null;
  color: string;
  min: number;
  max: number;
  caption?: string;
  /** Shown in the middle instead of the score (the ring still fills to the score). */
  display?: string | undefined;
  className?: string;
}) {
  const [ref, box] = useBoxSize<HTMLDivElement>();
  const size = Math.round(Math.min(max, Math.max(min, Math.min(box.w, box.h) - 4)));
  return (
    <div ref={ref} className={`flex min-h-0 w-full flex-1 items-center justify-center self-stretch ${className}`}>
      {box.w > 0 && <HealthRing score={score} color={color} size={size} caption={caption} display={display} />}
    </div>
  );
}

/** Temperature graph filling the height it is given. */
function FillGraph({ values, lo, hi, minHeight }: { values: (number | null)[]; lo: number; hi: number; minHeight: number }) {
  const [ref, box] = useBoxSize<HTMLDivElement>();
  return (
    <div ref={ref} className="min-h-0 flex-1" style={{ minHeight }} aria-hidden>
      <Sparkline values={values} min={lo} max={hi} height={Math.max(minHeight, box.h)} stroke="var(--color-ok)" area />
    </div>
  );
}

/** Score ring: grey track, coloured arc from the top, the number in the middle. */
function HealthRing({
  score,
  color,
  size,
  caption,
  display,
}: {
  score: number | null;
  color: string;
  size: number;
  caption: string;
  display?: string | undefined;
}) {
  const stroke = Math.max(8, Math.round(size / 12.5));
  const r = (size - stroke) / 2;
  const c = 2 * Math.PI * r;
  const pct = score === null ? 0 : Math.max(0.02, score / 100);
  return (
    <div className="relative shrink-0" style={{ width: size, height: size }}>
      <svg viewBox={`0 0 ${size} ${size}`} className="block size-full -rotate-90" aria-hidden>
        <circle cx={size / 2} cy={size / 2} r={r} fill="none" stroke="#2a2b2f" strokeWidth={stroke} />
        <circle
          data-tween
          cx={size / 2}
          cy={size / 2}
          r={r}
          fill="none"
          stroke={color}
          strokeWidth={stroke}
          strokeLinecap="round"
          strokeDasharray={`${c * pct} ${c}`}
          style={{ transition: 'stroke-dasharray 0.8s ease, stroke 0.4s', filter: `drop-shadow(0 0 6px ${color}55)` }}
        />
      </svg>
      <div className="absolute inset-0 flex flex-col items-center justify-center leading-none">
        <span className="font-bold tracking-[-0.02em] tabular-nums" style={{ fontSize: size * 0.36 }}>
          {display ?? (score === null ? '—' : <Num value={score} format={fInt} />)}
        </span>
        {size >= 120 && <span className="mt-1 text-[15px] text-muted">{caption}</span>}
      </div>
    </div>
  );
}

// ─────────────────────────────────────────────── CPU / GPU

const trendView: Record<Trend, { text: string; className: string }> = {
  stable: { text: 'Stable', className: 'text-muted' },
  rising: { text: 'Rising', className: 'text-[#ffd60a]' },
  falling: { text: 'Cooling', className: 'text-sky' },
};

function ChipTile(p: {
  size: TileSize;
  icon: LucideIcon;
  label: string;
  series: SeriesKey;
  temp: number | null;
  load: number | null;
  level: Level;
  limit: number;
  sensor: string;
  name: string | null;
  detail: (string | null)[];
}) {
  const why = useSensorReason();
  const values = history.tail(p.series, history.capacity);
  const recent = values.slice(p.size === 'L' || p.size === 'W' ? -180 : -90);
  const t = trend(values.slice(-40));
  const { peak, avg } = peakAvg(values);
  const known = recent.filter((x): x is number => x !== null);
  const lo = known.length ? Math.min(...known) - 4 : 30;
  const hi = known.length ? Math.max(...known) + 4 : 90;
  const detail = [...p.detail, p.temp !== null ? `limit ${p.limit}°` : null].filter(Boolean).join(' · ');
  const big = p.size === 'L' ? 70 : p.size === 'T' ? 60 : 50;

  const head = (
    <TileHead
      icon={p.icon}
      label={p.label}
      right={t && <span className={`text-[12.5px] font-medium ${trendView[t].className}`}>{trendView[t].text}</span>}
    />
  );
  const temp = (
    <div className={`flex items-start leading-none ${levelColor[p.level]}`}>
      {p.temp === null ? (
        <span className="py-3 text-[12px] text-faint">{why(p.sensor)}</span>
      ) : (
        <>
          <span className="font-bold tracking-[-0.03em] tabular-nums" style={{ fontSize: big }}>
            <Num value={p.temp} format={fInt} />
          </span>
          <span className="mt-1.5 ml-0.5 text-[17px] text-muted">°C</span>
        </>
      )}
    </div>
  );
  const names = (
    <div className="min-w-0">
      <div className="truncate text-[11.5px] text-muted">{p.name ?? ' '}</div>
      <div className="truncate text-[10.5px] text-faint">{detail || ' '}</div>
    </div>
  );
  const load = (
    <div className="flex items-center gap-2 text-[12.5px]">
      <span className="text-muted">Load</span>
      <Meter pct={p.load} level={loadLevel(p.load)} className="flex-1" />
      <span className="w-[34px] text-right font-semibold tabular-nums">{p.load === null ? '—' : `${p.load}%`}</span>
    </div>
  );
  const footer = (
    <footer className="flex justify-between gap-3 text-[12px] text-muted">
      <span>
        Peak <b className="font-semibold text-text">{peak === null ? '—' : `${Math.round(peak)}°`}</b>
      </span>
      <span>
        Avg <b className="font-semibold text-text">{avg === null ? '—' : `${Math.round(avg)}°`}</b>
      </span>
    </footer>
  );

  if (p.size === 'S')
    return (
      <Tile className="justify-between">
        {head}
        {temp}
        {load}
      </Tile>
    );
  if (p.size === 'W')
    return (
      <Tile>
        {head}
        <div className="grid min-h-0 flex-1 grid-cols-2 gap-4 pt-1">
          <div className="flex min-w-0 flex-col justify-between">
            {temp}
            <div className="truncate text-[11.5px] text-muted">{p.name ?? ' '}</div>
            {load}
          </div>
          <div className="flex min-w-0 flex-col justify-end gap-1.5">
            <FillGraph values={recent} lo={lo} hi={hi} minHeight={48} />
            {footer}
          </div>
        </div>
      </Tile>
    );
  return (
    <Tile>
      {head}
      <div className="mt-2">{temp}</div>
      <div className="mt-1">{names}</div>
      <div className="mt-auto pt-2">{load}</div>
      <div className="mt-2.5 flex min-h-[58px] flex-1 flex-col">
        <FillGraph values={recent} lo={lo} hi={hi} minHeight={58} />
      </div>
      <div className="mt-1.5">{footer}</div>
    </Tile>
  );
}

// ─────────────────────────────────────────────── small tiles

/** CPU fan speed; the icon spins while the fan does. */
function CoolingTile({ rpm, state }: { rpm: number | null; state: 'learning' | 'none' | 'unreported' | null }) {
  const why = useSensorReason();
  return (
    <Tile className="justify-between">
      <TileHead icon={Fan} label="Cooling" spin={rpm !== null && rpm > 0} right={<span className="text-[11px] text-faint">CPU fan</span>} />
      {rpm === null ? (
        <div className="leading-tight">
          <span className="text-[34px] font-bold text-faint">—</span>
          <p className="text-[11px] text-faint">
            {state === 'learning'
              ? 'Learning which fan · needs CPU load'
              : state === 'unreported'
                ? 'No fan follows the CPU temperature'
                : state === 'none'
                  ? 'No fan speeds readable'
                  : why('cpu.fanRpm')}
          </p>
        </div>
      ) : (
        <div className={`flex items-baseline gap-1 leading-none ${rpm === 0 ? 'text-warn' : ''}`}>
          <span className="text-[38px] font-bold tracking-[-0.02em] tabular-nums">
            <Num value={rpm} format={fRpm} />
          </span>
          <span className="text-[12px] font-medium text-muted">{rpm === 0 ? 'RPM · stopped' : 'RPM'}</span>
        </div>
      )}
    </Tile>
  );
}

function MemoryTile({ v }: { v: OverviewValues }) {
  const why = useSensorReason();
  const lvl = loadLevel(v.ramPct);
  return (
    <Tile className="justify-between">
      <TileHead
        icon={MemoryStick}
        label="Memory"
        right={
          v.ramTotal !== null && <span className="text-[11px] whitespace-nowrap text-faint tabular-nums">{v.ramTotal.toFixed(0)} GB</span>
        }
      />
      {v.ramPct === null ? (
        <p className="text-[11.5px] text-faint">{why('ram.usage')}</p>
      ) : (
        <>
          <div className="flex items-baseline gap-1 leading-none">
            <span className={`text-[38px] font-bold tabular-nums ${levelColor[lvl]}`}>
              <Num value={v.ramPct} format={fInt} />
            </span>
            <span className="text-[14px] text-muted">%</span>
            <span className="ml-auto text-[12px] whitespace-nowrap text-muted tabular-nums">{v.ramUsed?.toFixed(1)} GB</span>
          </div>
          <div>
            <Meter pct={v.ramPct} level={lvl} />
            {v.vramUsed !== null && (
              <div className="mt-1.5 flex justify-between text-[11px] text-faint tabular-nums">
                <span>VRAM</span>
                <span>
                  {v.vramUsed.toFixed(1)}
                  {v.vramTotal !== null && ` / ${v.vramTotal.toFixed(0)}`} GB
                </span>
              </div>
            )}
          </div>
        </>
      )}
    </Tile>
  );
}

/** Highest readings since the app opened; the ↺ button starts over. */
function SessionTile() {
  const s = useSession();
  const since = new Date(s.since).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', hourCycle: 'h23' });
  const stat = (label: string, value: number | null, unit: string) => (
    <div className="min-w-0">
      <div className="text-[11px] text-muted">{label}</div>
      <div className="text-[22px] leading-none font-bold tabular-nums">{value === null ? '—' : `${Math.round(value)}${unit}`}</div>
    </div>
  );
  return (
    <Tile className="justify-between">
      <TileHead
        icon={Timer}
        label="Peaks"
        right={
          <button
            onClick={resetSession}
            aria-label="Reset session peaks"
            className="-m-1.5 flex size-8 items-center justify-center rounded-full text-muted active:bg-white/10"
          >
            <RotateCcw className="size-4" strokeWidth={2} />
          </button>
        }
      />
      <div className="grid grid-cols-3 gap-1.5">
        {stat('CPU', s.cpuTemp, '°')}
        {stat('GPU', s.gpuTemp, '°')}
        {stat('RAM', s.ramPct, '%')}
      </div>
      <p className="text-[10.5px] leading-none text-faint tabular-nums">Since {since}</p>
    </Tile>
  );
}

// ─────────────────────────────────────────────── network & ping

const selectNet = (t: TelemetryMessage | null) => ({
  down: t?.network?.downloadBps ?? null,
  up: t?.network?.uploadBps ?? null,
  ping: r0(t?.network?.pingMs),
  jitter: t?.network?.jitterMs ?? null,
  loss: t?.network?.lossPct ?? null,
  target: t?.network?.pingTarget ?? null,
});

const pingTone = (v: number | null, warn: number, crit: number) =>
  v === null ? '' : v >= crit ? 'text-crit' : v >= warn ? 'text-warn' : '';

function NetworkTile({ size }: { size: TileSize }) {
  const n = useTelemetrySelector(selectNet, shallowEqual);
  const rate = (icon: ReactNode, label: string, value: number | null) => (
    <div className="min-w-0">
      <div className="flex items-center gap-1 text-[10.5px] text-muted">
        {icon}
        {label}
      </div>
      <div className="truncate text-[16px] font-bold tabular-nums">{value === null ? '—' : <Num value={value} format={fRate} />}</div>
    </div>
  );
  const down = history.tail('down', 60);
  const up = history.tail('up', 60);
  const max = Math.max(64 * 1024, ...down.map((x) => x ?? 0), ...up.map((x) => x ?? 0));
  return (
    <Tile className="justify-between">
      <TileHead icon={Network} label="Network" right={n.target && <span className="text-[11px] text-faint">ping {n.target}</span>} />
      <div className={size === 'W' ? 'grid grid-cols-[1fr_1.2fr] items-end gap-4' : ''}>
        <div className="flex items-baseline gap-1 leading-none">
          <Gauge className="size-4 self-center text-sky" strokeWidth={2} />
          <span className={`text-[36px] font-bold tabular-nums ${pingTone(n.ping, 60, 120)}`}>
            {n.target === null ? 'Off' : (n.ping ?? '—')}
          </span>
          {n.target !== null && <span className="text-[13px] text-muted">ms</span>}
        </div>
        {size === 'W' && (
          <div className="relative" aria-hidden>
            <Sparkline values={down} max={max} height={40} stroke="var(--color-sky)" area />
            <div className="absolute inset-0">
              <Sparkline values={up} max={max} height={40} stroke="var(--color-ok)" area />
            </div>
          </div>
        )}
      </div>
      <div className="grid grid-cols-2 gap-3">
        {rate(<ArrowDown className="size-3 text-sky" strokeWidth={2.25} />, 'Down', n.down)}
        {rate(<ArrowUp className="size-3 text-ok" strokeWidth={2.25} />, 'Up', n.up)}
      </div>
      <p className="text-[10.5px] text-faint tabular-nums">
        Jitter <span className={pingTone(n.jitter, 10, 30)}>{n.jitter === null ? '—' : `${n.jitter.toFixed(1)} ms`}</span> · Loss{' '}
        <span className={pingTone(n.loss, 0.1, 5)}>{n.loss === null ? '—' : `${Math.round(n.loss)} %`}</span>
      </p>
    </Tile>
  );
}

// ─────────────────────────────────────────────── disks

const selectDrives = (t: TelemetryMessage | null) => t?.storage?.drives ?? null;

function DisksTile({ size }: { size: TileSize }) {
  const drives = useTelemetrySelector(selectDrives);
  const why = useSensorReason();
  const shown = drives?.slice(0, size === 'S' ? 1 : size === 'W' ? 2 : 4) ?? [];
  return (
    <Tile>
      <TileHead
        icon={HardDrive}
        label="Disks"
        right={drives && drives.length > shown.length && <span className="text-[11px] text-faint">+{drives.length - shown.length}</span>}
      />
      {!drives ? (
        <p className="mt-2 text-[11.5px] text-faint">{why('storage.capacity')}</p>
      ) : (
        <div className={`mt-auto grid gap-3 ${size === 'W' ? 'grid-cols-2' : 'grid-cols-1'}`}>
          {shown.map((d) => (
            <div key={d.name} className="min-w-0">
              <div className="flex items-baseline justify-between gap-2">
                <span className="truncate text-[15px] font-semibold">
                  {d.name}
                  {d.label && <span className="ml-1 text-[11px] font-normal text-faint">{d.label}</span>}
                </span>
                <span className="shrink-0 text-[11px] text-muted tabular-nums">{fmtGBValue(d.freeGB) ?? '—'} free</span>
              </div>
              <Meter pct={d.usedPct} level={diskFullLevel(d.usedPct)} className="mt-1.5" />
              <div className="mt-1 flex justify-between text-[10.5px] text-faint tabular-nums">
                <span>{d.usedPct === null ? '—' : `${Math.round(d.usedPct)} % used`}</span>
                <span>{d.activePct === null ? '' : `${Math.round(d.activePct)} % active`}</span>
              </div>
            </div>
          ))}
        </div>
      )}
    </Tile>
  );
}

// ─────────────────────────────────────────────── now playing

function MediaTile({ size }: { size: TileSize }) {
  const { media, helper } = useMediaState();
  const art = useAuthedImage(size === 'W' && media?.artId ? `/api/media/art/${media.artId}` : null);
  const playing = media?.status === 'playing';
  const button = (onClick: () => void, label: string, children: ReactNode, main = false, disabled = false) => (
    <button
      aria-label={label}
      disabled={disabled}
      onClick={onClick}
      className={`flex items-center justify-center rounded-full disabled:opacity-30 ${main ? 'size-11 bg-white text-black active:opacity-80' : 'size-9 text-text active:bg-white/10'}`}
    >
      {children}
    </button>
  );
  const controls = media?.available && (
    <div className="flex items-center gap-1">
      {size === 'W' &&
        button(
          () => mediaStore.command({ action: 'previous' }),
          'Previous',
          <SkipBack className="size-[18px]" fill="currentColor" />,
          false,
          !media.canPrevious,
        )}
      {button(
        () => mediaStore.command({ action: 'playPause' }),
        playing ? 'Pause' : 'Play',
        playing ? <Pause className="size-5" fill="currentColor" /> : <Play className="ml-0.5 size-5" fill="currentColor" />,
        true,
        !media.canPlayPause,
      )}
      {button(
        () => mediaStore.command({ action: 'next' }),
        'Next',
        <SkipForward className="size-[18px]" fill="currentColor" />,
        false,
        !media.canNext,
      )}
    </div>
  );
  return (
    <Tile className="justify-between">
      <TileHead
        icon={Music2}
        label="Now playing"
        right={media?.available && <span className="truncate text-[11px] text-faint">{media.sourceName}</span>}
      />
      {!media?.available ? (
        <p className="text-[12px] text-faint">{helper === false ? "The DexPanel app isn't running on the PC" : 'Nothing playing'}</p>
      ) : (
        <div className="flex min-h-0 min-w-0 flex-1 items-center gap-3.5 pt-1.5">
          {size === 'W' && (
            <div className="flex aspect-square h-full max-h-[104px] shrink-0 items-center justify-center overflow-hidden rounded-[12px] bg-[#1f2023]">
              {art ? (
                <img src={art} alt="" className="size-full object-cover" draggable={false} />
              ) : (
                <DiscAlbum className="size-7 text-faint" strokeWidth={1.25} />
              )}
            </div>
          )}
          <div className="flex min-w-0 flex-1 flex-col justify-between gap-1.5 self-stretch">
            <div className="min-w-0">
              <p className="line-clamp-2 text-[15px] leading-tight font-bold">{media.title ?? 'Unknown title'}</p>
              {media.artist && <p className="mt-0.5 truncate text-[12px] text-muted">{media.artist}</p>}
            </div>
            {controls}
          </div>
        </div>
      )}
    </Tile>
  );
}

// Re-exported for the add-widget sheet.
export const WIDGET_ICONS: Record<WidgetId, LucideIcon> = {
  health: ShieldCheck,
  cpu: Cpu,
  gpu: Gpu,
  cooling: Fan,
  memory: MemoryStick,
  session: Timer,
  network: Network,
  disks: HardDrive,
  media: Music2,
  setup: MonitorCheck,
  games: Gamepad2,
};

// ─────────────────────────────────────────────── PC setup and game tests (from the hardware summary)

function SetupTile({ size }: { size: TileSize }) {
  const r = useHardware();
  const color = scoreColor(r?.score ?? null);
  const head = <TileHead icon={MonitorCheck} label="PC setup" />;
  if (!r)
    return (
      <Tile>
        {head}
        <div className="flex flex-1 items-center justify-center text-[12px] text-faint">Checking…</div>
      </Tile>
    );
  if (size === 'W')
    return (
      <Tile>
        {head}
        <div className="flex flex-1 items-center gap-5">
          <div className="flex h-full w-[42%] flex-none">
            <FillRing score={r.score} color={color} min={80} max={220} caption="Setup" />
          </div>
          <div className="flex min-w-0 flex-col gap-1">
            <div className="text-[17px] font-bold leading-tight">{setupVerdict(r.score)}</div>
            <div className="text-[12px] text-muted">{setupSummary(r)}</div>
          </div>
        </div>
      </Tile>
    );
  const problems = r.findings.filter((f) => f.severity === 'bad' || f.severity === 'warn');
  return (
    <Tile className="items-center justify-between py-3">
      {head}
      <FillRing score={r.score} color={color} min={72} max={size === 'S' ? 170 : 260} caption="Setup" className="my-1" />
      <div className="w-full text-center leading-tight">
        <div className="text-[13px] font-semibold">{setupVerdict(r.score)}</div>
        {size !== 'S' && <div className="mt-0.5 text-[11px] text-muted">{setupSummary(r)}</div>}
      </div>
      {(size === 'T' || size === 'L') && problems.length > 0 && (
        <ul className="mt-2 w-full space-y-1 text-[11px] leading-snug">
          {problems.slice(0, size === 'L' ? 5 : 3).map((f) => (
            <li key={f.id + f.title} className="flex gap-1.5">
              <span
                className="mt-[5px] size-1.5 shrink-0 rounded-full"
                style={{ background: f.severity === 'bad' ? 'var(--color-crit)' : 'var(--color-warn)' }}
              />
              <span className="min-w-0 text-muted">{f.title}</span>
            </li>
          ))}
        </ul>
      )}
    </Tile>
  );
}

function GamesTile({ size }: { size: TileSize }) {
  const r = useHardware();
  const g = latestGame(r);
  const head = <TileHead icon={Gamepad2} label="Game test" />;
  if (!g)
    return (
      <Tile>
        {head}
        <div className="flex flex-1 items-center justify-center px-1 text-center text-[12px] leading-snug text-faint">
          {r?.gameTesting ? 'Play a game full screen' : 'Start testing on the PC page'}
        </div>
      </Tile>
    );
  const done = g.state === 'done';
  const fps = (
    <div className="flex gap-4 tabular-nums">
      <div>
        <div className="text-[22px] font-bold leading-none" style={{ color: fpsColor(g.avgFps, g.refreshHz) }}>
          {fmtFps(g.avgFps)}
        </div>
        <div className="mt-1 text-[11px] text-muted">FPS avg</div>
      </div>
      <div>
        <div className="text-[22px] font-bold leading-none" style={{ color: fpsColor(g.lowFps, g.refreshHz) }}>
          {fmtFps(g.lowFps)}
        </div>
        <div className="mt-1 text-[11px] text-muted">1 % low</div>
      </div>
    </div>
  );
  if (size === 'S')
    return (
      <Tile className="justify-between">
        {head}
        <div className="truncate text-[13px] font-semibold">{g.name}</div>
        {fps}
        <div className="truncate text-[11px] text-muted">
          {done ? ratingText(g) : `Testing ${Math.floor(g.minutes)}/${g.testMinutes} min`}
        </div>
      </Tile>
    );
  const list = r?.games?.slice(0, size === 'W' ? 1 : 4) ?? [];
  if (size === 'W')
    return (
      <Tile>
        {head}
        <div className="flex flex-1 items-center gap-4">
          <div className="flex h-full w-[36%] flex-none">
            <FillRing
              score={done ? g.score : Math.round((g.minutes / g.testMinutes) * 100)}
              display={done ? undefined : String(Math.floor(g.minutes))}
              color={done ? ratingColor(g) : 'var(--color-sky)'}
              min={70}
              max={150}
              caption={done ? 'Score' : `of ${g.testMinutes} min`}
            />
          </div>
          <div className="flex min-w-0 flex-col gap-2">
            <div className="truncate text-[14px] font-semibold">{g.name}</div>
            {fps}
            <div className="truncate text-[11px] text-muted">{gameVerdict(g)}</div>
          </div>
        </div>
      </Tile>
    );
  return (
    <Tile>
      {head}
      <ul className="mt-2 flex min-h-0 flex-1 flex-col gap-2.5 overflow-hidden">
        {list.map((x) => (
          <li key={x.id} className="min-w-0">
            <div className="flex items-baseline justify-between gap-2">
              <span className="truncate text-[13px] font-semibold">{x.name}</span>
              <span
                className="shrink-0 text-[12px] font-semibold tabular-nums"
                style={{ color: x.state === 'done' ? ratingColor(x) : 'var(--color-muted)' }}
              >
                {x.state === 'done' ? (x.score ?? '—') : `${Math.floor(x.minutes)}/${x.testMinutes}′`}
              </span>
            </div>
            <div className="text-[11px] text-muted tabular-nums">
              <span style={{ color: fpsColor(x.avgFps, x.refreshHz) }}>{fmtFps(x.avgFps)}</span> FPS ·{' '}
              <span style={{ color: fpsColor(x.lowFps, x.refreshHz) }}>{fmtFps(x.lowFps)}</span> low
            </div>
          </li>
        ))}
      </ul>
    </Tile>
  );
}
