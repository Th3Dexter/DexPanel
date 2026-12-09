import { memo, useEffect, useRef, useState, type CSSProperties, type PointerEvent as ReactPointerEvent } from 'react';
import { createPortal } from 'react-dom';
import { Maximize2, Plus, X } from 'lucide-react';
import { configStore } from '../../config/dashboardConfig';
import { useConfig } from '../../config/useConfig';
import { setEditing, useEditing } from '../../lib/editMode';
import {
  addable,
  COLS,
  DEFAULT_LAYOUT,
  freeSlots,
  moveTile,
  nextSize,
  readingOrder,
  ROWS,
  SIZE_LABEL,
  SIZE_SLOTS,
  WIDGETS,
  type LayoutItem,
  type TileSize,
  type WidgetId,
} from '../../lib/overviewLayout';
import { portalRoot, uiScale } from '../../lib/uiScale';
import { shallowEqual, useHistoryVersion, useTelemetrySelector } from '../../telemetry/connection';
import { selectOverview, Widget, WIDGET_ICONS } from '../overview/widgets';

const HOLD_MS = 600;

type Save = (layout: LayoutItem[]) => void;

/** Page 1 — the built-in tiles (fixed; make your own pages in Settings → Pages). */
export const OverviewScene = memo(function OverviewScene({ active }: { active: boolean }) {
  return <GridPage active={active} layout={DEFAULT_LAYOUT} />;
});

/** A page the user made: same grid, editable by holding it. */
export const CustomPageScene = memo(function CustomPageScene({ active, pageId }: { active: boolean; pageId: string }) {
  const pages = useConfig().customPages;
  const page = pages.find((p) => p.id === pageId);
  const save: Save = (layout) => configStore().update({ customPages: pages.map((p) => (p.id === pageId ? { ...p, layout } : p)) });
  return <GridPage active={active} layout={page?.layout ?? []} save={save} />;
});

/**
 * Tiles on a fixed, invisible 8 × 4 grid (4 × 2 slots). With `save`, holding the page edits it:
 * drag tiles, change their size, remove them or add new ones in empty slots.
 */
function GridPage({ active, layout, save }: { active: boolean; layout: LayoutItem[]; save?: Save }) {
  const v = useTelemetrySelector(selectOverview, shallowEqual);
  useHistoryVersion(active);
  const editing = useEditing() && active && save !== undefined;
  const grid = useRef<HTMLDivElement>(null);
  const hold = useRef<{ timer: ReturnType<typeof setTimeout>; x: number; y: number } | null>(null);
  const [picker, setPicker] = useState<{ x: number; y: number } | null>(null);

  // Leaving the page (or the app) ends editing.
  useEffect(() => {
    if (!active) setEditing(false);
  }, [active]);

  const startHold = (e: ReactPointerEvent) => {
    if (!save || editing || !window.matchMedia('(orientation: landscape)').matches) return;
    const timer = setTimeout(() => {
      hold.current = null;
      setEditing(true);
    }, HOLD_MS);
    hold.current = { timer, x: e.clientX, y: e.clientY };
  };
  const moveHold = (e: ReactPointerEvent) => {
    if (hold.current && Math.hypot(e.clientX - hold.current.x, e.clientY - hold.current.y) > 10) cancelHold();
  };
  const cancelHold = () => {
    if (hold.current) clearTimeout(hold.current.timer);
    hold.current = null;
  };

  const items = editing ? layout : readingOrder(layout);

  return (
    <div className="relative landscape:h-full">
      <div
        ref={grid}
        onPointerDown={startHold}
        onPointerMove={moveHold}
        onPointerUp={cancelHold}
        onPointerCancel={cancelHold}
        onContextMenu={(e) => e.preventDefault()}
        className="grid select-none grid-flow-row-dense auto-rows-[172px] grid-cols-2 gap-2.5 landscape:h-full landscape:min-h-0 landscape:grid-cols-4 landscape:grid-rows-2 landscape:auto-rows-auto"
      >
        {items.map((item) => (
          <TileSlot key={item.id} item={item} editing={editing} layout={layout} grid={grid} save={save}>
            <Widget id={item.id} size={item.size} v={v} />
          </TileSlot>
        ))}
        {editing &&
          freeSlots(layout).map((s) => (
            <button
              key={`free-${s.x}-${s.y}`}
              aria-label="Add a tile here"
              onClick={() => setPicker(s)}
              style={{ gridColumn: `${s.x + 1} / span 1`, gridRow: `${s.y + 1} / span 1` }}
              className="flex items-center justify-center rounded-[18px] border-2 border-dashed border-white/15 text-muted active:bg-white/5"
            >
              <Plus className="size-7" strokeWidth={1.75} />
            </button>
          ))}
        {layout.length === 0 && !editing && (
          <p className="col-span-full row-span-full self-center text-center text-[13px] text-faint">Empty page. Hold here to add tiles.</p>
        )}
      </div>

      {editing && save && <EditBar onClear={() => save([])} />}
      {picker && save && <AddSheet layout={layout} slot={picker} save={save} onClose={() => setPicker(null)} />}
    </div>
  );
}

