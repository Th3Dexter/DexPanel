import { useEffect, useState } from 'react';

/**
 * Current time, re-rendering only the calling component.
 * The timer aligns to the period boundary (e.g. the next full minute) to avoid drift.
 */
export function useNow(periodMs: number): number {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    let timer: ReturnType<typeof setTimeout>;
    const schedule = () => {
      timer = setTimeout(() => {
        setNow(Date.now());
        schedule();
      }, periodMs - (Date.now() % periodMs) + 5);
    };
    schedule();
    return () => clearTimeout(timer);
  }, [periodMs]);
  return now;
}
