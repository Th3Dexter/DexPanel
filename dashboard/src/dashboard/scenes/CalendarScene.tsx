import { memo, useEffect, useMemo, useState } from 'react';
import { Bell, BellOff, X, CalendarClock, CalendarDays, CalendarPlus, ChevronLeft, ChevronRight, MapPin } from 'lucide-react';
import { Tile, TileHead } from '../../ui/Tile';
import type { CalendarEvent, PcNotification } from '../../telemetry/protocol';
import { mediaStore, useAuthedImage, useMediaState } from '../../media/mediaStore';
import { HelperMissing } from './MediaScene';

/**
 * Page — Calendar: the month (top left, tap a day), that day's events in order (below), and the
 * PC's notifications (right, newest large on top). Events come from the iCal links set in the
 * DexPanel app; notifications are the ones Windows showed.
 */

const DAY_MS = 86_400_000;
const LOCALE = 'en-GB'; // English text, Monday-first weeks, 24-hour times

const startOfDay = (d: Date) => new Date(d.getFullYear(), d.getMonth(), d.getDate());
const addDays = (d: Date, n: number) => new Date(d.getFullYear(), d.getMonth(), d.getDate() + n);
const sameDay = (a: Date, b: Date) => a.getFullYear() === b.getFullYear() && a.getMonth() === b.getMonth() && a.getDate() === b.getDate();
const dayKey = (d: Date) => `${d.getFullYear()}-${d.getMonth()}-${d.getDate()}`;
const time = (ms: number) => new Date(ms).toLocaleTimeString(LOCALE, { hour: '2-digit', minute: '2-digit' });

/** The weeks (Monday first) that hold the month's days: 4–6 rows of 7. */
export function monthGrid(year: number, month: number): Date[] {
  const first = new Date(year, month, 1);
  const lead = (first.getDay() + 6) % 7; // days before the 1st, Monday-based
  const daysInMonth = new Date(year, month + 1, 0).getDate();
  const weeks = Math.ceil((lead + daysInMonth) / 7);
  const start = addDays(first, -lead);
  return Array.from({ length: weeks * 7 }, (_, i) => addDays(start, i));
}

/** Events that touch the given day, all-day first, then by start. */
export function eventsOn(events: readonly CalendarEvent[], day: Date): CalendarEvent[] {
  const from = startOfDay(day).getTime();
  const to = addDays(day, 1).getTime();
  return events
    .filter((e) => e.start < to && (e.end > from || (e.end === e.start && e.start >= from)))
    .sort((a, b) => Number(b.allDay) - Number(a.allDay) || a.start - b.start);
}

/** "now", "5 min", "3 h", "Yesterday", "Mon 3 Dec". */
export function ago(ms: number, now: number): string {
  const s = Math.max(0, (now - ms) / 1000);
  if (s < 60) return 'now';
  if (s < 3600) return `${Math.floor(s / 60)} min`;
  const d = new Date(ms);
  if (sameDay(d, new Date(now))) return `${Math.floor(s / 3600)} h`;
  if (sameDay(d, new Date(now - DAY_MS))) return 'Yesterday';
  return d.toLocaleDateString(LOCALE, { weekday: 'short', day: 'numeric', month: 'short' });
}

function useNow(everyMs: number): number {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    const t = setInterval(() => setNow(Date.now()), everyMs);
    return () => clearInterval(t);
  }, [everyMs]);
  return now;
}

export const CalendarScene = memo(function CalendarScene() {
  const { helper, calendar, notifications } = useMediaState();
  const now = useNow(30_000);
  if (helper === false) return <HelperMissing />;

  return (
    <div className="grid h-full min-h-0 grid-cols-[300px_minmax(0,1fr)] gap-2.5 portrait:h-auto portrait:grid-cols-1">
      <CalendarColumn events={calendar?.events ?? []} configured={calendar?.configured ?? true} loading={!calendar} now={now} />
      <NotificationColumn items={notifications?.items ?? null} now={now} />
    </div>
  );
});

// ─────────────────────────────────────────── calendar

