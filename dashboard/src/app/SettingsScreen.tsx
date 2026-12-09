import { useState, useSyncExternalStore, type ComponentType, type ReactNode } from 'react';
import {
  Activity,
  Bluetooth,
  CalendarDays,
  ChevronDown,
  ChevronLeft,
  ChevronUp,
  Grid3x3,
  LayoutDashboard,
  LayoutGrid,
  LayoutTemplate,
  ListTree,
  MonitorCheck,
  MonitorSmartphone,
  Music,
  Palette,
  Plus,
  Trash2,
  type LucideIcon,
} from 'lucide-react';
import { TileHead } from '../ui/Tile';
import {
  configStore,
  MAX_CUSTOM_PAGES,
  MAX_PAGE_NAME,
  orderedPageIds,
  type Accent,
  type Backdrop,
  type UiSize,
  type ConfigPatch,
  type SceneId,
  type StartScene,
} from '../config/dashboardConfig';
import { useConfig } from '../config/useConfig';
import { ACCENT_PRESETS, ACCENT_PRESET_IDS, accentColor, isHexColor, looksLikeWarning, type AccentPreset } from '../lib/accent';
import { wakeLock, type WakeLockStatus } from '../oled/wakeLock';

const update = (p: ConfigPatch) => configStore().update(p);

type Icon = ComponentType<{ className?: string; strokeWidth?: number }>;

/** Every page, in swipe order. Overview is always on. */
const PAGES: {
  id: 'overview' | SceneId;
  title: string;
  hint: string;
  icon: Icon;
}[] = [
  {
    id: 'overview',
    title: 'Overview',
    hint: 'CPU, GPU and RAM at a glance',
    icon: LayoutDashboard,
  },
  {
    id: 'performance',
    title: 'Performance',
    hint: 'Cores, clocks, history',
    icon: Activity,
  },
  { id: 'media', title: 'Media', hint: 'Music and volumes', icon: Music },
  { id: 'deck', title: 'Deck', hint: 'Your buttons', icon: Grid3x3 },
  { id: 'calendar', title: 'Calendar', hint: 'Your day and notifications', icon: CalendarDays },
  {
    id: 'devices',
    title: 'Devices',
    hint: 'Bluetooth and battery',
    icon: Bluetooth,
  },
  {
    id: 'system',
    title: 'System',
    hint: 'Processes, network, ping, disks',
    icon: ListTree,
  },
  { id: 'pc', title: 'PC', hint: 'Setup score, parts, game tests', icon: MonitorCheck },
];

/**
 * Settings stored on this phone. They override the agent's dashboard.json, which overrides the
 * built-in defaults. "Reset" drops the phone's changes.
 */
