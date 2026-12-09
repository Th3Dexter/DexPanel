import { memo, useEffect, useRef, useState, type ComponentType, type CSSProperties } from 'react';
import {
  Activity,
  AppWindow,
  Camera,
  DiscAlbum,
  Folder,
  Gamepad2,
  Globe,
  Keyboard,
  MessageCircle,
  Mic,
  MicOff,
  Monitor,
  Play,
  Scissors,
  Settings,
  SkipBack,
  SkipForward,
  Terminal,
  Volume2,
  VolumeX,
  type LucideProps,
} from 'lucide-react';
import { mediaStore, useAuthedImage, useMediaState } from '../../media/mediaStore';
import type { DeckButton } from '../../telemetry/protocol';
import { HelperMissing } from './MediaScene';

/** Built-in icons a deck.json button can name. */
const ICONS: Record<string, ComponentType<LucideProps>> = {
  app: AppWindow,
  mic: Mic,
  camera: Camera,
  monitor: Monitor,
  folder: Folder,
  gamepad: Gamepad2,
  music: DiscAlbum,
  globe: Globe,
  terminal: Terminal,
  settings: Settings,
  activity: Activity,
  message: MessageCircle,
  keyboard: Keyboard,
  play: Play,
  next: SkipForward,
  previous: SkipBack,
  volume: Volume2,
  'volume-mute': VolumeX,
  scissors: Scissors,
};

const RED = '255, 69, 58';
const NEUTRAL = '235, 235, 245';

/** Always two rows of five places: the keys keep one size however many there are. */
const COLS = 5;
const ROWS = 2;

/**
 * Page 4 — Stream Deck: up to 10 buttons (2 rows of 5) defined on the PC (DexPanel app → Stream Deck).
 * Low physical keys in dark sockets, each with a small LED in its app's colour (taken from its
 * icon unless deck.json sets one). A key travels down when pressed; the muted microphone stays
 * latched down.
 * Pressing sends only the button's id; the PC decides what happens.
 */
export const DeckScene = memo(function DeckScene() {
  const { helper, deck } = useMediaState();
  if (helper === false) return <HelperMissing />;
  if (!deck) return <div className="flex h-full items-center justify-center text-[12px] text-faint">Loading buttons…</div>;
  if (deck.buttons.length === 0)
    return (
      <div className="flex h-full flex-col items-center justify-center gap-2 px-6 text-center">
        <p className="text-[15px]">No buttons yet</p>
        <p className="max-w-[420px] text-[12px] leading-relaxed text-muted">
          On the PC, open the DexPanel app → Stream Deck and add buttons.
        </p>
      </div>
    );

  const GAP = 14;
  // Flex-wrap instead of a grid so an incomplete row is centred.
  // Keys stay about square and as large as the page allows (bigger screens get bigger keys).
  const tileWidth = `min(calc((100cqw - ${(COLS - 1) * GAP}px) / ${COLS}), calc((100cqh - ${(ROWS - 1) * GAP}px) / ${ROWS} * 0.98))`;
  return (
    <div className="flex h-full flex-wrap content-center justify-center [container-type:size]" style={{ gap: GAP }}>
      {deck.buttons.slice(0, COLS * ROWS).map((b) => (
        <div key={b.id} className="flex portrait:!w-[calc((100cqw-28px)/3)]" style={{ width: tileWidth, aspectRatio: '1 / 1.02' }}>
          <Tile button={b} />
        </div>
      ))}
    </div>
  );
});

