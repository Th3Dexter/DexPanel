import { memo, useState } from 'react';
import { ArrowDown, ArrowUp, Gauge, HardDrive, ListTree, Network as NetworkIcon } from 'lucide-react';
import { Sparkline } from '../../ui/Sparkline';
import { Meter, TileHead } from '../../ui/Tile';
import { Num } from '../../ui/AnimatedNumber';
import { fmtBytes, fmtGBValue } from '../../lib/format';
import { fMem, fPct, fPct1, fRate } from '../../lib/tweenFormats';
import { diskFullLevel } from '../../lib/thresholds';
import { history, useHistoryVersion, useTelemetrySelector } from '../../telemetry/connection';
import type { HungApp, ProcessEntry, ProcessesTelemetry, TelemetryMessage } from '../../telemetry/protocol';
import { useMediaState } from '../../media/mediaStore';
import { EndConfirm, isProtected } from '../ProcessActions';
import { useSensorReason } from '../useSensorReason';

const SPARK_POINTS = 60;
const selectProcesses = (t: TelemetryMessage | null) => t?.processes ?? null;
const selectNetwork = (t: TelemetryMessage | null) => t?.network ?? null;
const selectStorage = (t: TelemetryMessage | null) => t?.storage ?? null;
const CARD = 'tile';

/** Page 3 — what is running (task manager) on the left; network and disks on the right. */
export const SystemScene = memo(function SystemScene({ active }: { active: boolean }) {
  return (
    <div className="flex flex-col gap-3 landscape:grid landscape:h-full landscape:min-h-0 landscape:grid-cols-[1.25fr_1fr] landscape:gap-3">
      <Processes />
      <div className="flex min-h-0 flex-col gap-3">
        <Network active={active} />
        <Disks />
      </div>
    </div>
  );
});

// ---------------------------------------------------------------- processes

type Sort = 'cpu' | 'memory';
interface Row extends Omit<ProcessEntry, 'memoryMB'> {
  memoryMB: number | null;
  hungSince: number | null;
}

/** The sorted list, with apps that don't respond pinned on top (even when not among the busiest). */
export function processRows(p: ProcessesTelemetry | null, sort: Sort, hung: readonly HungApp[]): Row[] {
  if (!p) return [];
  const list = sort === 'cpu' && p.byCpu ? p.byCpu : p.byMemory;
  const all = [...list, ...(p.byCpu ?? []), ...p.byMemory];
  const hungBy = new Map(hung.map((h) => [h.name.toLowerCase(), h.since]));
  const pinned: Row[] = hung.map((h) => {
    const e = all.find((x) => x.name.toLowerCase() === h.name.toLowerCase());
    return { name: h.name, instances: e?.instances ?? 1, cpuPct: e?.cpuPct ?? null, memoryMB: e?.memoryMB ?? null, hungSince: h.since };
  });
  const rest = list.filter((e) => !hungBy.has(e.name.toLowerCase())).map((e) => ({ ...e, hungSince: null }));
  return [...pinned, ...rest];
}

