import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react';
import { useConfig } from '../config/useConfig';
import { setUiInterval } from '../telemetry/connection';
import { msUntilNextChange, shiftAt, stateFor, type OledState } from './oledLogic';
import { wakeLock } from './wakeLock';
import { setDimmed } from './dimState';

/**
 * OLED protection, independent of what is displayed:
 *  - dims after inactivity; any touch wakes it (that first touch is swallowed so it doesn't press
 *    a button);
 *  - shifts the whole UI by ≤ 2 px every few minutes;
 *  - slows UI redraws while dimmed;
 *  - optionally keeps the display on (Wake Lock, HTTPS only) and switches off transitions.
 * Software cannot control iOS brightness or guarantee burn-in prevention; see the docs.
 */
export function OledManager({ children }: { children: ReactNode }) {
  const cfg = useConfig().oled;
  const refreshMs = useConfig().refreshMs;
  const lastActivity = useRef(Date.now());
  const [state, setState] = useState<OledState>('active');
  const [shift, setShift] = useState<readonly [number, number]>([0, 0]);

  const timing = { dimAfterSec: cfg.dimAfterSec };
  const timingKey = cfg.dimAfterSec;

  // State timer: wakes up exactly when the next stage is due, not on a polling loop.
  useEffect(() => {
    let timer: ReturnType<typeof setTimeout>;
    const tick = () => {
      const idle = Date.now() - lastActivity.current;
      setState(stateFor(idle, timing));
      const next = msUntilNextChange(idle, timing);
      if (next !== null) timer = setTimeout(tick, next + 20);
    };
    tick();
    return () => clearTimeout(timer);
  }, [timingKey, state === 'active']);

  const wake = useCallback(() => {
    lastActivity.current = Date.now();
    setState('active');
  }, []);

  // Activity: any touch, key or wheel input resets the idle clock.
  useEffect(() => {
    const onActivity = () => {
      lastActivity.current = Date.now();
    };
    const opts = { capture: true, passive: true } as const;
    window.addEventListener('pointerdown', onActivity, opts);
    window.addEventListener('keydown', onActivity, opts);
    window.addEventListener('wheel', onActivity, opts);
    return () => {
      window.removeEventListener('pointerdown', onActivity, opts);
      window.removeEventListener('keydown', onActivity, opts);
      window.removeEventListener('wheel', onActivity, opts);
    };
  }, []);

  // Coming back to the app counts as activity.
  useEffect(() => {
    const onVisible = () => {
      if (document.visibilityState === 'visible') wake();
    };
    document.addEventListener('visibilitychange', onVisible);
    return () => document.removeEventListener('visibilitychange', onVisible);
  }, [wake]);

  // Reduced redraw rate while dimmed (and the animated background rests).
  useEffect(() => {
    setDimmed(state === 'dim');
    setUiInterval(state === 'active' ? refreshMs : cfg.idleRefreshMs);
  }, [state, refreshMs, cfg.idleRefreshMs]);

  // Pixel shift: aligned to wall-clock steps.
  useEffect(() => {
    if (!cfg.pixelShift) {
      setShift([0, 0]);
      return;
    }
    let timer: ReturnType<typeof setTimeout>;
    const step = cfg.pixelShiftMinutes * 60_000;
    const tick = () => {
      setShift(shiftAt(Date.now(), cfg.pixelShiftMinutes));
      timer = setTimeout(tick, step - (Date.now() % step) + 50);
    };
    tick();
    return () => clearTimeout(timer);
  }, [cfg.pixelShift, cfg.pixelShiftMinutes]);

  // Reduced motion: global switch for transitions.
  useEffect(() => {
    document.documentElement.classList.toggle('reduce-motion', cfg.reducedMotion);
  }, [cfg.reducedMotion]);

  // Keep the display on while the app is open (where supported).
  useEffect(() => {
    void wakeLock().setWanted(cfg.keepScreenOn);
  }, [cfg.keepScreenOn]);

  const dimOpacity = state === 'dim' ? cfg.dimLevel / 100 : 0;

  return (
    <>
      <div className="h-full" style={{ transform: `translate(${shift[0]}px, ${shift[1]}px)` }}>
        {children}
      </div>
      {state === 'dim' && (
        // Darkens everything and catches the waking touch.
        <button
          aria-label="Wake display"
          onPointerDown={(e) => {
            e.preventDefault();
            wake();
          }}
          className="fixed inset-0 z-50 cursor-default bg-black"
          style={{ opacity: dimOpacity }}
        />
      )}
    </>
  );
}
