import { memo, type ComponentType } from 'react';
import { Bluetooth, Gamepad2, Headphones, Headset, Keyboard, Laptop, Mouse, Smartphone, Speaker, Watch } from 'lucide-react';
import type { PeripheralDevice, PeripheralKind } from '../../telemetry/protocol';
import { useMediaState } from '../../media/mediaStore';
import { HelperMissing } from './MediaScene';

const ICONS: Record<PeripheralKind, ComponentType<{ className?: string; strokeWidth?: number }>> = {
  headphones: Headphones,
  headset: Headset,
  speaker: Speaker,
  mouse: Mouse,
  keyboard: Keyboard,
  gamepad: Gamepad2,
  phone: Smartphone,
  watch: Watch,
  computer: Laptop,
  other: Bluetooth,
};

/** Battery colour: red when nearly empty, amber when low. */
export function batteryTone(pct: number): 'crit' | 'warn' | 'ok' {
  if (pct <= 15) return 'crit';
  if (pct <= 30) return 'warn';
  return 'ok';
}

/**
 * Page 5 — Devices: paired Bluetooth devices (from the DexPanel app on the PC), connected ones
 * first, with battery and signal where Windows knows them.
 */
export const DevicesScene = memo(function DevicesScene() {
  const { helper, devices } = useMediaState();
  if (helper === false) return <HelperMissing />;
  if (!devices) return <div className="flex h-full items-center justify-center text-[12px] text-faint">Looking for devices…</div>;
  if (devices.devices.length === 0)
    return (
      <div className="flex h-full flex-col items-center justify-center gap-2 px-6 text-center">
        <Bluetooth className="size-6 text-faint" strokeWidth={1.5} />
        <p className="text-[15px]">No Bluetooth devices</p>
        <p className="max-w-[440px] text-[12px] leading-relaxed text-muted">
          Devices paired with the PC in Windows Settings → Bluetooth &amp; devices show up here. Devices on a USB receiver (dongle) can't be
          seen by Windows.
        </p>
      </div>
    );

  // Connected devices come first; up to 8 fit (2 rows). Two big cards per row for a few, else tiles.
  const list = devices.devices.slice(0, 8);
  const cols = list.length <= 4 ? 2 : list.length <= 6 ? 3 : 4;
  const GAP = 12;
  return (
    <div className="flex h-full flex-wrap content-center justify-center" style={{ gap: GAP }}>
      {list.map((d) => (
        <div key={d.id} style={{ width: `calc((100% - ${(cols - 1) * GAP}px) / ${cols})` }}>
          {cols === 2 ? <DeviceRow device={d} /> : <DeviceTile device={d} />}
        </div>
      ))}
    </div>
  );
});

function DeviceIcon({ device: d, big }: { device: PeripheralDevice; big: boolean }) {
  const Icon = ICONS[d.kind] ?? Bluetooth;
  return (
    <div
      className={`flex shrink-0 items-center justify-center rounded-full ${big ? 'size-13' : 'size-10'} ${
        d.connected ? 'bg-sky/12 text-sky' : 'bg-white/[0.04] text-faint'
      }`}
    >
      <Icon className={big ? 'size-6' : 'size-5'} strokeWidth={1.6} />
    </div>
  );
}

function Status({ device: d }: { device: PeripheralDevice }) {
  return (
    <div className="flex items-center gap-2 text-[12px]">
      <span className={`size-1.5 shrink-0 rounded-full ${d.connected ? 'bg-ok' : 'bg-faint'}`} />
      <span className={`truncate ${d.connected ? 'text-muted' : 'text-faint'}`}>{d.connected ? 'Connected' : 'Not connected'}</span>
      {d.connected && d.signalPct !== null && <SignalBars pct={d.signalPct} />}
    </div>
  );
}

function Battery({ device: d, big }: { device: PeripheralDevice; big: boolean }) {
  if (d.batteryPct === null) return null;
  const tone = batteryTone(d.batteryPct);
  return (
    <div className="flex shrink-0 flex-col items-end gap-1.5">
      <span
        className={`font-bold tabular-nums leading-none ${big ? 'text-[24px]' : 'text-[19px]'} ${
          tone === 'crit' ? 'text-crit' : tone === 'warn' ? 'text-warn' : d.connected ? 'text-text' : 'text-muted'
        }`}
      >
        {d.batteryPct}
        <span className="text-[12px] text-muted">%</span>
      </span>
      <BatteryBar pct={d.batteryPct} tone={tone} dim={!d.connected} />
    </div>
  );
}

/** Wide card (up to 4 devices): icon, name and status, battery on the right. */
function DeviceRow({ device: d }: { device: PeripheralDevice }) {
  return (
    <div className={`tile flex h-[118px] flex-row items-center gap-3.5 px-4 ${d.connected ? '' : 'opacity-70'}`}>
      <DeviceIcon device={d} big />
      <div className="min-w-0 flex-1">
        <p className={`truncate text-[16px] font-semibold ${d.connected ? 'text-text' : 'text-muted'}`}>{d.name}</p>
        <div className="mt-1">
          <Status device={d} />
        </div>
      </div>
      <Battery device={d} big />
    </div>
  );
}

/** Tile (5–8 devices): icon and battery on top, the name gets the full width below. */
function DeviceTile({ device: d }: { device: PeripheralDevice }) {
  return (
    <div className={`tile flex h-[132px] flex-col justify-between p-3.5 ${d.connected ? '' : 'opacity-70'}`}>
      <div className="flex items-start justify-between">
        <DeviceIcon device={d} big={false} />
        <Battery device={d} big={false} />
      </div>
      <div className="min-w-0">
        <p className={`truncate text-[14px] font-semibold ${d.connected ? 'text-text' : 'text-muted'}`}>{d.name}</p>
        <div className="mt-0.5">
          <Status device={d} />
        </div>
      </div>
    </div>
  );
}

function BatteryBar({ pct, tone, dim }: { pct: number; tone: 'crit' | 'warn' | 'ok'; dim: boolean }) {
  const color = tone === 'crit' ? 'bg-crit' : tone === 'warn' ? 'bg-warn' : dim ? 'bg-faint' : 'bg-ok';
  return (
    <div className="flex items-center gap-[2px]" aria-label={`Battery ${pct}%`}>
      <div className="h-[11px] w-[26px] rounded-[3px] border border-[#3a3a3c] p-[1.5px]">
        <div className={`h-full rounded-[1.5px] ${color}`} style={{ width: `${Math.max(4, pct)}%` }} />
      </div>
      <div className="h-[4px] w-[2px] rounded-r-[1px] bg-[#3a3a3c]" />
    </div>
  );
}

function SignalBars({ pct }: { pct: number }) {
  const on = pct >= 75 ? 4 : pct >= 50 ? 3 : pct >= 25 ? 2 : 1;
  return (
    <span className="ml-1 flex items-end gap-[2px]" aria-label={`Signal ${pct}%`}>
      {[4, 6, 8, 10].map((h, i) => (
        <span key={h} className={`w-[3px] rounded-[1px] ${i < on ? 'bg-muted' : 'bg-[#2a2a2c]'}`} style={{ height: h }} />
      ))}
    </span>
  );
}
