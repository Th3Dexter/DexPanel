import { lazy, Suspense, useMemo, useState } from 'react';
import { StatusDot } from '../ui/StatusDot';
import { statusPresentation } from '../app/statusPresentation';
import { useConnection } from '../telemetry/connection';
import { useConfig } from '../config/useConfig';
import { orderedPageIds, type CustomPage, type SceneId, type StartScene } from '../config/dashboardConfig';
import { PageDots, PagerTrack, usePager, type Scene } from './Pager';
import { CustomPageScene, OverviewScene } from './scenes/OverviewScene';
import { SystemScene } from './scenes/SystemScene';
import { MediaScene } from './scenes/MediaScene';
import { DeckScene } from './scenes/DeckScene';
import { DevicesScene } from './scenes/DevicesScene';
import { CalendarScene } from './scenes/CalendarScene';
import { PcScene } from './scenes/PcScene';
import { ProcessAlerts } from './ProcessActions';
// Charts (Recharts) load on the first visit to the Performance page, keeping the first paint small.
const PerformanceScene = lazy(() => import('./scenes/PerformanceScene').then((m) => ({ default: m.PerformanceScene })));

/** Pages: Overview → Performance → Media → Deck → Calendar (day, notifications) → Devices (Bluetooth) → System → PC (setup, game tests). */
const ALL_SCENES: Scene[] = [
  { id: 'overview', title: 'Overview', render: (active) => <OverviewScene active={active} /> },
  {
    id: 'performance',
    title: 'Performance',
    render: (active) => (
      <Suspense fallback={null}>
        <PerformanceScene active={active} />
      </Suspense>
    ),
  },
  { id: 'media', title: 'Media', render: (active) => <MediaScene active={active} /> },
  { id: 'deck', title: 'Deck', render: () => <DeckScene /> },
  { id: 'calendar', title: 'Calendar', render: () => <CalendarScene /> },
  { id: 'devices', title: 'Devices', render: () => <DevicesScene /> },
  { id: 'system', title: 'System', render: (active) => <SystemScene active={active} /> },
  { id: 'pc', title: 'PC', render: (active) => <PcScene active={active} /> },
];

let startApplied = false;

/** The pages to show, in the user's order: built-in ones that are switched on, and their own. */
function pageList(order: string[], enabled: Record<SceneId, boolean>, custom: CustomPage[]): Scene[] {
  return order.flatMap((id): Scene[] => {
    const builtIn = ALL_SCENES.find((s) => s.id === id);
    if (builtIn) return id === 'overview' || enabled[id as SceneId] ? [builtIn] : [];
    const page = custom.find((p) => p.id === id);
    return page ? [{ id, title: page.name, render: (active) => <CustomPageScene active={active} pageId={id} /> }] : [];
  });
}

export function Dashboard({ onOpenDetails }: { onOpenDetails: () => void }) {
  const cfg = useConfig();
  const scenes = useMemo(() => pageList(orderedPageIds(cfg), cfg.scenes, cfg.customPages), [cfg]);
  // Re-mount the pager when the page list changes so positions start clean (not on tile edits).
  const key = scenes.map((s) => `${s.id}:${s.title}`).join('|');
  return <DashboardInner key={key} scenes={scenes} startScene={cfg.startScene} onOpenDetails={onOpenDetails} />;
}

function DashboardInner({
  scenes: SCENES,
  startScene,
  onOpenDetails,
}: {
  scenes: Scene[];
  startScene: StartScene;
  onOpenDetails: () => void;
}) {
  // A fixed start page applies when the app opens; afterwards (back from Settings) stay put.
  const [start] = useState(() => {
    if (startApplied || startScene === 'last') return null;
    startApplied = true;
    const i = SCENES.findIndex((s) => s.id === startScene);
    return i >= 0 ? i : null;
  });
  const { ref, index, position, goTo } = usePager(SCENES.length, start);
  const status = useConnection().status;
  const stale = status !== 'connected';
  const titles = useMemo(() => SCENES.map((s) => s.title), [SCENES]);

  return (
    <main className="mx-auto flex h-full max-w-[430px] flex-col landscape:max-w-none landscape:pr-[env(safe-area-inset-right)] landscape:pl-[env(safe-area-inset-left)]">
      {/* Portrait: title bar on top. Landscape: everything lives in the single bottom bar. */}
      <header className="flex items-center justify-between px-4 pt-[max(env(safe-area-inset-top),14px)] pb-3 landscape:hidden">
        <h1 className="label tracking-[0.14em]">{SCENES[index]?.title}</h1>
        <button
          onClick={onOpenDetails}
          className="flex items-center gap-2 py-1 pl-3 text-[12px] text-muted"
          aria-label="Connection details"
        >
          <StatusDot tone={statusPresentation[status].tone} />
          {stale && statusPresentation[status].label}
        </button>
      </header>

      <div className={`flex min-h-0 flex-1 flex-col transition-opacity landscape:pt-3 ${stale ? 'opacity-40' : ''}`}>
        <PagerTrack trackRef={ref} scenes={SCENES} index={index} position={position} />
      </div>

      {/* Bottom bar: scene name left, page dots centred, connection dot right. No divider. */}
      <footer className="grid grid-cols-[1fr_auto_1fr] items-center px-4 pt-2 pb-[max(env(safe-area-inset-bottom),10px)] landscape:pt-1 landscape:pb-[max(env(safe-area-inset-bottom),6px)]">
        <span className="label tracking-[0.14em] portrait:invisible">{SCENES[index]?.title}</span>
        <PageDots count={SCENES.length} index={index} onSelect={goTo} titles={titles} />
        <button
          onClick={onOpenDetails}
          className="flex items-center justify-self-end gap-2 py-1 pl-2 text-[12px] text-muted portrait:invisible"
          aria-label="Connection details"
        >
          {stale && statusPresentation[status].label}
          <StatusDot tone={statusPresentation[status].tone} />
        </button>
      </footer>
      <ProcessAlerts />
    </main>
  );
}
