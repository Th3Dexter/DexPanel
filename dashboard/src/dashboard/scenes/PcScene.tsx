import { memo, useState, type ReactNode } from 'react';
import {
  CircleAlert,
  CircleCheck,
  CircleX,
  Cpu,
  Gamepad2,
  Gpu,
  HardDrive,
  Info,
  ListChecks,
  MemoryStick,
  MonitorCheck,
  Play,
  RotateCcw,
  Square,
  Zap,
  CircuitBoard,
  type LucideIcon,
} from 'lucide-react';
import { useHardware, hardwareStore } from '../../hardware/hardwareStore';
import {
  fmtFps,
  fpsColor,
  gameVerdict,
  ratingColor,
  ratingText,
  scoreColor,
  setupSummary,
  setupVerdict,
  severityColor,
} from '../../lib/hardware';
import type { HardwareReport, HwFinding, HwGame, HwSeverity } from '../../telemetry/protocol';
import { Tile, TileHead } from '../../ui/Tile';
import { shortHwName } from '../../lib/format';
import { FillRing } from '../overview/widgets';

/**
 * PC page: what's in the PC, how well it is set up and how its games ran — the same summary as
 * the DexPanel app's Overview on the PC. Asked for while the page is shown, then once a minute.
 */
export const PcScene = memo(function PcScene({ active }: { active: boolean }) {
  const r = useHardware(active);
  if (!r) return <div className="flex h-full items-center justify-center text-[12px] text-faint">Reading the PC's hardware…</div>;
  return (
    <div className="flex flex-col gap-3 landscape:grid landscape:h-full landscape:min-h-0 landscape:grid-cols-[0.95fr_1.25fr_1.5fr] landscape:gap-3">
      <div className="flex min-h-0 flex-col gap-3">
        <Setup r={r} />
        <Checks findings={r.findings} />
      </div>
      <Components r={r} />
      <Games r={r} />
    </div>
  );
});

function Setup({ r }: { r: HardwareReport }) {
  const s = r.system;
  return (
    <Tile className="flex-[1.25] items-center justify-between py-3">
      <TileHead icon={MonitorCheck} label="Setup" className="self-stretch" />
      <FillRing score={r.score} color={scoreColor(r.score)} min={64} max={160} caption="Setup" className="my-2" />
      <div className="text-center leading-tight">
        <div className="text-[15px] font-bold">{setupVerdict(r.score)}</div>
        <div className="mt-0.5 text-[11px] text-muted">{setupSummary(r)}</div>
        <div className="mt-0.5 text-[11px] text-faint">{[s.os, s.version].filter(Boolean).join(' ')}</div>
      </div>
    </Tile>
  );
}

// ─────────────────────────────────────────────── components

const gb = (mb: number) => `${Math.round((mb / 1024) * 10) / 10} GB`;
const size = (g: number) => (g >= 1000 ? `${Math.round(g / 100) / 10} TB` : `${Math.round(g)} GB`);
const join = (...p: (string | number | null | undefined | false)[]) => p.filter(Boolean).join(' · ');
/** Board makers as people call them. */
function shortVendor(v: string | null): string | null {
  if (!v) return null;
  const known: [RegExp, string][] = [
    [/^micro-star/i, 'MSI'],
    [/^asustek|^asus/i, 'ASUS'],
    [/^gigabyte/i, 'Gigabyte'],
    [/^asrock/i, 'ASRock'],
    [/^biostar/i, 'Biostar'],
    [/^nzxt/i, 'NZXT'],
    [/^dell/i, 'Dell'],
    [/^hewlett|^hp\b/i, 'HP'],
    [/^lenovo/i, 'Lenovo'],
  ];
  return known.find(([re]) => re.test(v))?.[1] ?? v.replace(/,?\s+(?:Co\.,?\s*)?(?:Ltd|Inc|Corp|Corporation|Technology)\.?$/i, '');
}

const DISK_KIND = { nvme: 'NVMe', ssd: 'SSD', hdd: 'HDD', usb: 'USB', unknown: null } as const;
const CHANNELS = { single: 'single channel', dual: 'dual channel', multi: 'multi-channel', unknown: null } as const;