export function SettingsScreen({ onClose }: { onClose: () => void }) {
  const c = useConfig();
  const wl = useSyncExternalStore(wakeLock().subscribe, wakeLock().getStatus);
  const isOn = (id: 'overview' | SceneId) => id === 'overview' || c.scenes[id];
  const startOptions: [StartScene, string][] = [
    ['last', 'Last used'],
    ...PAGES.filter((p) => isOn(p.id)).map((p): [StartScene, string] => [p.id, p.title]),
  ];
  // A start page that was switched off falls back to "Last used".
  const start = startOptions.some(([v]) => v === c.startScene) ? c.startScene : 'last';

  return (
    <main className="safe-area mx-auto flex h-full max-w-[430px] flex-col gap-4 overflow-y-auto landscape:max-w-[880px]">
      <header className="flex items-center gap-3">
        <button
          onClick={onClose}
          aria-label="Back"
          className="-ml-1 flex size-9 items-center justify-center rounded-full bg-surface text-muted active:text-text"
        >
          <ChevronLeft className="size-5" strokeWidth={1.75} />
        </button>
        <h1 className="text-[22px] font-light tracking-tight">Settings</h1>
      </header>

      <Group
        title="Pages"
        icon={LayoutGrid}
        note="Swipe order, top to bottom. Show or hide the built-in pages, or add your own: hold your page on the dashboard to put tiles on it."
      >
        <PagesEditor />
        <Row label="Open on">
          <select
            value={start}
            onChange={(e) => update({ startScene: e.target.value as StartScene })}
            className="h-8 rounded-[8px] border border-border bg-bg px-2 text-[13px] text-text"
          >
            {startOptions.map(([v, text]) => (
              <option key={v} value={v}>
                {text}
              </option>
            ))}
          </select>
        </Row>
      </Group>

      <div className="grid items-start gap-4 landscape:grid-cols-2">
        <Group title="Look" icon={Palette}>
          <AccentPicker value={c.accent} onChange={(v) => update({ accent: v })} />
          <Choice<Backdrop>
            label="Background"
            hint="1: flowing contour lines · 2: soft glow from the edges · rests while the screen is dimmed"
            value={c.backdrop}
            options={[
              ['off', 'Off'],
              ['lines', 'Background 1'],
              ['aurora', 'Background 2'],
            ]}
            onChange={(v) => update({ backdrop: v })}
          />
          {c.backdrop !== 'off' && (
            <Toggle
              label="Follows the PC"
              hint="Livelier under load, warmer when hot, pulses with music"
              value={c.backdropReactive}
              onChange={(v) => update({ backdropReactive: v })}
            />
          )}
          <Choice<UiSize>
            label="Size"
            hint="The app scales to this screen; nudge it if you like"
            value={c.uiSize}
            options={[
              ['small', 'Smaller'],
              ['auto', 'Auto'],
              ['large', 'Larger'],
            ]}
            onChange={(v) => update({ uiSize: v })}
          />
          <Toggle
            label="Animate values"
            hint="Numbers, the health ring and bars glide to new values"
            value={c.animateValues}
            onChange={(v) => update({ animateValues: v })}
          />
          <Choice
            label="Refresh"
            hint="How often the screen redraws"
            value={c.refreshMs}
            options={[
              [1000, '1 s'],
              [2000, '2 s'],
              [5000, '5 s'],
            ]}
            onChange={(v) => update({ refreshMs: v })}
          />
          <Choice
            label="History"
            hint="Graphs and Peak / Avg"
            value={c.historyMinutes}
            options={[
              [2, '2 min'],
              [5, '5 min'],
              [10, '10 min'],
              [15, '15 min'],
            ]}
            onChange={(v) => update({ historyMinutes: v })}
          />
        </Group>

        <Group
          title="Screen"
          icon={MonitorSmartphone}
          note="Less time with the same pixels lit. A web app can't change iOS brightness or prevent burn-in completely."
        >
          <Toggle
            label="Keep screen on"
            hint={wakeLockHint(wl)}
            value={c.oled.keepScreenOn}
            onChange={(v) => update({ oled: { keepScreenOn: v } })}
          />
          <Choice
            label="Dim after"
            value={c.oled.dimAfterSec}
            options={[
              [0, 'Never'],
              [30, '30 s'],
              [60, '1 min'],
              [120, '2 min'],
              [300, '5 min'],
            ]}
            onChange={(v) => update({ oled: { dimAfterSec: v } })}
          />
          <Choice
            label="Dim level"
            value={c.oled.dimLevel}
            options={[
              [40, 'Light'],
              [60, 'Medium'],
              [80, 'Strong'],
              [100, 'Black'],
            ]}
            onChange={(v) => update({ oled: { dimLevel: v } })}
          />
          <Toggle
            label="Pixel shift"
            hint="Moves everything by up to 2 px every few minutes"
            value={c.oled.pixelShift}
            onChange={(v) => update({ oled: { pixelShift: v } })}
          />
          <Toggle
            label="Reduce motion"
            hint="No transitions or animations (spinning fan, deck LEDs)"
            value={c.oled.reducedMotion}
            onChange={(v) => update({ oled: { reducedMotion: v } })}
          />
        </Group>
      </div>

      <button
        onClick={() => configStore().resetLocal()}
        className="mb-2 h-10 shrink-0 rounded-[10px] border border-border text-[13px] text-muted active:bg-surface"
      >
        Reset to defaults
      </button>
    </main>
  );
}

function wakeLockHint(s: WakeLockStatus): string {
  switch (s) {
    case 'active':
      return 'On while DexPanel is open';
    case 'unsupported':
      return 'Needs the https:// address. Until then set Auto-Lock to Never';
    case 'denied':
      return 'iOS refused (e.g. Low Power Mode). Auto-Lock decides';
    default:
      return 'Off: iOS Auto-Lock decides';
  }
}

