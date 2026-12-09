import type { ReactNode } from 'react';

export function Card({ children, className = '' }: { children: ReactNode; className?: string }) {
  return <section className={`rounded-card border border-border bg-surface p-4 ${className}`}>{children}</section>;
}

export function Row({ label, value }: { label: string; value: ReactNode }) {
  return (
    <div className="flex items-baseline justify-between gap-4 py-2.5 not-last:border-b not-last:border-border">
      <span className="text-[13px] text-muted">{label}</span>
      <span className="truncate text-right text-[15px] text-text">{value}</span>
    </div>
  );
}