/** One tile in the grid; in edit mode it can be dragged, resized and removed. */
function TileSlot({
  item,
  editing,
  layout,
  grid,
  save,
  children,
}: {
  item: LayoutItem;
  editing: boolean;
  layout: LayoutItem[];
  grid: React.RefObject<HTMLDivElement | null>;
  save: Save | undefined;
  children: React.ReactNode;
}) {
  const { w, h } = SIZE_SLOTS[item.size];
  const [drag, setDrag] = useState<{ startX: number; startY: number; dx: number; dy: number } | null>(null);
  const next = nextSize(layout, item);

  const style = {
    '--c': `${item.x + 1} / span ${w}`,
    '--r': `${item.y + 1} / span ${h}`,
    '--pc': `span ${w}`,
    '--pr': `span ${h}`,
    ...(drag && { transform: `translate(${drag.dx / uiScale()}px, ${drag.dy / uiScale()}px) scale(1.03)`, zIndex: 20 }),
  } as CSSProperties;

  const onDown = (e: ReactPointerEvent) => {
    if (!editing || (e.target as HTMLElement).closest('button')) return;
    e.currentTarget.setPointerCapture(e.pointerId);
    setDrag({ startX: e.clientX, startY: e.clientY, dx: 0, dy: 0 });
  };
  const onMove = (e: ReactPointerEvent) => drag && setDrag({ ...drag, dx: e.clientX - drag.startX, dy: e.clientY - drag.startY });
  const onUp = () => {
    if (!drag || !grid.current) return setDrag(null);
    const r = grid.current.getBoundingClientRect();
    const slotW = r.width / COLS;
    const slotH = r.height / ROWS;
    const x = Math.round(item.x + drag.dx / slotW);
    const y = Math.round(item.y + drag.dy / slotH);
    setDrag(null);
    if (x === item.x && y === item.y) return;
    const moved = moveTile(layout, item.id, x, y);
    if (moved) save?.(moved);
  };

  return (
    <div
      style={style}
      className={`relative flex min-h-0 min-w-0 landscape:[grid-column:var(--c)] landscape:[grid-row:var(--r)] portrait:[grid-column:var(--pc)] portrait:[grid-row:var(--pr)] ${
        drag ? '' : 'transition-transform duration-150'
      }`}
      onPointerDown={onDown}
      onPointerMove={onMove}
      onPointerUp={onUp}
      onPointerCancel={() => setDrag(null)}
    >
      <div className={`flex min-h-0 min-w-0 flex-1 ${editing ? 'pointer-events-none opacity-80' : ''}`}>
        <div className="flex min-h-0 min-w-0 flex-1 [&>*]:flex-1">{children}</div>
      </div>
      {editing && (
        <div className="absolute inset-0 touch-none rounded-[18px] ring-2 ring-sky/60">
          <button
            aria-label={`Remove ${WIDGETS[item.id].title}`}
            onClick={() => save?.(layout.filter((i) => i.id !== item.id))}
            className="absolute -top-2 -left-2 flex size-7 items-center justify-center rounded-full bg-[#3a3b40] text-text shadow-lg active:bg-crit"
          >
            <X className="size-4" strokeWidth={2.5} />
          </button>
          <button
            aria-label={`Resize ${WIDGETS[item.id].title}`}
            disabled={next === item.size}
            onClick={() => save?.(layout.map((i) => (i.id === item.id ? { ...i, size: next } : i)))}
            className="absolute right-2 bottom-2 flex items-center gap-1.5 rounded-full bg-sky px-2.5 py-1 text-[12px] font-semibold text-on-sky shadow-lg disabled:bg-[#3a3b40] disabled:text-muted"
          >
            <Maximize2 className="size-3.5" strokeWidth={2.5} />
            {SIZE_LABEL[item.size]}
          </button>
        </div>
      )}
    </div>
  );
}

