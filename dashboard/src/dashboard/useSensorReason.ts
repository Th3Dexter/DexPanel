import { useCallback } from 'react';
import { reasonFor } from '../app/sensorReasons';
import { useConnection } from '../telemetry/connection';

/** Returns a function that explains a missing metric ("Needs admin", "Not reported", …). */
export function useSensorReason(): (key: string) => string {
  const sensors = useConnection().hello?.sensors;
  return useCallback((key: string) => reasonFor(sensors, key), [sensors]);
}
