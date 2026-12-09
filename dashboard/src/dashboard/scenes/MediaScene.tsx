import { memo, useCallback, useEffect, useRef, useState, type PointerEvent as ReactPointerEvent, type ReactNode } from 'react';
import {
  AppWindow,
  Bell,
  DiscAlbum,
  Music2,
  SlidersHorizontal,
  Pause,
  Play,
  Repeat,
  Repeat1,
  Shuffle,
  SkipBack,
  SkipForward,
  Unplug,
  Volume2,
  VolumeX,
} from 'lucide-react';
import { useNow } from '../../app/useNow';
import {
  currentPositionMs,
  formatTime,
  LEVEL_COLUMNS,
  LEVEL_ROWS,
  mediaStore,
  peakToDots,
  useAuthedImage,
  useLevelsSubscription,
  useMediaState,
} from '../../media/mediaStore';
import type { AudioApp, MediaMessage } from '../../telemetry/protocol';
import { Tile, TileHead } from '../../ui/Tile';

const SPOTIFY_GREEN = '#1DB954';

/**
 * Page 3 — Media: now playing (cover, title, seekable timeline, controls) on the left; output
 * volume and every app with sound on the right, each with a slider and a small dot meter that
 * shows how loud it is playing right now (newest column on the right).
 */
export const MediaScene = memo(function MediaScene({ active }: { active: boolean }) {
  const { helper } = useMediaState();
  useLevelsSubscription(active);

  if (helper === false) return <HelperMissing />;
  return (
    <div className="flex flex-col gap-2.5 landscape:grid landscape:h-full landscape:min-h-0 landscape:grid-cols-[1.12fr_1fr]">
      <NowPlaying active={active} />
      <Mixer />
    </div>
  );
});

export function HelperMissing() {
  return (
    <div className="flex h-full flex-col items-center justify-center gap-3 px-6 text-center">
      <Unplug className="size-6 text-faint" strokeWidth={1.5} />
      <p className="text-[15px]">The DexPanel app isn't running on the PC</p>
      <p className="max-w-[420px] text-[12px] leading-relaxed text-muted">
        Music, volumes, buttons and devices come from the DexPanel app, which runs under your Windows account. It starts when you sign in;
        to start it now, open DexPanel from the Start menu.
      </p>
    </div>
  );
}

// ─────────────────────────────────────────────────────────── now playing

function NowPlaying({ active }: { active: boolean }) {
  const { media, mediaAt } = useMediaState();
  const art = useAuthedImage(media?.artId ? `/api/media/art/${media.artId}` : null);
  const accent = media?.source === 'spotify' ? SPOTIFY_GREEN : 'var(--color-text)';

  if (!media?.available) {
    return (
      <Tile>
        <TileHead icon={Music2} label="Now playing" />
        <div className="flex flex-1 items-center gap-5">
          <Cover url={null} />
          <div>
            <p className="text-[17px] text-muted">Nothing playing</p>
            <p className="mt-1 text-[12px] text-faint">Start music on the PC: Spotify, a browser or any player.</p>
          </div>
        </div>
      </Tile>
    );
  }

  return (
    <Tile className="justify-between gap-2.5">
      <TileHead
        icon={Music2}
        label="Now playing"
        right={
          <span className="flex items-center gap-1.5 text-[11.5px] text-muted">
            {media.source === 'spotify' && <span className="size-2 rounded-full" style={{ background: SPOTIFY_GREEN }} />}
            {media.sourceName ?? 'Media'}
          </span>
        }
      />
      <div className="flex min-w-0 items-center gap-4">
        <Cover url={art} />
        <div className="flex min-w-0 flex-col justify-center py-0.5">
          <div className="min-w-0">
            <p className="line-clamp-2 text-[21px] font-bold leading-tight">{media.title ?? 'Unknown title'}</p>
            {media.artist && <p className="mt-1 truncate text-[14px] text-muted">{media.artist}</p>}
            {media.album && <p className="mt-0.5 truncate text-[12px] text-faint">{media.album}</p>}
          </div>
        </div>
      </div>

      <Timeline media={media} receivedAt={mediaAt} accent={accent} active={active} />
      <Controls media={media} />
    </Tile>
  );
}

function Cover({ url }: { url: string | null }) {
  return (
    <div className="relative size-[112px] shrink-0 overflow-hidden rounded-[12px] bg-[#1f2023] shadow-[0_6px_20px_rgba(0,0,0,0.45)]">
      {url ? (
        <img src={url} alt="" className="size-full object-cover" draggable={false} />
      ) : (
        <div className="flex size-full items-center justify-center">
          <DiscAlbum className="size-8 text-faint" strokeWidth={1.25} />
        </div>
      )}
    </div>
  );
}