function Processes() {
  const p = useTelemetrySelector(selectProcesses);
  const { hung, helper } = useMediaState();
  const why = useSensorReason();
  const [sort, setSort] = useState<Sort>('cpu');
  const [selected, setSelected] = useState<string | null>(null);
  const [confirm, setConfirm] = useState<Row | null>(null);
  // CPU ranking needs two samples; until then (or if unavailable) fall back to memory.
  const bySort: Sort = sort === 'cpu' && p?.byCpu ? 'cpu' : 'memory';
  const rows = processRows(p, bySort, helper ? (hung?.apps ?? []) : []);
  // Bars are relative to the top entry, so small values still read clearly.
  const top = Math.max(1e-9, ...rows.map((e) => (bySort === 'cpu' ? (e.cpuPct ?? 0) : (e.memoryMB ?? 0))));
  const sel = rows.find((r) => r.name === selected) ?? null;

  return (
    <section className={`${CARD} flex min-h-0 min-w-0 flex-col px-3 pt-2.5 pb-2`}>
      <div className="mb-1.5 flex items-center justify-between gap-3 pl-0.5">
        <h2 className="flex items-center gap-1.5 text-[14px] font-semibold">
          <ListTree className="size-[17px] text-sky" strokeWidth={2} />
          Processes{p && <span className="text-[11px] font-normal text-faint tabular-nums">{p.count} running</span>}
        </h2>
        <div className="flex rounded-full bg-white/[0.05] p-0.5 text-[11px]" role="tablist" aria-label="Sort processes">
          {(['cpu', 'memory'] as const).map((k) => (
            <button
              key={k}
              role="tab"
              aria-selected={sort === k}
              onClick={() => setSort(k)}
              className={`rounded-full px-3 py-0.5 font-medium transition-colors ${sort === k ? 'bg-sky text-on-sky' : 'text-muted'}`}
            >
              {k === 'cpu' ? 'CPU' : 'Memory'}
            </button>
          ))}
        </div>
      </div>

      {!p ? (
        <p className="px-1 py-4 text-[12px] text-faint">{why('processes.memory')}</p>
      ) : (
        <>
          <div className="grid grid-cols-[1fr_56px_70px] gap-x-2 border-b border-border px-2 pb-1 text-[9.5px] uppercase tracking-[0.08em] text-faint">
            <span>Name</span>
            <span className="text-right">CPU</span>
            <span className="text-right">Memory</span>
          </div>
          <ul className="no-scrollbar -mx-0.5 min-h-0 flex-1 overflow-y-auto overscroll-contain px-0.5 pt-1" aria-label="Processes">
            {rows.map((e) => (
              <ProcessRow
                key={e.name}
                e={e}
                sort={bySort}
                top={top}
                selected={e.name === selected}
                onSelect={() => setSelected((s) => (s === e.name ? null : e.name))}
              />
            ))}
          </ul>
          {sort === 'cpu' && !p.byCpu && (
            <p className="mt-1 px-1 text-[10.5px] text-faint">
              CPU per process not available yet ({why('processes.cpu')}) · sorted by memory
            </p>
          )}
          {sel && (
            <div className="mt-1.5 flex items-center gap-3 border-t border-border pt-2 pl-1">
              <div className="min-w-0 flex-1 leading-tight">
                <div className="truncate text-[13px] font-medium">{sel.name}</div>
                <div className="truncate text-[10.5px] text-faint">
                  {sel.instances > 1 ? `${sel.instances} processes` : '1 process'}
                  {sel.hungSince !== null && <span className="text-crit"> · not responding</span>}
                </div>
              </div>
              {isProtected(sel.name) ? (
                <span className="shrink-0 text-[11px] text-faint">Part of Windows — can't be ended</span>
              ) : (
                <button
                  onClick={() => setConfirm(sel)}
                  className="shrink-0 rounded-full border border-crit/50 bg-crit/15 px-4 py-1.5 text-[12px] font-medium text-crit active:bg-crit/30"
                >
                  End task
                </button>
              )}
            </div>
          )}
        </>
      )}
      {confirm && (
        <EndConfirm
          name={confirm.name}
          instances={confirm.instances}
          onClose={() => {
            setConfirm(null);
            setSelected(null);
          }}
        />
      )}
    </section>
  );
}

function ProcessRow({ e, sort, top, selected, onSelect }: { e: Row; sort: Sort; top: number; selected: boolean; onSelect: () => void }) {
  const value = sort === 'cpu' ? e.cpuPct : e.memoryMB;
  const pct = value === null ? 0 : Math.min(100, (value / top) * 100);
  const hung = e.hungSince !== null;
  return (
    <li>
      <button
        onClick={onSelect}
        aria-pressed={selected}
        className={`relative grid h-[26px] w-full grid-cols-[1fr_56px_70px] items-center gap-x-2 overflow-hidden rounded-[7px] px-2 text-left text-[13px] transition-colors ${
          selected ? 'bg-white/[0.09]' : hung ? 'bg-crit/10' : 'active:bg-white/[0.05]'
        }`}
      >
        {/* Load bar behind the row. */}
        <span aria-hidden className="absolute right-2 bottom-[2px] left-2 h-[2px] overflow-hidden rounded-full">
          <span data-tween className={`block h-full rounded-full ${hung ? 'bg-crit/70' : 'bg-sky/55'}`} style={{ width: `${pct}%` }} />
        </span>
        <span className="relative flex min-w-0 items-center gap-1.5">
          {hung && <span className="size-[6px] shrink-0 rounded-full bg-crit" aria-label="Not responding" />}
          <span className="truncate">{e.name}</span>
          {e.instances > 1 && <span className="shrink-0 text-[10.5px] text-faint">×{e.instances}</span>}
          {hung && (
            <span className="shrink-0 rounded-full bg-crit/20 px-1.5 text-[9px] uppercase tracking-[0.06em] text-crit">Not responding</span>
          )}
        </span>
        <span className={`relative text-right tabular-nums ${sort === 'cpu' ? '' : 'text-muted'}`}>
          {e.cpuPct === null ? <span className="text-faint">—</span> : <Num value={e.cpuPct} format={fPct1} />}
        </span>
        <span className={`relative text-right tabular-nums ${sort === 'memory' ? '' : 'text-muted'}`}>
          {e.memoryMB === null ? <span className="text-faint">—</span> : <Num value={e.memoryMB} format={fMem} />}
        </span>
      </button>
    </li>
  );
}

// ---------------------------------------------------------------- network