function Components({ r }: { r: HardwareReport }) {
  const gpu = r.gpus[0];
  const m = r.memory;
  const speed = m ? Math.min(...m.modules.map((x) => x.configuredMTs ?? Infinity)) : Infinity;
  const p = r.power;
  return (
    <Tile className="min-h-0">
      <TileHead icon={CircuitBoard} label="Components" />
      <ul className="mt-2.5 flex min-h-0 flex-1 flex-col justify-between gap-2 overflow-hidden">
        {r.cpu && (
          <Part
            icon={Cpu}
            name={shortHwName(r.cpu.name) ?? 'Processor'}
            detail={join(r.cpu.cores && `${r.cpu.cores} cores`, r.cpu.threads && `${r.cpu.threads} threads`, r.cpu.socket)}
          />
        )}
        {gpu && (
          <Part
            icon={Gpu}
            name={shortHwName(gpu.name) ?? gpu.name}
            detail={join(
              gpu.vramMB && gb(gpu.vramMB),
              gpu.pcieWidth && `PCIe x${gpu.pcieWidth}`,
              r.gpus.length > 1 &&
                `+ ${r.gpus
                  .slice(1)
                  .map((g) => shortHwName(g.name) ?? g.name)
                  .join(', ')}`,
            )}
          />
        )}
        {r.board && (
          <Part
            icon={CircuitBoard}
            name={
              [shortVendor(r.board.manufacturer), r.board.product?.replace(/\s*\(.*\)\s*$/, '')].filter(Boolean).join(' ') || 'Motherboard'
            }
            detail={join(r.board.biosVersion && `BIOS ${r.board.biosVersion}`, r.board.biosDate?.slice(0, 7))}
          />
        )}
        {m && (
          <Part
            icon={MemoryStick}
            name={join(gb(m.totalMB), m.kind)}
            detail={join(
              `${m.modules.length} × ${gb(m.modules[0]?.capacityMB ?? 0)}`,
              Number.isFinite(speed) && `${speed} MT/s`,
              CHANNELS[m.channels],
            )}
          />
        )}
        {r.disks.length > 0 && (
          <Part
            icon={HardDrive}
            name={
              r.disks.length === 1 ? r.disks[0]!.model : `${r.disks.length} drives · ${size(r.disks.reduce((t, d) => t + d.sizeGB, 0))}`
            }
            detail={r.disks
              .map((d) =>
                join(
                  r.disks.length > 1 && d.model,
                  size(d.sizeGB),
                  DISK_KIND[d.kind],
                  d.volumes.map((v) => `${v.letter} ${Math.round(v.freeGB)} GB free`).join(', '),
                ),
              )
              .join(' / ')}
          />
        )}
        <Part
          icon={Zap}
          name={p.psuW ? `${p.psuW} W power supply` : 'Power supply'}
          detail={
            p.estimatedLoadW
              ? `Peak ~${p.estimatedLoadW} W measured · ${p.recommendedW} W recommended`
              : 'Enter its wattage in the DexPanel app'
          }
        />
      </ul>
    </Tile>
  );
}

function Part({ icon: Icon, name, detail }: { icon: LucideIcon; name: string; detail: string }) {
  return (
    <li className="flex min-w-0 items-center gap-2.5">
      <span className="flex size-8 shrink-0 items-center justify-center rounded-[9px] bg-sky/12 text-sky">
        <Icon className="size-[16px]" strokeWidth={1.9} />
      </span>
      <div className="min-w-0 leading-tight">
        <div className="truncate text-[13px] font-semibold">{name}</div>
        {detail && <div className="truncate text-[11px] text-muted">{detail}</div>}
      </div>
    </li>
  );
}

// ─────────────────────────────────────────────── game tests

function Games({ r }: { r: HardwareReport }) {
  const games = r.games ?? [];
  const [busy, setBusy] = useState(false);
  const toggle = () => {
    setBusy(true);
    hardwareStore.request({ gameTesting: !r.gameTesting });
    setTimeout(() => setBusy(false), 1500);
  };
  return (
    <Tile className="min-h-0">
      <TileHead
        icon={Gamepad2}
        label="Game tests"
        right={
          <button
            onClick={toggle}
            disabled={busy}
            className={`flex items-center gap-1 rounded-full px-2.5 py-1 text-[11px] font-semibold disabled:opacity-50 ${r.gameTesting ? 'bg-white/[0.08] text-text' : 'bg-sky text-on-sky'}`}
          >
            {r.gameTesting ? <Square className="size-3" strokeWidth={2.5} /> : <Play className="size-3" strokeWidth={2.5} />}
            {r.gameTesting ? 'Stop testing' : 'Start testing'}
          </button>
        }
      />
      {games.length === 0 ? (
        <p className="m-auto max-w-[300px] px-2 text-center text-[12px] leading-snug text-faint">
          {r.gameTesting
            ? 'Play a game full screen: its first 20 minutes are measured — FPS, loads, temperatures — and the result shows here.'
            : 'Start testing, then play: each game is measured during its first 20 minutes full screen. Nothing is measured while it’s off.'}
        </p>
      ) : (
        <ul className="mt-2 flex min-h-0 flex-1 flex-col gap-2 overflow-y-auto">
          {games.map((g) => (
            <GameRow key={g.id} g={g} />
          ))}
        </ul>
      )}
    </Tile>
  );
}

