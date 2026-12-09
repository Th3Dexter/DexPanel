import { memo, useId } from 'react';

/**
 * Minimal SVG sparkline for small inline trends (cheaper than a chart library).
 * Null points break the line rather than dropping to zero.
 */
export const Sparkline = memo(function Sparkline({
  values,
  height = 36,
  max,
  min = 0,
  stroke = 'var(--color-text)',
  area = false,
}: {
  values: (number | null)[];
  height?: number;
  /** Fixed upper bound; defaults to the largest value (min 1). */
  max?: number;
  /** Lower bound (default 0); a higher one shows small changes. */
  min?: number;
  stroke?: string;
  /** Fade the area under the line in the stroke colour. */
  area?: boolean;
}) {
  const gradient = useId();
  const width = 100;
  const n = values.length;
  if (n < 2) return <div style={{ height }} />;
  const top = Math.max(min + 1, max ?? Math.max(1, ...values.map((v) => v ?? 0)));
  const span = top - min;

  let d = '';
  let fill = '';
  let pen = false;
  let first = 0;
  values.forEach((v, i) => {
    if (v === null) {
      pen = false;
      return;
    }
    const x = (i / (n - 1)) * width;
    const y = height - 1 - ((Math.min(Math.max(v, min), top) - min) / span) * (height - 2);
    if (!pen) {
      first = x;
    }
    d += `${pen ? 'L' : 'M'}${x.toFixed(2)},${y.toFixed(2)}`;
    fill += pen ? `L${x.toFixed(2)},${y.toFixed(2)}` : `M${x.toFixed(2)},${height}L${x.toFixed(2)},${y.toFixed(2)}`;
    const next = values[i + 1];
    if (next === null || next === undefined) fill += `L${x.toFixed(2)},${height}L${first.toFixed(2)},${height}Z`;
    pen = true;
  });

  return (
    <svg viewBox={`0 0 ${width} ${height}`} preserveAspectRatio="none" className="block w-full" style={{ height }} aria-hidden>
      {area && (
        <>
          <defs>
            <linearGradient id={gradient} x1="0" y1="0" x2="0" y2="1">
              <stop offset="0%" stopColor={stroke} stopOpacity={0.28} />
              <stop offset="100%" stopColor={stroke} stopOpacity={0} />
            </linearGradient>
          </defs>
          <path d={fill} fill={`url(#${gradient})`} stroke="none" />
        </>
      )}
      <path d={d} fill="none" stroke={stroke} strokeWidth={1.25} vectorEffect="non-scaling-stroke" strokeLinejoin="round" />
    </svg>
  );
});
