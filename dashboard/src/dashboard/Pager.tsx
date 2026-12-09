import { useCallback, useEffect, useLayoutEffect, useRef, useState, type ReactNode } from 'react';
import { useEditing } from '../lib/editMode';

const STORAGE_KEY = 'dexpanel.scene';

export interface Scene {
  id: string;
  title: string;
  render: (active: boolean) => ReactNode;
}

/**
 * Endless horizontal swipe between scenes using native CSS scroll snapping (iOS momentum, no
 * gesture library, no JS animation).
 *
 * Looping: the track is [clone of last, scene 0 … scene n-1, clone of first]. Swiping past
 * either end lands on a clone; once scrolling settles we jump instantly to the real scene,
 * which looks identical, so the user can keep swiping in one direction forever.
 */
export function pagerPositions(count: number): number[] {
  // position p shows scene (p - 1 + count) % count
  return Array.from({ length: count + 2 }, (_, p) => (p - 1 + count) % count);
}

/** @param start Scene to open on; null = the one used last (remembered on this phone). */
export function usePager(count: number, start: number | null = null) {
  const ref = useRef<HTMLDivElement>(null);
  const [index, setIndex] = useState(() => {
    if (start !== null && start >= 0 && start < count) return start;
    const saved = Number(safeGet(STORAGE_KEY));
    return Number.isInteger(saved) && saved >= 0 && saved < count ? saved : 0;
  });
  const [position, setPosition] = useState(index + 1);

  // Restore the remembered scene before first paint.
  useLayoutEffect(() => {
    const el = ref.current;
    if (el) el.scrollLeft = (index + 1) * el.clientWidth;
  }, []);

  useEffect(() => {
    const el = ref.current;
    if (!el) return;
    let frame = 0;
    let settleTimer: ReturnType<typeof setTimeout> | undefined;
    const width = () => Math.max(1, el.clientWidth);

    // After momentum ends: if we're on a clone, jump to the real scene it mirrors.
    const settle = () => {
      const p = Math.round(el.scrollLeft / width());
      if (Math.abs(el.scrollLeft - p * width()) > 2) return; // still between snap points
      const target = p === 0 ? count : p === count + 1 ? 1 : p;
      if (target !== p) {
        el.scrollLeft = target * width();
        setPosition(target);
      }
    };

    const onScroll = () => {
      cancelAnimationFrame(frame);
      frame = requestAnimationFrame(() => {
        const p = Math.round(el.scrollLeft / width());
        setPosition((prev) => (prev === p ? prev : p));
        const scene = (p - 1 + count) % count;
        setIndex((prev) => (prev === scene ? prev : scene));
      });
      // Fallback for browsers without 'scrollend': settle shortly after the last scroll event.
      clearTimeout(settleTimer);
      settleTimer = setTimeout(settle, 140);
    };

    const onResize = () => {
      el.scrollLeft = Math.round(el.scrollLeft / width()) * width();
    };

    el.addEventListener('scroll', onScroll, { passive: true });
    el.addEventListener('scrollend', settle);
    window.addEventListener('resize', onResize);
    return () => {
      cancelAnimationFrame(frame);
      clearTimeout(settleTimer);
      el.removeEventListener('scroll', onScroll);
      el.removeEventListener('scrollend', settle);
      window.removeEventListener('resize', onResize);
    };
  }, [count]);

  useEffect(() => safeSet(STORAGE_KEY, String(index)), [index]);

  /** Dot tap: shortest way round. */
  const goTo = useCallback((i: number) => {
    const el = ref.current;
    if (!el) return;
    const reduce = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    el.scrollTo({ left: (i + 1) * el.clientWidth, behavior: reduce ? 'auto' : 'smooth' });
  }, []);

  return { ref, index, position, goTo };
}

export function PagerTrack({
  trackRef,
  scenes,
  index,
  position,
}: {
  trackRef: React.RefObject<HTMLDivElement | null>;
  scenes: Scene[];
  index: number;
  position: number;
}) {
  const positions = pagerPositions(scenes.length);
  const editing = useEditing();
  return (
    <div
      ref={trackRef}
      className={`no-scrollbar flex min-h-0 flex-1 snap-x snap-mandatory overflow-y-hidden overscroll-x-contain ${editing ? 'overflow-x-hidden' : 'overflow-x-auto'}`}
    >
      {positions.map((sceneIndex, p) => {
        const s = scenes[sceneIndex]!;
        const isClone = p === 0 || p === positions.length - 1;
        return (
          <section
            key={isClone ? `clone-${p}` : s.id}
            aria-label={s.title}
            aria-hidden={isClone || sceneIndex !== index}
            className="no-scrollbar h-full w-full shrink-0 snap-center snap-always overflow-y-auto overscroll-y-contain px-4 pt-1 pb-6 landscape:px-5 landscape:pb-3"
          >
            {/* Only the visible position and its two neighbours are rendered; only the real
                active scene runs live charts. */}
            {Math.abs(p - position) <= 1 ? s.render(!isClone && sceneIndex === index) : null}
          </section>
        );
      })}
    </div>
  );
}

export function PageDots({
  count,
  index,
  onSelect,
  titles,
}: {
  count: number;
  index: number;
  onSelect: (i: number) => void;
  titles: string[];
}) {
  return (
    <div className="flex items-center gap-1" role="tablist">
      {Array.from({ length: count }, (_, i) => (
        <button
          key={i}
          role="tab"
          aria-selected={i === index}
          aria-label={titles[i]}
          onClick={() => onSelect(i)}
          className="flex size-5 items-center justify-center"
        >
          <span className={`block h-1.5 rounded-full transition-all ${i === index ? 'w-4 bg-text' : 'w-1.5 bg-faint'}`} />
        </button>
      ))}
    </div>
  );
}

function safeGet(k: string): string | null {
  try {
    return localStorage.getItem(k);
  } catch {
    return null;
  }
}
function safeSet(k: string, v: string): void {
  try {
    localStorage.setItem(k, v);
  } catch {
    /* storage unavailable: just don't remember */
  }
}