function Timeline({ media, receivedAt, accent, active }: { media: MediaMessage; receivedAt: number; accent: string; active: boolean }) {
  // Tick 4×/s while playing and visible: smooth enough for a 1 s clock and a thin bar.
  const now = useNow(active && media.status === 'playing' ? 250 : 60_000);
  const [drag, setDrag] = useState<number | null>(null);
  const bar = useRef<HTMLDivElement>(null);

  const duration = media.durationMs;
  const position = drag ?? currentPositionMs(media, receivedAt, now);
  const ratio = duration && position !== null ? Math.max(0, Math.min(1, position / duration)) : 0;

  const at = (e: ReactPointerEvent) => {
    const r = bar.current!.getBoundingClientRect();
    return Math.max(0, Math.min(1, (e.clientX - r.left) / r.width)) * (duration ?? 0);
  };

  return (
    <div>
      <div
        ref={bar}
        className={`relative h-5 touch-none ${media.canSeek ? 'cursor-pointer' : ''}`}
        onPointerDown={(e) => {
          if (!media.canSeek || !duration) return;
          e.currentTarget.setPointerCapture(e.pointerId);
          setDrag(at(e));
        }}
        onPointerMove={(e) => drag !== null && setDrag(at(e))}
        onPointerUp={(e) => {
          if (drag === null) return;
          mediaStore.command({ action: 'seek', positionMs: Math.round(at(e)) });
          setDrag(null);
        }}
        onPointerCancel={() => setDrag(null)}
        role="slider"
        aria-label="Playback position"
        aria-valuemin={0}
        aria-valuemax={duration ?? 0}
        aria-valuenow={position ?? 0}
      >
        <div className="absolute inset-x-0 top-1/2 h-[3px] -translate-y-1/2 rounded-full bg-border" />
        <div
          className="absolute left-0 top-1/2 h-[3px] -translate-y-1/2 rounded-full"
          style={{ width: `${ratio * 100}%`, background: accent }}
        />
        {media.canSeek && (
          <div
            className={`absolute top-1/2 -translate-x-1/2 -translate-y-1/2 rounded-full bg-text transition-[width,height] ${drag !== null ? 'size-4' : 'size-3'}`}
            style={{ left: `${ratio * 100}%` }}
          />
        )}
      </div>
      <div className="flex justify-between text-[11px] tabular-nums text-faint">
        <span className={drag !== null ? 'text-text' : ''}>{formatTime(position)}</span>
        <span>{formatTime(duration)}</span>
      </div>
    </div>
  );
}

function Controls({ media }: { media: MediaMessage }) {
  const playing = media.status === 'playing';
  const nextRepeat = media.repeat === 'none' ? 'list' : media.repeat === 'list' ? 'track' : 'none';
  return (
    <div className="flex items-center justify-between px-1">
      <IconButton
        label="Shuffle"
        disabled={!media.canShuffle}
        on={media.shuffle === true}
        onClick={() => mediaStore.command({ action: 'shuffle', shuffle: !media.shuffle })}
      >
        <Shuffle className="size-[18px]" strokeWidth={1.75} />
      </IconButton>
      <div className="flex items-center gap-7">
        <IconButton label="Previous" disabled={!media.canPrevious} onClick={() => mediaStore.command({ action: 'previous' })}>
          <SkipBack className="size-[22px] fill-current" strokeWidth={1.5} />
        </IconButton>
        <button
          aria-label={playing ? 'Pause' : 'Play'}
          disabled={!media.canPlayPause}
          onClick={() => mediaStore.command({ action: 'playPause' })}
          className="flex size-[50px] items-center justify-center rounded-full bg-text text-bg transition-transform active:scale-95 disabled:opacity-30"
        >
          {playing ? (
            <Pause className="size-[22px] fill-current" strokeWidth={1.5} />
          ) : (
            <Play className="ml-0.5 size-[22px] fill-current" strokeWidth={1.5} />
          )}
        </button>
        <IconButton label="Next" disabled={!media.canNext} onClick={() => mediaStore.command({ action: 'next' })}>
          <SkipForward className="size-[22px] fill-current" strokeWidth={1.5} />
        </IconButton>
      </div>
      <IconButton
        label="Repeat"
        disabled={!media.canRepeat}
        on={media.repeat === 'list' || media.repeat === 'track'}
        onClick={() => mediaStore.command({ action: 'repeat', repeat: nextRepeat })}
      >
        {media.repeat === 'track' ? (
          <Repeat1 className="size-[18px]" strokeWidth={1.75} />
        ) : (
          <Repeat className="size-[18px]" strokeWidth={1.75} />
        )}
      </IconButton>
    </div>
  );
}