function Network({ active }: { active: boolean }) {
  const n = useTelemetrySelector(selectNetwork);
  useHistoryVersion(active);
  const why = useSensorReason();
  const down = history.tail('down', SPARK_POINTS);
  const up = history.tail('up', SPARK_POINTS);
  const max = Math.max(64 * 1024, ...down.map((v) => v ?? 0), ...up.map((v) => v ?? 0));

  return (
    <section className={`${CARD} px-3.5 pt-2.5 pb-2`}>
      <TileHead
        icon={NetworkIcon}
        label="Network"
        right={
          <span className="shrink-0 text-[10.5px] text-faint tabular-nums">
            {fmtBytes(n?.totalReceivedBytes ?? null) ?? '—'} in · {fmtBytes(n?.totalSentBytes ?? null) ?? '—'} out
          </span>
        }
        className="mb-1.5"
      />
      <div className="grid grid-cols-[1fr_1fr_0.8fr] gap-3">
        <Rate
          icon={<ArrowDown className="size-3.5 text-sky" strokeWidth={2} />}
          label="Down"
          value={n?.downloadBps ?? null}
          reason={why('network.throughput')}
        />
        <Rate
          icon={<ArrowUp className="size-3.5 text-ok" strokeWidth={2} />}
          label="Up"
          value={n?.uploadBps ?? null}
          reason={why('network.throughput')}
        />
        <Ping ms={n?.pingMs ?? null} target={n?.pingTarget ?? null} />
      </div>
      <div className="relative mt-2" aria-hidden>
        <Sparkline values={down} max={max} height={30} stroke="var(--color-sky)" area />
        <div className="absolute inset-0">
          <Sparkline values={up} max={max} height={30} stroke="var(--color-ok)" area />
        </div>
      </div>
      <div className="mt-0.5 flex justify-between gap-2 text-[10px] text-faint tabular-nums">
        <span className="shrink-0">
          Jitter <span className={pingLevel(n?.jitterMs ?? null, 10, 30)}>{ms(n?.jitterMs)}</span> · Loss{' '}
          <span className={pingLevel(n?.lossPct ?? null, 0.1, 5)}>{n?.lossPct == null ? '—' : `${Math.round(n.lossPct)} %`}</span> · Router{' '}
          {ms(n?.gatewayPingMs)}
        </span>
        <span className="truncate">{n?.adapters.join(', ')}</span>
      </div>
    </section>
  );
}

const ms = (v: number | null | undefined) => (v == null ? '—' : `${v < 10 ? v.toFixed(1) : Math.round(v)} ms`);

/** Amber from `warn`, red from `crit` (ping, jitter or loss). */
export const pingLevel = (v: number | null, warn: number, crit: number) =>
  v === null ? '' : v >= crit ? 'text-crit' : v >= warn ? 'text-warn' : '';

/** Round trip to the internet host: what games feel as lag. */
function Ping({ ms: value, target }: { ms: number | null; target: string | null }) {
  return (
    <div className="min-w-0" title={target ? `Ping to ${target}` : undefined}>
      <div className="flex items-center gap-1.5 text-[10px] uppercase tracking-[0.08em] text-faint">
        <Gauge className="size-3.5 text-sky" strokeWidth={2} />
        Ping
      </div>
      <div className={`mt-0.5 truncate text-[18px] font-bold leading-tight tabular-nums ${pingLevel(value, 60, 120)}`}>
        {target === null ? <span className="text-[12px] font-normal text-faint">Off</span> : value === null ? '—' : `${Math.round(value)}`}
        {target !== null && value !== null && <span className="ml-0.5 text-[11px] font-normal text-muted">ms</span>}
      </div>
    </div>
  );
}

function Rate({ icon, label, value, reason }: { icon: React.ReactNode; label: string; value: number | null; reason: string }) {
  return (
    <div className="min-w-0">
      <div className="flex items-center gap-1.5 text-[10px] uppercase tracking-[0.08em] text-faint">
        {icon}
        {label}
      </div>
      <div className={`mt-0.5 truncate text-[18px] font-bold leading-tight tabular-nums ${value === null ? 'text-[12px] text-faint' : ''}`}>
        {value !== null ? <Num value={value} format={fRate} /> : reason}
      </div>
    </div>
  );
}

// ---------------------------------------------------------------- disks

function Disks() {
  const s = useTelemetrySelector(selectStorage);
  const why = useSensorReason();
  return (
    <section className={`${CARD} flex min-h-0 flex-1 flex-col px-3.5 pt-2.5 pb-2.5`}>
      <TileHead icon={HardDrive} label="Disks" className="mb-2" />
      {!s ? (
        <p className="text-[12px] text-faint">{why('storage.capacity')}</p>
      ) : (
        <ul className="no-scrollbar flex min-h-0 flex-col gap-2 overflow-y-auto overscroll-contain">
          {s.drives.map((d) => (
            <li key={d.name}>
              <div className="flex items-baseline justify-between gap-3 text-[13px] leading-tight">
                <span className="truncate">
                  {d.name}
                  {d.label && <span className="ml-1.5 text-[11px] text-faint">{d.label}</span>}
                </span>
                <span className="shrink-0 text-[11px] text-muted">{fmtGBValue(d.freeGB) ?? '—'} free</span>
              </div>
              <Meter pct={d.usedPct} level={diskFullLevel(d.usedPct)} className="mt-1" />
              <div className="mt-0.5 flex justify-between text-[10px] tabular-nums text-faint">
                <span>R {d.readBps !== null ? <Num value={d.readBps} format={fRate} /> : '—'}</span>
                <span>W {d.writeBps !== null ? <Num value={d.writeBps} format={fRate} /> : '—'}</span>
                <span>{d.activePct !== null ? <Num value={d.activePct} format={fPct} /> : '—'} active</span>
              </div>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}