function GameRow({ g }: { g: HwGame }) {
  const done = g.state === 'done';
  return (
    <li className="flex items-center gap-3 rounded-[10px] bg-white/[0.035] py-2 pr-1.5 pl-2.5">
      <Badge g={g} />
      <div className="min-w-0 flex-1 leading-tight">
        <div className="flex items-center justify-between gap-2">
          <span className="truncate text-[13px] font-semibold">{g.name}</span>
          {done && (
            <button
              aria-label={`Test ${g.name} again`}
              onClick={() => hardwareStore.request({ retest: g.id })}
              className="-my-1 flex size-6 shrink-0 items-center justify-center rounded-full text-faint active:bg-white/10 active:text-text"
            >
              <RotateCcw className="size-3.5" strokeWidth={2} />
            </button>
          )}
        </div>
        <div className="mt-0.5 flex min-w-0 items-baseline gap-2.5 text-[11px] tabular-nums">
          <Figure value={fmtFps(g.avgFps)} label="FPS" color={fpsColor(g.avgFps, g.refreshHz)} />
          <Figure value={fmtFps(g.lowFps)} label="1 % low" color={fpsColor(g.lowFps, g.refreshHz)} />
          <span className="min-w-0 truncate text-muted">{done ? `${ratingText(g)} · ${gameVerdict(g)}` : gameVerdict(g)}</span>
        </div>
      </div>
    </li>
  );
}

/** Score in a ring once done; while testing, the minutes so far. */
function Badge({ g }: { g: HwGame }) {
  const done = g.state === 'done';
  const pct = done ? (g.score ?? 0) / 100 : Math.min(1, g.minutes / g.testMinutes);
  const color = done ? ratingColor(g) : 'var(--color-sky)';
  const R = 15;
  const C = 2 * Math.PI * R;
  return (
    <div className="relative size-9 shrink-0">
      <svg viewBox="0 0 36 36" className="size-full -rotate-90" aria-hidden>
        <circle cx="18" cy="18" r={R} fill="none" stroke="#2a2b2f" strokeWidth="3.5" />
        <circle
          cx="18"
          cy="18"
          r={R}
          fill="none"
          stroke={color}
          strokeWidth="3.5"
          strokeLinecap="round"
          strokeDasharray={`${C * Math.max(0.02, pct)} ${C}`}
        />
      </svg>
      <span className="absolute inset-0 flex items-center justify-center text-[11px] font-bold tabular-nums">
        {done ? (g.score ?? '—') : Math.floor(g.minutes)}
      </span>
    </div>
  );
}

function Figure({ value, label, color }: { value: string; label: string; color: string }) {
  return (
    <span className="shrink-0 whitespace-nowrap">
      <b className="text-[15px] font-bold" style={{ color }}>
        {value}
      </b>{' '}
      <span className="text-faint">{label}</span>
    </span>
  );
}

// ─────────────────────────────────────────────── checks

const ICON: Record<HwSeverity, LucideIcon> = { bad: CircleX, warn: CircleAlert, info: Info, good: CircleCheck };

function Checks({ findings }: { findings: HwFinding[] }) {
  // Things to fix and tips first; passed checks only as a count, to keep the list short.
  const shown = findings.filter((f) => f.severity !== 'good');
  const passed = findings.length - shown.length;
  return (
    <Tile className="min-h-0 flex-1">
      <TileHead icon={ListChecks} label="Checks" right={<span className="text-[11px] text-faint tabular-nums">{passed} passed</span>} />
      {shown.length === 0 ? (
        <Line icon={CircleCheck} color={severityColor.good}>
          All {passed} checks passed
        </Line>
      ) : (
        <ul className="mt-2 flex min-h-0 flex-1 flex-col gap-1.5 overflow-y-auto">
          {shown.map((f) => (
            <li key={f.id + f.title}>
              <Line icon={ICON[f.severity]} color={severityColor[f.severity]}>
                {f.title}
              </Line>
            </li>
          ))}
        </ul>
      )}
    </Tile>
  );
}

function Line({ icon: Icon, color, children }: { icon: LucideIcon; color: string; children: ReactNode }) {
  return (
    <div className="mt-1 flex items-start gap-2 text-[12px] leading-snug">
      <Icon className="mt-px size-[15px] shrink-0" style={{ color }} strokeWidth={2} />
      <span className="min-w-0">{children}</span>
    </div>
  );
}