function IconButton({
  label,
  disabled,
  on,
  onClick,
  children,
}: {
  label: string;
  disabled: boolean;
  on?: boolean;
  onClick: () => void;
  children: ReactNode;
}) {
  return (
    <button
      aria-label={label}
      aria-pressed={on}
      disabled={disabled}
      onClick={onClick}
      className={`relative flex size-10 items-center justify-center rounded-full transition-colors active:bg-surface disabled:opacity-20 ${on ? 'text-text' : 'text-muted'}`}
    >
      {children}
      {on && <span className="absolute bottom-0.5 size-1 rounded-full" style={{ background: SPOTIFY_GREEN }} />}
    </button>
  );
}

// ─────────────────────────────────────────────────────────── mixer

/** With the output row, this many apps fit the landscape page without scrolling. */
const MAX_APP_ROWS = 3;

function Mixer() {
  const { audio } = useMediaState();
  if (!audio)
    return (
      <Tile>
        <TileHead icon={SlidersHorizontal} label="Volume" />
        <p className="m-auto text-[12px] text-faint">Reading volumes…</p>
      </Tile>
    );
  return (
    // Fixed panel (no scrolling or rubber-banding): the output plus the apps that fit, active ones
    // first (the companion already sorts them that way). Sliders still work as usual.
    <Tile className="overflow-hidden overscroll-none py-3">
      <TileHead icon={SlidersHorizontal} label="Volume" className="mb-1" />
      <div className="flex flex-1 flex-col justify-around gap-1">
        {audio.master && (
          <MixerRow
            id="master"
            name={audio.master.name}
            volume={audio.master.volume}
            muted={audio.master.muted}
            icon={<Volume2 className="size-[18px] text-text" strokeWidth={1.75} />}
          />
        )}
        {audio.apps.slice(0, MAX_APP_ROWS).map((a) => (
          <MixerRow key={a.id} id={a.id} name={a.name} volume={a.volume} muted={a.muted} icon={<AppIcon app={a} />} dim={!a.active} />
        ))}
      </div>
    </Tile>
  );
}

function AppIcon({ app }: { app: AudioApp }) {
  const url = useAuthedImage(app.hasIcon ? `/api/media/icon/${app.id}` : null);
  if (url) return <img src={url} alt="" className="size-[18px]" draggable={false} />;
  return app.id === 'system' ? (
    <Bell className="size-[18px] text-muted" strokeWidth={1.75} />
  ) : (
    <AppWindow className="size-[18px] text-muted" strokeWidth={1.75} />
  );
}

const SEND_EVERY_MS = 80;
const HOLD_LOCAL_MS = 1500;

