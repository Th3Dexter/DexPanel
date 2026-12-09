import { useEffect, useState } from 'react';
import { Dashboard } from '../dashboard/Dashboard';
import { useConfig } from '../config/useConfig';
import { ScaleRoot } from './ScaleRoot';
import { Backdrop } from './Backdrop';
import { accentColor, onAccent } from '../lib/accent';
import { OledManager } from '../oled/OledManager';
import { useConnection } from '../telemetry/connection';
import { ConnectionScreen } from './ConnectionScreen';
import { SettingsScreen } from './SettingsScreen';

type View = 'dashboard' | 'details' | 'settings';

/**
 * Dashboard once the agent has said hello at least once (it stays visible, dimmed, while
 * reconnecting). Pairing / details / settings otherwise. OLED protection wraps everything.
 */
export function App() {
  const conn = useConnection();
  const { accent, animateValues, uiSize, backdrop, backdropReactive } = useConfig();
  const [view, setView] = useState<View>('dashboard');
  const needsPairing = conn.status === 'unpaired' || conn.status === 'unauthorized';

  useEffect(() => {
    // The accent: tile icons, meters, switches, today's date (the --color-sky colour).
    const color = accentColor(accent);
    const root = document.documentElement.style;
    root.setProperty('--color-accent', color);
    root.setProperty('--color-sky', color);
    root.setProperty('--color-on-sky', onAccent(color));
  }, [accent]);

  useEffect(() => {
    document.documentElement.classList.toggle('no-tween', !animateValues);
  }, [animateValues]);

  let screen;
  if (needsPairing || !conn.hello) screen = <ConnectionScreen />;
  else if (view === 'settings') screen = <SettingsScreen onClose={() => setView('dashboard')} />;
  else if (view === 'details')
    screen = <ConnectionScreen onClose={() => setView('dashboard')} onOpenSettings={() => setView('settings')} />;
  else screen = <Dashboard onOpenDetails={() => setView('details')} />;

  // The animated background shows behind the dashboard only (not settings or pairing).
  const onDashboard = screen.type === Dashboard;
  useEffect(() => {
    document.documentElement.classList.toggle('has-backdrop', onDashboard && backdrop !== 'off');
  }, [onDashboard, backdrop]);

  return (
    <>
      {onDashboard && <Backdrop kind={backdrop} reactive={backdropReactive} color={accentColor(accent)} />}
      <ScaleRoot size={uiSize}>
        <OledManager>{screen}</OledManager>
      </ScaleRoot>
    </>
  );
}
