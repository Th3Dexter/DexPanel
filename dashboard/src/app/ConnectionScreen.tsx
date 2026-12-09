import { ChevronLeft, RotateCw, Settings } from 'lucide-react';
import { Card, Row } from '../ui/Card';
import { StatusDot } from '../ui/StatusDot';
import { formatDuration } from '../lib/format';
import { retryNow, unpair, useConnection } from '../telemetry/connection';
import type { ConnectionState } from '../telemetry/client';
import { PairingForm } from './PairingForm';
import { statusPresentation } from './statusPresentation';
import { useNow } from './useNow';

/**
 * Pairing and connection details. Shown instead of the dashboard until the first connection,
 * and as a details page (with a back button) when the status dot is tapped.
 */
export function ConnectionScreen({ onClose, onOpenSettings }: { onClose?: () => void; onOpenSettings?: () => void }) {
  const conn = useConnection();
  const { label, tone } = statusPresentation[conn.status];
  const needsPairing = conn.status === 'unpaired' || conn.status === 'unauthorized';

  return (
    <main className="safe-area mx-auto flex min-h-full max-w-[430px] flex-col gap-6 landscape:max-w-[560px] landscape:gap-4">
      <header className="flex items-center justify-between">
        {onClose ? (
          <button onClick={onClose} className="-ml-1 flex items-center gap-1 py-1 text-[13px] text-muted active:text-text">
            <ChevronLeft className="size-4" strokeWidth={1.5} />
            Dashboard
          </button>
        ) : (
          <span className="label tracking-[0.18em]">DexPanel</span>
        )}
        <span className="flex items-center gap-2 text-[13px] text-muted">
          <StatusDot tone={tone} />
          {label}
        </span>
      </header>

      {needsPairing ? <PairingForm rejected={conn.status === 'unauthorized'} reason={conn.status === 'unauthorized' ? conn.lastError : null} /> : <SessionCard conn={conn} />}

      {(conn.status === 'reconnecting' || conn.status === 'offline' || conn.status === 'replaced') && (
        <button
          onClick={retryNow}
          className="flex h-11 items-center justify-center gap-2 rounded-[10px] border border-border text-[14px] text-text active:bg-surface"
        >
          <RotateCw className="size-4" strokeWidth={1.5} />
          {conn.status === 'replaced' ? 'Take over connection' : 'Retry now'}
        </button>
      )}

      {onOpenSettings && (
        <button
          onClick={onOpenSettings}
          className="flex h-11 items-center justify-center gap-2 rounded-[10px] border border-border text-[14px] text-text active:bg-surface"
        >
          <Settings className="size-4" strokeWidth={1.5} />
          Settings
        </button>
      )}

      {conn.lastError && conn.status !== 'connected' && !needsPairing && (
        <p className="text-center text-[12px] text-muted">{conn.lastError}</p>
      )}

      <footer className="mt-auto flex items-center justify-between text-[11px] text-faint">
        <span>{conn.hello ? `Agent ${conn.hello.agentVersion}` : 'Agent —'}</span>
        {conn.status !== 'unpaired' && (
          <button onClick={unpair} className="text-faint active:text-muted">
            Unpair
          </button>
        )}
      </footer>
    </main>
  );
}

function SessionCard({ conn }: { conn: ConnectionState }) {
  // Ticks every second only while this card is visible.
  const now = useNow(1_000);
  const retryIn = conn.nextRetryAt ? Math.max(0, Math.ceil((conn.nextRetryAt - now) / 1000)) : null;

  return (
    <Card>
      <Row label="Status" value={statusPresentation[conn.status].label} />
      <Row label="PC" value={conn.hello?.hostname ?? '—'} />
      {conn.status === 'reconnecting' && (
        <Row label="Attempt" value={retryIn !== null ? `${conn.attempt} · retry in ${retryIn}s` : `${conn.attempt}`} />
      )}
      <Row label="Connected for" value={conn.connectedAt ? formatDuration((now - conn.connectedAt) / 1000) : '—'} />
      <Row
        label="Last heartbeat"
        value={conn.lastMessageAt && conn.status === 'connected' ? `${formatDuration((now - conn.lastMessageAt) / 1000)} ago` : '—'}
      />
      <Row label="Modules" value={conn.hello ? `${conn.hello.enabledModules.length} enabled` : '—'} />
    </Card>
  );
}
