import { useSyncExternalStore } from 'react';
import { configStore, type DashboardConfig } from './dashboardConfig';

export function useConfig(): DashboardConfig {
  const s = configStore();
  return useSyncExternalStore(s.subscribe, s.get);
}