/** All pages in swipe order: move up/down, show/hide built-in ones, add, rename and delete your own. */
function PagesEditor() {
  const c = useConfig();
  const order = orderedPageIds(c);
  const [confirmDelete, setConfirmDelete] = useState<string | null>(null);
  const move = (id: string, by: -1 | 1) => {
    const i = order.indexOf(id);
    const j = i + by;
    if (j < 0 || j >= order.length) return;
    const next = [...order];
    [next[i], next[j]] = [next[j]!, next[i]!];
    update({ pageOrder: next });
  };
  const addPage = () => {
    const id = `c${Date.now().toString(36).slice(-8)}`;
    const name = `Page ${c.customPages.length + 1}`;
    update({ customPages: [...c.customPages, { id, name, layout: [] }], pageOrder: [...order, id] });
  };
  const rename = (id: string, name: string) =>
    update({ customPages: c.customPages.map((p) => (p.id === id ? { ...p, name: name.slice(0, MAX_PAGE_NAME) } : p)) });
  const remove = (id: string) => {
    update({ customPages: c.customPages.filter((p) => p.id !== id), pageOrder: order.filter((x) => x !== id) });
    setConfirmDelete(null);
  };

  return (
    <div className="py-2">
      <ol className="grid gap-1.5">
        {order.map((id, i) => {
          const builtIn = PAGES.find((p) => p.id === id);
          const custom = c.customPages.find((p) => p.id === id);
          const on = builtIn ? builtIn.id === 'overview' || c.scenes[builtIn.id as SceneId] : true;
          const Icon = builtIn?.icon ?? LayoutTemplate;
          return (
            <li
              key={id}
              className={`flex items-center gap-2 rounded-[14px] border py-1.5 pr-1.5 pl-2 ${on ? 'border-white/[0.07] bg-white/[0.045]' : 'border-border'}`}
            >
              <span
                className={`flex size-8 shrink-0 items-center justify-center rounded-[9px] ${on ? 'bg-sky/12 text-sky' : 'bg-white/[0.03] text-faint'}`}
              >
                <Icon className="size-[17px]" strokeWidth={1.75} />
              </span>
              {custom ? (
                <PageNameInput name={custom.name} onRename={(name) => rename(id, name)} />
              ) : (
                <span className="min-w-0 flex-1 px-1.5">
                  <span className={`block truncate text-[14px] leading-tight ${on ? 'text-text' : 'text-muted'}`}>{builtIn?.title}</span>
                  <span className="block truncate text-[11px] leading-snug text-faint">
                    {builtIn?.id === 'overview' ? 'Always on' : builtIn?.hint}
                  </span>
                </span>
              )}
              {builtIn && builtIn.id !== 'overview' && (
                <Switch on={on} label={`Show ${builtIn.title}`} onChange={() => update({ scenes: { [builtIn.id]: !on } })} />
              )}
              {custom &&
                (confirmDelete === id ? (
                  <button onClick={() => remove(id)} className="rounded-full bg-crit px-2.5 py-1 text-[11px] font-semibold text-white">
                    Delete
                  </button>
                ) : (
                  <IconButton label={`Delete ${custom.name}`} onClick={() => setConfirmDelete(id)}>
                    <Trash2 className="size-4" strokeWidth={1.9} />
                  </IconButton>
                ))}
              <IconButton label="Move up" disabled={i === 0} onClick={() => move(id, -1)}>
                <ChevronUp className="size-4" strokeWidth={2} />
              </IconButton>
              <IconButton label="Move down" disabled={i === order.length - 1} onClick={() => move(id, 1)}>
                <ChevronDown className="size-4" strokeWidth={2} />
              </IconButton>
            </li>
          );
        })}
      </ol>
      <button
        onClick={addPage}
        disabled={c.customPages.length >= MAX_CUSTOM_PAGES}
        className="mt-2 flex w-full items-center justify-center gap-1.5 rounded-[14px] border border-dashed border-white/15 py-2.5 text-[13px] text-muted active:bg-white/5 disabled:opacity-40"
      >
        <Plus className="size-4" strokeWidth={2} />
        Add page
      </button>
    </div>
  );
}

function IconButton({
  label,
  onClick,
  disabled = false,
  children,
}: {
  label: string;
  onClick: () => void;
  disabled?: boolean;
  children: ReactNode;
}) {
  return (
    <button
      aria-label={label}
      onClick={onClick}
      disabled={disabled}
      className="flex size-8 shrink-0 items-center justify-center rounded-full text-muted active:bg-white/10 disabled:opacity-25"
    >
      {children}
    </button>
  );
}

/**
 * Page name field. It edits its own draft so the field can be empty while typing (the saved config
 * never holds an empty name); leaving it empty puts the previous name back.
 */
function PageNameInput({ name, onRename }: { name: string; onRename: (name: string) => void }) {
  const [draft, setDraft] = useState(name);
  return (
    <input
      value={draft}
      onChange={(e) => {
        setDraft(e.target.value);
        if (e.target.value.trim()) onRename(e.target.value);
      }}
      onBlur={() => !draft.trim() && setDraft(name)}
      onKeyDown={(e) => e.key === 'Enter' && e.currentTarget.blur()}
      maxLength={MAX_PAGE_NAME}
      enterKeyHint="done"
      placeholder="Page name"
      aria-label="Page name"
      className="min-w-0 flex-1 rounded-[8px] bg-transparent px-1.5 py-1 text-[14px] text-text outline-none placeholder:text-faint focus:bg-white/[0.06]"
    />
  );
}

