import type { ReactNode } from 'react';
import type { LucideIcon } from 'lucide-react';
import type { Level } from '../lib/thresholds';

/** Raised tile: the building block of every page (see the `tile` utility in index.css). */
export function Tile({
  children,
  className = '',
  as: As = 'section',
}: {
  children: ReactNode;
  className?: string;
  as?: 'section' | 'div' | 'li';
}) {
  return <As className={`tile flex min-h-0 min-w-0 flex-col p-3.5 ${className}`}>{children}</As>;
}

/** Tile title: sky icon + label on the left, anything on the right. */
export function TileHead({
  icon: Icon,
  label,
  right,
  spin = false,
  className = '',
}: {
  icon: LucideIcon;
  label: ReactNode;
  right?: ReactNode;
  spin?: boolean;
  className?: string;
}) {
  return (
    <header className={`flex items-center justify-between gap-2 ${className}`}>
      <h2 className="flex min-w-0 items-center gap-1.5 text-[14px] font-semibold tracking-[0.01em] text-text">
        <Icon
          className={`size-[17px] shrink-0 text-sky ${spin ? 'motion-safe:animate-[spin_1.6s_linear_infinite]' : ''}`}
          strokeWidth={2}
        />
        <span className="truncate">{label}</span>
      </h2>
      {right}
    </header>
  );
}

const meterFill: Record<Level, string> = { normal: 'bg-sky', warn: 'bg-warn', crit: 'bg-crit' };

/** Rounded 6 px meter in the tile style (sky, amber or red). */
export function Meter({
  pct,
  level = 'normal',
  className = '',
  fill,
}: {
  pct: number | null;
  level?: Level;
  className?: string;
  fill?: string;
}) {
  return (
    <div className={`h-[6px] min-w-0 overflow-hidden rounded-full bg-[#2a2b2f] ${className}`}>
      <div
        className={`h-full rounded-full ${fill ?? meterFill[level]}`}
        style={{ width: `${Math.min(100, Math.max(0, pct ?? 0))}%`, transition: 'width 0.6s ease' }}
      />
    </div>
  );
}
