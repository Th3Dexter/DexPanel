import { useEffect, useState, type ReactNode } from 'react';
import type { UiSize } from '../config/dashboardConfig';
import { computeScale, setUiScale, useUiScale } from '../lib/uiScale';

const viewport = () => ({ w: window.visualViewport?.width ?? window.innerWidth, h: window.visualViewport?.height ?? window.innerHeight });

/**
 * Lays the app out at the design size and scales it to fill the screen (see uiScale.ts).
 * `position: fixed` overlays inside it are placed relative to this box, so they scale too.
 */
export function ScaleRoot({ size, children }: { size: UiSize; children: ReactNode }) {
  const [vp, setVp] = useState(viewport);
  useEffect(() => {
    const update = () => setVp(viewport());
    window.addEventListener('resize', update);
    window.visualViewport?.addEventListener('resize', update);
    return () => {
      window.removeEventListener('resize', update);
      window.visualViewport?.removeEventListener('resize', update);
    };
  }, []);
  const target = computeScale(vp.w, vp.h, size);
  useEffect(() => setUiScale(target), [target]);
  const s = useUiScale();
  return (
    <div className="fixed inset-0 overflow-hidden">
      <div
        id="scale-root"
        className="absolute top-0 left-0 origin-top-left"
        style={{ width: vp.w / s, height: vp.h / s, transform: s === 1 ? undefined : `scale(${s})` }}
      >
        {children}
      </div>
    </div>
  );
}
