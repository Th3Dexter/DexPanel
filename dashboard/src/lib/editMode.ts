import { useSyncExternalStore } from 'react';

/** Overview edit mode (hold the Overview). While on, page swiping is locked. */
let editing = false;
const listeners = new Set<() => void>();

export function setEditing(on: boolean): void {
  if (editing === on) return;
  editing = on;
  listeners.forEach((l) => l());
}

export function useEditing(): boolean {
  return useSyncExternalStore(
    (l) => {
      listeners.add(l);
      return () => listeners.delete(l);
    },
    () => editing,
  );
}