const MixerRow = memo(function MixerRow({
  id,
  name,
  volume,
  muted,
  icon,
  dim = false,
}: {
  id: string;
  name: string;
  volume: number;
  muted: boolean;
  icon: ReactNode;
  dim?: boolean;
}) {
  // While dragging (and shortly after) the local value wins over echoes from the PC.
  const [local, setLocal] = useState<{ v: number; until: number } | null>(null);
  const lastSent = useRef(0);
  const track = useRef<HTMLDivElement>(null);
  const dragging = useRef(false);
  const shown = local && (dragging.current || Date.now() < local.until) ? local.v : volume;

  useEffect(() => {
    if (!local || dragging.current) return;
    const t = setTimeout(() => setLocal(null), Math.max(0, local.until - Date.now()));
    return () => clearTimeout(t);
  }, [local]);

  const valueAt = useCallback((e: ReactPointerEvent) => {
    const r = track.current!.getBoundingClientRect();
    return Math.round(Math.max(0, Math.min(1, (e.clientX - r.left) / r.width)) * 100);
  }, []);

  const update = (v: number, final: boolean) => {
    setLocal({ v, until: Date.now() + HOLD_LOCAL_MS });
    const now = Date.now();
    if (final || now - lastSent.current >= SEND_EVERY_MS) {
      lastSent.current = now;
      mediaStore.setVolume(id, v);
    }
  };

  return (
    <div className={`grid grid-cols-[26px_1fr] items-start gap-x-2.5 transition-opacity ${dim && !muted ? 'opacity-70' : ''}`}>
      <button
        aria-label={muted ? `Unmute ${name}` : `Mute ${name}`}
        onClick={() => mediaStore.setMuted(id, !muted)}
        className="relative mt-[1px] flex size-[26px] items-center justify-center rounded-md active:bg-surface"
      >
        <span className={muted ? 'opacity-30' : ''}>{icon}</span>
        {muted && <VolumeX className="absolute -bottom-0.5 -right-0.5 size-3 text-crit" strokeWidth={2.25} />}
      </button>
      <div className="min-w-0">
        <div className="flex items-baseline justify-between gap-2 text-[11px]">
          <span className="truncate text-[12px] text-text/85">{name}</span>
          <span className={`shrink-0 text-[12px] font-semibold tabular-nums ${muted ? 'text-crit' : 'text-text'}`}>
            {muted ? 'Muted' : `${shown} %`}
          </span>
        </div>
        <div
          ref={track}
          className="relative h-[14px] touch-none"
          role="slider"
          aria-label={`${name} volume`}
          aria-valuemin={0}
          aria-valuemax={100}
          aria-valuenow={shown}
          onPointerDown={(e) => {
            e.currentTarget.setPointerCapture(e.pointerId);
            dragging.current = true;
            update(valueAt(e), false);
          }}
          onPointerMove={(e) => dragging.current && update(valueAt(e), false)}
          onPointerUp={(e) => {
            if (!dragging.current) return;
            dragging.current = false;
            update(valueAt(e), true);
          }}
          onPointerCancel={() => (dragging.current = false)}
        >
          <div className="absolute inset-x-0 top-1/2 h-[5px] -translate-y-1/2 rounded-full bg-[#2a2b2f]" />
          <div
            className={`absolute left-0 top-1/2 h-[5px] -translate-y-1/2 rounded-full ${muted ? 'bg-faint' : 'bg-sky'}`}
            style={{ width: `${shown}%` }}
          />
          <div
            className={`absolute top-1/2 size-[13px] -translate-x-1/2 -translate-y-1/2 rounded-full shadow-[0_1px_4px_rgba(0,0,0,0.6)] ${muted ? 'bg-faint' : 'bg-white'}`}
            style={{ left: `${shown}%` }}
          />
        </div>
        <LevelMeter id={id} />
      </div>
    </div>
  );
});

// ─────────────────────────────────────────────────────────── level meter

const DOT = 2;
const GAP_Y = 1;
const METER_HEIGHT = LEVEL_ROWS * DOT + (LEVEL_ROWS - 1) * GAP_Y;

/**
 * 20 × 8 dots drawn on a canvas (cheap at 12 updates/s). Each column is one moment; the newest
 * is on the right and brightest. Scaled to the meter's own recent maximum, so it shows rhythm.
 */
const LevelMeter = memo(function LevelMeter({ id }: { id: string }) {
  const canvas = useRef<HTMLCanvasElement>(null);

  useEffect(() => {
    const el = canvas.current!;
    const ctx = el.getContext('2d');
    if (!ctx) return;
    const css = getComputedStyle(document.documentElement);
    const color = (name: string, fallback: string) => css.getPropertyValue(name).trim() || fallback;
    const off = '#1a1a1a';
    const lit = '#8a8a8a';
    const newest = color('--color-text', '#ffffff');
    const values = new Float32Array(LEVEL_COLUMNS);

    const draw = () => {
      const dpr = window.devicePixelRatio || 1;
      const width = el.clientWidth;
      if (el.width !== Math.round(width * dpr)) {
        el.width = Math.round(width * dpr);
        el.height = Math.round(METER_HEIGHT * dpr);
      }
      ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
      ctx.clearRect(0, 0, width, METER_HEIGHT);
      mediaStore.levels.read(id, values);
      const reference = mediaStore.levels.reference(id);
      const step = width / LEVEL_COLUMNS;
      for (let x = 0; x < LEVEL_COLUMNS; x++) {
        const dots = peakToDots(values[x]!, reference);
        const cx = step * x + step / 2;
        const normal = x === LEVEL_COLUMNS - 1 ? newest : lit;
        for (let y = 0; y < LEVEL_ROWS; y++) {
          ctx.fillStyle = y < dots ? normal : off;
          ctx.beginPath();
          ctx.arc(cx, METER_HEIGHT - DOT / 2 - y * (DOT + GAP_Y), DOT / 2, 0, Math.PI * 2);
          ctx.fill();
        }
      }
    };

    draw();
    return mediaStore.onLevels(draw);
  }, [id]);

  return <canvas ref={canvas} className="mt-0.5 block w-full" style={{ height: METER_HEIGHT }} aria-hidden />;
});