function Switch({ on, label, onChange }: { on: boolean; label: string; onChange: () => void }) {
  return (
    <button
      role="switch"
      aria-checked={on}
      aria-label={label}
      onClick={onChange}
      className={`relative h-[22px] w-[38px] shrink-0 rounded-full transition-colors ${on ? 'bg-sky' : 'bg-[#2a2b2f]'}`}
    >
      <span className={`absolute top-[2px] size-[18px] rounded-full bg-white transition-[left] ${on ? 'left-[18px]' : 'left-[2px]'}`} />
    </button>
  );
}

function Group({ title, icon, note, children }: { title: string; icon: LucideIcon; note?: string; children: ReactNode }) {
  return (
    <section className="tile px-4 pt-3 pb-1">
      <TileHead icon={icon} label={title} />
      {note && <p className="mt-1 text-[11px] leading-snug text-faint">{note}</p>}
      <div className="mt-1">{children}</div>
    </section>
  );
}

function Row({ label, hint, children }: { label: string; hint?: string; children: ReactNode }) {
  return (
    <div className="flex items-center justify-between gap-4 py-2.5 not-last:border-b not-last:border-border">
      <div className="min-w-0">
        <div className="text-[14px] leading-tight">{label}</div>
        {hint && <div className="mt-0.5 text-[11px] leading-snug text-faint">{hint}</div>}
      </div>
      {children}
    </div>
  );
}

/** Preset colours, plus any colour from the system colour picker (spectrum, grid or RGB sliders). */
function AccentPicker({ value, onChange }: { value: Accent; onChange: (v: Accent) => void }) {
  const custom = isHexColor(value) ? value : null;
  const shown = accentColor(value);
  const warnLike = custom !== null && looksLikeWarning(custom);
  const hint = custom
    ? `Your colour ${custom.toUpperCase()}${warnLike ? ' · reds and oranges look like warnings' : ''}`
    : `${ACCENT_PRESETS[value as AccentPreset]?.name ?? 'Sky'} · or pick any colour with the last circle`;
  return (
    <Row label="Accent" hint={hint}>
      <div className="flex shrink-0 items-center gap-1.5">
        {ACCENT_PRESET_IDS.map((id) => (
          <button
            key={id}
            aria-label={ACCENT_PRESETS[id].name}
            aria-pressed={value === id}
            onClick={() => onChange(id)}
            className={`size-[22px] rounded-full ${value === id ? 'ring-2 ring-text ring-offset-2 ring-offset-surface' : ''}`}
            style={{ background: ACCENT_PRESETS[id].color }}
          />
        ))}
        <label
          aria-label="Pick your own colour"
          className={`relative size-[22px] cursor-pointer overflow-hidden rounded-full ${custom ? 'ring-2 ring-text ring-offset-2 ring-offset-surface' : ''}`}
          style={{
            background: custom ? shown : 'conic-gradient(#ff453a, #ffd60a, #30d158, #5ac8fa, #7d7aff, #bf5af2, #ff375f, #ff453a)',
          }}
        >
          <input
            type="color"
            value={custom ?? shown}
            onChange={(e) => isHexColor(e.target.value) && onChange(e.target.value.toLowerCase() as Accent)}
            className="absolute inset-0 size-full cursor-pointer opacity-0"
          />
        </label>
      </div>
    </Row>
  );
}

function Choice<T extends string | number>({
  label,
  hint,
  value,
  options,
  onChange,
}: {
  label: string;
  hint?: string;
  value: T;
  options: [T, string][];
  onChange: (v: T) => void;
}) {
  return (
    <Row label={label} {...(hint !== undefined && { hint })}>
      <div className="flex shrink-0 rounded-[8px] bg-white/[0.05] p-0.5">
        {options.map(([v, text]) => (
          <button
            key={String(v)}
            onClick={() => onChange(v)}
            className={`whitespace-nowrap rounded-[6px] px-1.5 py-1 text-[11px] ${v === value ? 'bg-sky font-medium text-on-sky' : 'text-muted active:text-text'}`}
          >
            {text}
          </button>
        ))}
      </div>
    </Row>
  );
}

function Toggle({ label, hint, value, onChange }: { label: string; hint?: string; value: boolean; onChange: (v: boolean) => void }) {
  return (
    <Row label={label} {...(hint !== undefined && { hint })}>
      <button
        role="switch"
        aria-checked={value}
        aria-label={label}
        onClick={() => onChange(!value)}
        className={`relative h-6 w-10 shrink-0 rounded-full transition-colors ${value ? 'bg-sky' : 'bg-[#2a2b2f]'}`}
      >
        <span className={`absolute top-0.5 size-5 rounded-full bg-white transition-all ${value ? 'left-[18px]' : 'left-0.5'}`} />
      </button>
    </Row>
  );
}