function CalendarColumn({
  events,
  configured,
  loading,
  now,
}: {
  events: CalendarEvent[];
  configured: boolean;
  loading: boolean;
  now: number;
}) {
  const today = startOfDay(new Date(now));
  const [selected, setSelected] = useState<Date>(today);
  const [shown, setShown] = useState(() => ({ y: today.getFullYear(), m: today.getMonth() }));

  // Follow the calendar into a new day while the page stays open.
  const todayKey = dayKey(today);
  useEffect(() => {
    const t = new Date();
    setSelected(startOfDay(t));
    setShown({ y: t.getFullYear(), m: t.getMonth() });
  }, [todayKey]);

  const days = useMemo(() => monthGrid(shown.y, shown.m), [shown]);
  const busy = useMemo(() => {
    const map = new Map<string, string[]>();
    for (const d of days) {
      const list = eventsOn(events, d);
      if (list.length)
        map.set(
          dayKey(d),
          list.slice(0, 3).map((e) => e.color ?? 'var(--color-muted)'),
        );
    }
    return map;
  }, [days, events]);
  const agenda = useMemo(() => eventsOn(events, selected), [events, selected]);
  const title = new Date(shown.y, shown.m, 1).toLocaleDateString(LOCALE, { month: 'long', year: 'numeric' });
  const step = (n: number) => setShown((s) => ({ y: new Date(s.y, s.m + n, 1).getFullYear(), m: new Date(s.y, s.m + n, 1).getMonth() }));
  const isToday = sameDay(selected, today);

  return (
    <section className="flex min-h-0 flex-col gap-2.5">
      <Tile className="shrink-0 px-3 pt-2.5 pb-1.5">
        <div className="mb-1 flex items-center justify-between">
          <button
            className="flex items-center gap-1.5 text-[14px] font-semibold text-text"
            onClick={() => {
              setSelected(today);
              setShown({ y: today.getFullYear(), m: today.getMonth() });
            }}
          >
            <CalendarDays className="size-[17px] text-sky" strokeWidth={2} />
            {title}
          </button>
          <div className="flex gap-1 text-muted">
            <button
              aria-label="Previous month"
              onClick={() => step(-1)}
              className="flex size-6 items-center justify-center rounded-full active:bg-surface"
            >
              <ChevronLeft className="size-4" strokeWidth={1.75} />
            </button>
            <button
              aria-label="Next month"
              onClick={() => step(1)}
              className="flex size-6 items-center justify-center rounded-full active:bg-surface"
            >
              <ChevronRight className="size-4" strokeWidth={1.75} />
            </button>
          </div>
        </div>
        <div className="grid grid-cols-7 text-center">
          {['M', 'T', 'W', 'T', 'F', 'S', 'S'].map((d, i) => (
            <span key={i} className="pb-0.5 text-[9px] uppercase tracking-[0.08em] text-faint">
              {d}
            </span>
          ))}
          {days.map((d) => {
            const inMonth = d.getMonth() === shown.m;
            const isT = sameDay(d, today);
            const isSel = sameDay(d, selected);
            const dots = busy.get(dayKey(d));
            return (
              <button
                key={dayKey(d)}
                onClick={() => setSelected(d)}
                className="flex h-[20px] flex-col items-center justify-start"
                aria-label={d.toDateString()}
              >
                <span
                  className={`flex size-[16px] items-center justify-center rounded-full text-[10.5px] tabular-nums leading-none ${
                    isT
                      ? 'bg-sky font-semibold text-on-sky'
                      : isSel
                        ? 'ring-1 ring-sky/70 text-text'
                        : inMonth
                          ? 'text-text'
                          : 'text-faint/60'
                  }`}
                >
                  {d.getDate()}
                </span>
                <span className="mt-[1px] flex h-[3px] gap-[2px]">
                  {dots?.map((c, i) => (
                    <span key={i} className="size-[3px] rounded-full" style={{ background: c, opacity: inMonth ? 1 : 0.4 }} />
                  ))}
                </span>
              </button>
            );
          })}
        </div>
      </Tile>

      <Tile className="flex-1 px-3 pt-2.5 pb-0 portrait:h-[200px] portrait:flex-none">
        <TileHead
          icon={CalendarClock}
          label={isToday ? 'Today' : selected.toLocaleDateString(LOCALE, { weekday: 'long' })}
          right={<span className="text-[11px] text-faint">{selected.toLocaleDateString(LOCALE, { day: 'numeric', month: 'long' })}</span>}
          className="mb-1.5"
        />
        <div className="min-h-0 flex-1 overflow-y-auto [mask-image:linear-gradient(to_bottom,black_85%,transparent)]">
          {!configured ? (
            <Hint icon={CalendarPlus} text="Add a calendar in the DexPanel app on the PC (Calendar)." />
          ) : loading ? null : agenda.length === 0 ? (
            <p className="pt-1 text-[12px] text-faint">Nothing planned</p>
          ) : (
            <ul className="flex flex-col gap-1.5 pb-4">
              {agenda.map((e) => (
                <EventRow key={e.id} e={e} now={now} />
              ))}
            </ul>
          )}
        </div>
      </Tile>
    </section>
  );
}

