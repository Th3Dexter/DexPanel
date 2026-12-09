import type { ConnectionStatus } from '../telemetry/client';
import type { Tone } from '../ui/StatusDot';

export const statusPresentation: Record<ConnectionStatus, { label: string; tone: Tone }> = {
  connected: { label: 'Connected', tone: 'ok' },
  connecting: { label: 'Connecting', tone: 'info' },
  reconnecting: { label: 'Reconnecting', tone: 'warn' },
  offline: { label: 'Offline', tone: 'crit' },
  unauthorized: { label: 'Pairing rejected', tone: 'crit' },
  unpaired: { label: 'Not paired', tone: 'idle' },
  replaced: { label: 'Opened elsewhere', tone: 'warn' },
};