function EditBar({ onClear }: { onClear: () => void }) {
  return createPortal(
    <div className="fixed inset-x-0 bottom-[max(env(safe-area-inset-bottom),2px)] z-40 flex justify-center px-4">
      <div className="flex items-center gap-2 rounded-full border border-white/10 bg-[#1c1d20]/95 py-1 pr-1 pl-4 shadow-[0_8px_30px_rgba(0,0,0,0.6)] backdrop-blur">
        <span className="text-[12px] text-muted">Drag to move · ⤢ size · ✕ remove</span>
        <button onClick={onClear} className="rounded-full px-3 py-1.5 text-[12px] text-muted active:bg-white/10">
          Clear
        </button>
        <button
          onClick={() => setEditing(false)}
          className="rounded-full bg-sky px-4 py-1.5 text-[12px] font-semibold text-on-sky active:opacity-80"
        >
          Done
        </button>
      </div>
    </div>,
    portalRoot(),
  );
}

/** Pick a widget (and its size) for an empty slot. */
function AddSheet({
  layout,
  slot,
  save,
  onClose,
}: {
  layout: LayoutItem[];
  slot: { x: number; y: number };
  save: Save;
  onClose: () => void;
}) {
  const options = addable(layout, slot.x, slot.y);
  const add = (id: WidgetId, size: TileSize) => {
    save([...layout, { id, x: slot.x, y: slot.y, size }]);
    onClose();
  };
  return createPortal(
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/70 p-6" onClick={onClose} role="presentation">
      <div
        role="dialog"
        aria-label="Add a tile"
        onClick={(e) => e.stopPropagation()}
        className="tile max-h-full w-full max-w-[520px] overflow-y-auto p-4"
      >
        <h2 className="mb-3 text-[16px] font-semibold">Add a tile</h2>
        {options.length === 0 ? (
          <p className="text-[13px] text-faint">Every tile is already on the Overview.</p>
        ) : (
          <ul className="grid grid-cols-2 gap-2">
            {options.map((o) => {
              const Icon = WIDGET_ICONS[o.id];
              return (
                <li key={o.id} className="flex items-center gap-2.5 rounded-[14px] bg-white/[0.045] p-2.5 ring-1 ring-white/[0.05]">
                  <span className="flex size-9 shrink-0 items-center justify-center rounded-[10px] bg-sky/12 text-sky">
                    <Icon className="size-[18px]" strokeWidth={1.9} />
                  </span>
                  <span className="min-w-0 flex-1 truncate text-[13.5px]">{WIDGETS[o.id].title}</span>
                  <span className="flex shrink-0 gap-1">
                    {o.sizes.map((s) => (
                      <button
                        key={s}
                        onClick={() => add(o.id, s)}
                        className="rounded-full bg-sky px-2 py-1 text-[11px] font-semibold text-on-sky active:opacity-80"
                      >
                        {SIZE_LABEL[s]}
                      </button>
                    ))}
                  </span>
                </li>
              );
            })}
          </ul>
        )}
      </div>
    </div>,
    portalRoot(),
  );
}
