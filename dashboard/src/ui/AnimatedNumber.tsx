import { memo, useLayoutEffect, useRef } from 'react';
import { useConfig } from '../config/useConfig';

const DURATION_MS = 600;
const easeOut = (t: number) => 1 - (1 - t) ** 3;

/**
 * Drives `apply(v)` from the previous value to `target` over ~0.6 s (ease-out), one frame at a
 * time, without React re-renders — it writes straight to the DOM. If a new target arrives
 * mid-animation it continues from where it is, so updates never jump.
 * With animation off (Settings) it applies the target immediately.
 */
export function useTween(target: number, apply: (v: number) => void, enabled: boolean): void {
  const current = useRef<number | null>(null);
  const applyRef = useRef(apply);
  applyRef.current = apply;

  useLayoutEffect(() => {
    const from = current.current;
    if (!enabled || from === null || from === target || !Number.isFinite(from)) {
      current.current = target;
      applyRef.current(target);
      return;
    }

    const start = performance.now();
    let frame = 0;
    const step = (now: number) => {
      const t = Math.min(1, (now - start) / DURATION_MS);
      const v = from + (target - from) * easeOut(t);
      current.current = v;
      applyRef.current(v);
      if (t < 1) frame = requestAnimationFrame(step);
    };
    applyRef.current(from); // keep showing the old value until the first frame
    frame = requestAnimationFrame(step);
    return () => cancelAnimationFrame(frame);
  }, [target, enabled]);
}

export function useAnimateValues(): boolean {
  return useConfig().animateValues;
}

/** A number that counts smoothly to each new value. `format` turns the in-between value into text. */
export const AnimatedNumber = memo(function AnimatedNumber({
  value,
  format,
  className,
}: {
  value: number;
  format: (n: number) => string;
  className?: string;
}) {
  const ref = useRef<HTMLSpanElement>(null);
  const formatRef = useRef(format);
  formatRef.current = format;
  useTween(value, (v) => {
    if (ref.current) ref.current.textContent = formatRef.current(v);
  }, useAnimateValues());
  // Text is written by the tween (also on mount), never by React, so updates can't flicker.
  return <span ref={ref} className={className} />;
});

/** Same, but renders a placeholder for null. */
export function Num({ value, format, className }: { value: number | null; format: (n: number) => string; className?: string }) {
  if (value === null) return <span className={className}>—</span>;
  return <AnimatedNumber value={value} format={format} {...(className !== undefined && { className })} />;
}
