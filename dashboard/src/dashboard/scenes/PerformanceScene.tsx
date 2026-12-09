import { memo, useMemo, type ReactNode } from 'react';
import { Line, LineChart, ReferenceLine, ResponsiveContainer, YAxis } from 'recharts';
import { Num } from '../../ui/AnimatedNumber';
import { Activity, Cpu, Gauge, Thermometer, type LucideIcon } from 'lucide-react';
import { Tile, TileHead } from '../../ui/Tile';
import { f1, fPct, fTemp } from '../../lib/tweenFormats';
import { gpuHotspotLevel, levelBg, levelText, loadLevel } from '../../lib/thresholds';
import { cpuTempLimit } from '../../lib/tempLimits';
import { history, shallowEqual, useHistoryVersion, useTelemetrySelector } from '../../telemetry/connection';
import type { HistoryPoint, SeriesKey } from '../../telemetry/history';
import type { TelemetryMessage } from '../../telemetry/protocol';
import { useSensorReason } from '../useSensorReason';

// One colour per device everywhere on this page: CPU sky, GPU green, RAM grey.
const COLOR = { cpu: 'var(--color-sky)', gpu: 'var(--color-ok)', ram: 'var(--color-muted)' } as const;

const r0 = (v: number | null | undefined) => (v == null ? null : Math.round(v));
const ghz = (mhz: number | null | undefined) => (mhz == null ? null : Math.round(mhz / 100) / 10);

const selectCores = (t: TelemetryMessage | null) => t?.cpu?.cores.map((c) => r0(c.loadPct)) ?? [];
const selectClocks = (t: TelemetryMessage | null) => ({
  avg: ghz(t?.cpu?.clockMHz),
  peak: ghz(t?.cpu?.maxClockMHz),
  gpuCore: r0(t?.gpu?.coreClockMHz),
  gpuMem: r0(t?.gpu?.memoryClockMHz),
  hotspot: r0(t?.gpu?.hotspotC),
  gpuName: t?.gpu?.name ?? null,
});
const selectCpuName = (t: TelemetryMessage | null) => t?.cpu?.name ?? null;

/**
 * Page 2 — where the load goes and how it develops: per-core bars and clocks on the left,
 * load and temperature history on the right. Charts render only while the page is visible.
 */
export const PerformanceScene = memo(function PerformanceScene({ active }: { active: boolean }) {
  const version = useHistoryVersion(active);
  const points = useMemo(() => history.points(), [version]);
  const minutes = Math.max(1, Math.round(history.capacity / 60));
  // The dashed line on the temperature chart is this CPU's own limit.
  const cpuMax = cpuTempLimit(useTelemetrySelector(selectCpuName)).maxC;

  return (
    <div className="flex flex-col gap-2.5 landscape:grid landscape:h-full landscape:min-h-0 landscape:grid-cols-[5fr_7fr]">
      <div className="flex min-h-0 flex-col gap-2.5">
        <Cores />
        <Clocks />
      </div>
      <div className="flex min-h-0 flex-col gap-2.5">
        <HistoryChart
          icon={Activity}
          title="Load"
          data={points}
          domain={[0, 100]}
          reference={50}
          lines={[
            { key: 'cpu', label: 'CPU', color: COLOR.cpu },
            { key: 'gpu', label: 'GPU', color: COLOR.gpu },
            { key: 'ram', label: 'RAM', color: COLOR.ram },
          ]}
          format={fPct}
        />
        <HistoryChart
          icon={Thermometer}
          title="Temperature"
          note={`Last ${minutes} min · dashed line: CPU limit ${cpuMax} °C`}
          data={points}
          domain={[20, Math.max(100, cpuMax + 5)]}
          reference={cpuMax}
          lines={[
            { key: 'cpuTemp', label: 'CPU', color: COLOR.cpu },
            { key: 'gpuTemp', label: 'GPU', color: COLOR.gpu },
          ]}
          format={fTemp}
        />
      </div>
    </div>
  );
});

function Cores() {
  const loads = useTelemetrySelector(selectCores, shallowEqual);
  const why = useSensorReason();
  const showNumbers = loads.length <= 16;
  return (
    <Tile className="flex-1">
      <TileHead
        icon={Cpu}
        label="CPU cores"
        right={loads.length ? <span className="text-[11px] text-faint">{loads.length} cores</span> : undefined}
        className="mb-2.5"
      />
      {loads.length === 0 ? (
        <p className="py-6 text-[12px] text-faint">{why('cpu.coreLoads')}</p>
      ) : (
        <div className="flex min-h-[80px] flex-1 gap-[5px]" aria-label="Per-core load">
          {loads.map((l, i) => (
            <div key={i} className="flex flex-1 flex-col items-center gap-1.5">
              <div className="flex min-h-0 w-[58%] flex-1 items-end overflow-hidden rounded-full bg-[#2a2b2f]">
                {l !== null && (
                  <div
                    data-tween
                    className={`w-full rounded-full ${loadLevel(l) === 'normal' ? 'bg-sky' : levelBg[loadLevel(l)]}`}
                    style={{ height: `${Math.max(3, Math.min(100, l))}%` }}
                  />
                )}
              </div>
              {showNumbers && <span className="text-[10px] tabular-nums text-faint">{l ?? '–'}</span>}
            </div>
          ))}
        </div>
      )}
    </Tile>
  );
}

