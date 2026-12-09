import { memo } from 'react';

export type Tone = 'ok' | 'info' | 'warn' | 'crit' | 'idle';

const toneClass: Record<Tone, string> = {
  ok: 'bg-ok',
  info: 'bg-info',
  warn: 'bg-warn',
  crit: 'bg-crit',
  idle: 'bg-faint',
};

/** 6 px status light. Colour is the only signal, so always pair it with a text label. */
export const StatusDot = memo(function StatusDot({ tone }: { tone: Tone }) {
  return <span aria-hidden className={`inline-block size-1.5 shrink-0 rounded-full ${toneClass[tone]}`} />;
});
