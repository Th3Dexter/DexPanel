import type { SensorStatus } from '../telemetry/protocol';

/** Short, honest explanation shown in place of a missing value. */
export const sensorReason: Record<SensorStatus, string> = {
  ok: 'No data',
  unavailable: 'Not reported',
  requiresAdmin: 'Needs admin',
  driverMissing: 'Needs PawnIO',
  disabled: 'Off',
  unsupported: 'Unsupported',
};

export function reasonFor(sensors: Record<string, string> | undefined, key: string): string {
  const status = sensors?.[key];
  return status && status in sensorReason ? sensorReason[status as SensorStatus] : '—';
}