function EventRow({ e, now }: { e: CalendarEvent; now: number }) {
  const past = !e.allDay && e.end <= now;
  const live = !e.allDay && e.start <= now && now < e.end;
  return (
    <li className={`flex gap-2.5 ${past ? 'opacity-45' : ''}`}>
      <span className="w-[38px] shrink-0 pt-[1px] text-right text-[11px] tabular-nums text-muted">
        {e.allDay ? 'All day' : time(e.start)}
      </span>
      <span className="w-[3px] shrink-0 self-stretch rounded-full" style={{ background: e.color ?? 'var(--color-muted)' }} />
      <span className="min-w-0 flex-1">
        <span className="flex items-center gap-1.5">
          <span className="truncate text-[13px] leading-snug text-text">{e.title}</span>
          {live && <span className="shrink-0 rounded-full bg-ok/15 px-1.5 text-[9px] uppercase tracking-[0.08em] text-ok">Now</span>}
        </span>
        <span className="flex items-center gap-1 truncate text-[11px] leading-snug text-faint">
          {!e.allDay && `${time(e.start)}–${time(e.end)}`}
          {e.location && (
            <>
              {!e.allDay && <span> · </span>}
              <MapPin className="size-3 shrink-0" strokeWidth={1.75} />
              <span className="truncate">{e.location}</span>
            </>
          )}
          {e.allDay && !e.location && e.calendar}
        </span>
      </span>
    </li>
  );
}

// ─────────────────────────────────────────── notifications

/** Brand colours for the senders people see most (letter avatar when there's no picture). */
const BRANDS: Record<string, string> = {
  discord: '#5865F2',
  youtube: '#FF0033',
  twitch: '#9146FF',
  kick: '#53FC18',
  spotify: '#1DB954',
  steam: '#66C0F4',
  x: '#E7E9EA',
  reddit: '#FF4500',
  whatsapp: '#25D366',
  telegram: '#2AABEE',
  teams: '#6264A7',
  outlook: '#0A64D6',
  gmail: '#EA4335',
  github: '#F0F6FC',
  chrome: '#1A73E8',
  edge: '#0C8CE9',
  firefox: '#FF7139',
};

const senderOf = (n: PcNotification) => n.source ?? n.app;
const brandOf = (n: PcNotification) => BRANDS[senderOf(n).toLowerCase()] ?? BRANDS[n.app.toLowerCase()] ?? '#8E8E93';