function Clocks() {
  const v = useTelemetrySelector(selectClocks, shallowEqual);
  const why = useSensorReason();
  return (
    <Tile className="py-2.5">
      <TileHead icon={Gauge} label="Clocks" className="mb-1.5" />
      <dl className="space-y-1.5">
        <Row label="CPU clock avg / peak" reason={why('cpu.clockMHz')} empty={v.avg === null}>
          <Num value={v.avg} format={f1} />
          {v.peak !== null && <span className="text-muted"> / {v.peak.toFixed(1)}</span>}
          <Small>GHz</Small>
        </Row>
        <Row label="GPU core · memory" reason={why('gpu.coreClockMHz')} empty={v.gpuCore === null}>
          {v.gpuCore}
          {v.gpuMem !== null && <span className="text-muted"> · {v.gpuMem}</span>}
          <Small>MHz</Small>
        </Row>
        <Row
          label="GPU hot spot"
          reason={why('gpu.hotspotC')}
          empty={v.hotspot === null}
          className={levelText[gpuHotspotLevel(v.hotspot, v.gpuName)]}
        >
          <Num value={v.hotspot} format={fTemp} />
        </Row>
      </dl>
    </Tile>
  );
}

function Row({
  label,
  reason,
  empty,
  className = '',
  children,
}: {
  label: string;
  reason: string;
  empty: boolean;
  className?: string;
  children: ReactNode;
}) {
  return (
    <div className="flex items-baseline justify-between gap-3 border-b border-border/60 pb-1.5 last:border-b-0">
      <dt className="truncate text-[12px] text-muted">{label}</dt>
      <dd className={`shrink-0 tabular-nums ${empty ? 'text-[11px] text-faint' : `text-[15px] font-semibold ${className}`}`}>
        {empty ? reason : children}
      </dd>
    </div>
  );
}

const Small = ({ children }: { children: ReactNode }) => <span className="ml-1 text-[11px] text-muted">{children}</span>;

interface LineSpec {
  key: SeriesKey;
  label: string;
  color: string;
}

function lastValue(data: HistoryPoint[], key: SeriesKey): number | null {
  for (let i = data.length - 1; i >= 0; i--) {
    const v = data[i]![key];
    if (v !== null) return v;
  }
  return null;
}

function HistoryChart({
  icon,
  title,
  note,
  data,
  lines,
  domain,
  reference,
  format,
}: {
  icon: LucideIcon;
  title: string;
  note?: string;
  data: HistoryPoint[];
  lines: LineSpec[];
  domain: [number, number];
  reference: number;
  format: (n: number) => string;
}) {
  return (
    <Tile className="flex-1">
      <TileHead
        icon={icon}
        label={title}
        className="mb-1"
        right={
          <div className="flex items-baseline gap-3.5 text-[13px] font-semibold tabular-nums">
            {lines.map((l) => (
              <span key={l.key} className="flex items-baseline gap-1.5">
                <span className="inline-block h-[2px] w-2.5 translate-y-[-3px] rounded-full" style={{ background: l.color }} />
                <span className="text-[10.5px] font-normal text-muted">{l.label}</span>
                <Num value={lastValue(data, l.key)} format={format} />
              </span>
            ))}
          </div>
        }
      />
      <div className="min-h-[70px] flex-1 portrait:h-[90px] portrait:flex-none">
        <ResponsiveContainer width="100%" height="100%">
          <LineChart data={data} margin={{ top: 2, right: 2, bottom: 2, left: 2 }}>
            <YAxis hide domain={domain} allowDataOverflow />
            <ReferenceLine y={reference} stroke="#3a3b40" strokeDasharray="2 4" />
            {lines.map((l) => (
              <Line
                key={l.key}
                type="monotone"
                dataKey={l.key}
                stroke={l.color}
                strokeWidth={1.5}
                dot={false}
                isAnimationActive={false}
                connectNulls={false}
              />
            ))}
          </LineChart>
        </ResponsiveContainer>
      </div>
      {note && <p className="mt-1 text-[10px] text-faint">{note}</p>}
    </Tile>
  );
}