function Tile({ button: b }: { button: DeckButton }) {
  const image = useAuthedImage(b.hasImage ? `/api/media/icon/deck-${b.id}${b.imageKey ? `?v=${b.imageKey}` : ''}` : null);
  const dominant = useDominantColor(image);
  const [down, setDown] = useState(false);
  const releaseTimer = useRef<number | undefined>(undefined);

  const isToggle = b.active !== null;
  const muted = b.active === true; // the only toggle today: microphone muted
  const rgb = muted ? RED : ((b.color ? hexToRgb(b.color) : null) ?? dominant ?? NEUTRAL);
  const neutral = rgb === NEUTRAL;
  const Icon = isToggle ? (muted ? MicOff : Mic) : (ICONS[b.icon ?? 'app'] ?? AppWindow);

  // The key goes down on touch and comes back up a moment after release, so even a quick tap
  // is a visible, physical press.
  const press = () => {
    window.clearTimeout(releaseTimer.current);
    setDown(true);
  };
  const release = () => {
    window.clearTimeout(releaseTimer.current);
    releaseTimer.current = window.setTimeout(() => setDown(false), 120);
  };
  useEffect(() => () => window.clearTimeout(releaseTimer.current), []);

  return (
    <button
      onPointerDown={press}
      onPointerUp={release}
      onPointerLeave={release}
      onPointerCancel={release}
      onClick={() => mediaStore.pressDeck(b.id)}
      aria-label={b.label}
      aria-pressed={isToggle ? muted : undefined}
      className={`deck-key min-h-0 w-full ${down ? 'is-down' : ''} ${muted ? 'is-latched' : ''}`}
      style={{ '--rgb': neutral ? '150, 150, 160' : rgb } as CSSProperties}
    >
      <span className="deck-socket" />
      <span className="deck-cap px-2">
        <span className="relative flex size-12 items-center justify-center">
          {image && !isToggle ? (
            <img
              src={image}
              alt=""
              draggable={false}
              className="size-11 object-contain"
              style={{ filter: 'drop-shadow(0 3px 3px rgba(0,0,0,0.75))' }}
            />
          ) : (
            <Icon
              className="size-8"
              strokeWidth={1.75}
              style={{
                color: neutral ? 'rgb(225,225,235)' : `rgb(${rgb})`,
                filter: 'drop-shadow(0 2px 2px rgba(0,0,0,0.8))',
              }}
            />
          )}
        </span>
        <span className={`deck-label relative max-w-full truncate text-[12px] font-medium tracking-[0.02em] ${muted ? '!text-crit' : ''}`}>
          {muted ? 'Muted' : b.label}
        </span>
        <span className="deck-led" />
      </span>
    </button>
  );
}

function hexToRgb(hex: string): string | null {
  const m = /^#([0-9a-f]{2})([0-9a-f]{2})([0-9a-f]{2})$/i.exec(hex);
  return m ? `${parseInt(m[1]!, 16)}, ${parseInt(m[2]!, 16)}, ${parseInt(m[3]!, 16)}` : null;
}

const colorCache = new Map<string, string | null>();

/**
 * The icon's characteristic colour (saturated pixels weighted most), for the tile's glow.
 * Grey or very dark icons give null → neutral glow.
 */
function useDominantColor(src: string | null): string | null {
  const [color, setColor] = useState<string | null>(src ? (colorCache.get(src) ?? null) : null);
  useEffect(() => {
    if (!src) return;
    if (colorCache.has(src)) {
      setColor(colorCache.get(src)!);
      return;
    }
    let alive = true;
    const img = new Image();
    img.onload = () => {
      const c = extractColor(img);
      colorCache.set(src, c);
      if (alive) setColor(c);
    };
    img.src = src;
    return () => {
      alive = false;
    };
  }, [src]);
  return color;
}

function extractColor(img: HTMLImageElement): string | null {
  const size = 24;
  const canvas = document.createElement('canvas');
  canvas.width = canvas.height = size;
  const ctx = canvas.getContext('2d', { willReadFrequently: true });
  if (!ctx) return null;
  ctx.drawImage(img, 0, 0, size, size);
  const { data } = ctx.getImageData(0, 0, size, size);
  let r = 0,
    g = 0,
    b = 0,
    total = 0;
  for (let i = 0; i < data.length; i += 4) {
    const [pr, pg, pb, pa] = [data[i]!, data[i + 1]!, data[i + 2]!, data[i + 3]!];
    if (pa < 128) continue;
    const max = Math.max(pr, pg, pb);
    const min = Math.min(pr, pg, pb);
    const saturation = max === 0 ? 0 : (max - min) / max;
    if (max < 40) continue; // near-black
    const w = saturation * saturation * (max / 255);
    r += pr * w;
    g += pg * w;
    b += pb * w;
    total += w;
  }
  if (total < 1.5) return null; // grey / monochrome icon
  // Lift to a vivid, glow-friendly brightness.
  const scale = 255 / Math.max(r / total, g / total, b / total);
  return `${Math.round((r / total) * scale)}, ${Math.round((g / total) * scale)}, ${Math.round((b / total) * scale)}`;
}