function NotificationColumn({ items, now }: { items: PcNotification[] | null; now: number }) {
  const [first, ...rest] = items ?? [];
  return (
    <Tile className="pb-0">
      <TileHead
        icon={Bell}
        label="Notifications"
        right={
          items &&
          items.length > 0 && (
            <span className="flex items-center gap-2">
              <span className="text-[11px] text-faint tabular-nums">{items.length}</span>
              <button
                onClick={() => mediaStore.clearNotifications()}
                className="rounded-full bg-white/[0.06] px-2.5 py-1 text-[11px] font-medium text-muted active:bg-white/15"
              >
                Clear all
              </button>
            </span>
          )
        }
        className="mb-2"
      />
      {!items ? null : !first ? (
        <Hint icon={BellOff} text="Notifications that Windows shows (Discord, YouTube, Twitch, …) appear here." />
      ) : (
        <>
          <LatestCard n={first} now={now} />
          <ul className="mt-2 min-h-0 flex-1 overflow-y-auto [mask-image:linear-gradient(to_bottom,black_85%,transparent)]">
            {rest.map((n) => (
              <NotificationRow key={n.id} n={n} now={now} />
            ))}
          </ul>
        </>
      )}
    </Tile>
  );
}

function Avatar({ n, size }: { n: PcNotification; size: number }) {
  const image = useAuthedImage(n.hasImage ? `/api/media/icon/notif-${n.id}` : null);
  const color = brandOf(n);
  if (image)
    return <img src={image} alt="" className="shrink-0 rounded-full bg-[#1c1c1e] object-cover" style={{ width: size, height: size }} />;
  return (
    <span
      className="flex shrink-0 items-center justify-center rounded-full font-medium"
      style={{ width: size, height: size, background: `color-mix(in srgb, ${color} 22%, #111)`, color, fontSize: size * 0.42 }}
    >
      {senderOf(n).slice(0, 1).toUpperCase()}
    </span>
  );
}

function LatestCard({ n, now }: { n: PcNotification; now: number }) {
  return (
    <article className="shrink-0 rounded-[14px] bg-white/[0.045] p-3 ring-1 ring-white/[0.05]">
      <div className="flex items-center gap-2.5">
        <Avatar n={n} size={36} />
        <div className="min-w-0 flex-1">
          <div className="flex items-baseline gap-2 text-[11px] text-muted">
            <span className="truncate" style={{ color: brandOf(n) }}>
              {senderOf(n)}
            </span>
            {n.source && <span className="truncate text-faint">{n.app}</span>}
            <span className="ml-auto shrink-0 tabular-nums text-faint">{ago(n.time, now)}</span>
            <Dismiss n={n} />
          </div>
          <p className="truncate text-[16px] font-semibold leading-snug text-text">{n.title}</p>
        </div>
      </div>
      {n.body && <p className="mt-1.5 line-clamp-2 text-[13px] leading-snug text-muted">{n.body}</p>}
    </article>
  );
}

function NotificationRow({ n, now }: { n: PcNotification; now: number }) {
  return (
    <li className="flex items-center gap-2.5 border-b border-border/60 py-2 last:border-b-0">
      <Avatar n={n} size={26} />
      <div className="min-w-0 flex-1">
        <p className="truncate text-[13px] leading-snug text-text">
          <span style={{ color: brandOf(n) }}>{senderOf(n)}</span>
          <span className="text-faint"> · </span>
          {n.title}
        </p>
        {n.body && <p className="truncate text-[11px] leading-snug text-faint">{n.body}</p>}
      </div>
      <span className="flex shrink-0 items-center gap-1 self-start text-[11px] tabular-nums text-faint">
        {ago(n.time, now)}
        <Dismiss n={n} />
      </span>
    </li>
  );
}

/** ✕: removes the notification here (and asks Windows to remove it too). */
function Dismiss({ n }: { n: PcNotification }) {
  return (
    <button
      aria-label={`Dismiss ${n.title}`}
      onClick={() => mediaStore.dismissNotification(n.id)}
      className="-my-1 -mr-1 flex size-6 items-center justify-center rounded-full text-faint active:bg-white/10 active:text-text"
    >
      <X className="size-3.5" strokeWidth={2.25} />
    </button>
  );
}

function Hint({ icon: Icon, text }: { icon: typeof BellOff; text: string }) {
  return (
    <div className="flex items-start gap-2 pt-1 text-[12px] leading-snug text-faint">
      <Icon className="mt-[1px] size-4 shrink-0" strokeWidth={1.5} />
      <span>{text}</span>
    </div>
  );
}
