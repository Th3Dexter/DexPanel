import { useEffect, useState } from 'react';
import { createPortal } from 'react-dom';
import { CircleAlert, X } from 'lucide-react';
import { mediaStore, useMediaState } from '../media/mediaStore';
import { portalRoot } from '../lib/uiScale';

/** Windows itself and DexPanel: the PC refuses to end these, so the phone doesn't offer it. Keep in step with ProcessRules.cs. */
const PROTECTED = new Set(
  [
    'System',
    'Idle',
    'Registry',
    'smss',
    'csrss',
    'wininit',
    'winlogon',
    'services',
    'lsass',
    'lsaiso',
    'svchost',
    'dwm',
    'fontdrvhost',
    'sihost',
    'ctfmon',
    'conhost',
    'explorer',
    'taskhostw',
    'audiodg',
    'spoolsv',
    'LogonUI',
    'StartMenuExperienceHost',
    'ShellExperienceHost',
    'SearchHost',
    'TextInputHost',
    'RuntimeBroker',
    'dllhost',
    'MsMpEng',
    'NisSrv',
    'SecurityHealthService',
    'SecurityHealthSystray',
    'SgrmBroker',
    'WUDFHost',
    'Memory Compression',
    'DexPanel.Agent',
    'DexPanel.Companion',
  ].map((n) => n.toLowerCase()),
);

export const isProtected = (name: string) => PROTECTED.has(name.toLowerCase());

/** "12 s", "3 min". */
export function elapsed(sinceMs: number, now: number): string {
  const s = Math.max(0, Math.round((now - sinceMs) / 1000));
  return s < 60 ? `${s} s` : `${Math.floor(s / 60)} min`;
}

function useNow(on: boolean, everyMs = 1000): number {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    if (!on) return;
    const t = setInterval(() => setNow(Date.now()), everyMs);
    return () => clearInterval(t);
  }, [on, everyMs]);
  return now;
}

/** "End chrome?" — the PC ends every process of that name in the user's session. */
export function EndConfirm({ name, instances, onClose }: { name: string; instances: number | null; onClose: () => void }) {
  return createPortal(
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/70 p-6" onClick={onClose} role="presentation">
      <div
        role="alertdialog"
        aria-modal="true"
        aria-labelledby="end-title"
        onClick={(e) => e.stopPropagation()}
        className="w-full max-w-[340px] rounded-card border border-border bg-[#141414] p-5"
      >
        <h2 id="end-title" className="text-[17px] font-medium">
          End {name}?
        </h2>
        <p className="mt-1.5 text-[13px] leading-snug text-muted">
          {instances && instances > 1 ? `All ${instances} ${name} processes close at once.` : `${name} closes at once.`} Anything unsaved in
          it is lost.
        </p>
        <div className="mt-5 grid grid-cols-2 gap-2.5">
          <button onClick={onClose} className="rounded-full border border-border py-2.5 text-[14px] text-muted active:bg-surface">
            Cancel
          </button>
          <button
            onClick={() => {
              mediaStore.endProcess(name);
              onClose();
            }}
            className="rounded-full bg-crit py-2.5 text-[14px] font-medium text-white active:opacity-80"
          >
            End app
          </button>
        </div>
      </div>
    </div>,
    portalRoot(),
  );
}

const dismissed = new Set<string>();

/**
 * Shown over every page: an app that stopped responding on the PC (End / Dismiss), and the
 * answer after ending an app.
 */
export function ProcessAlerts() {
  const { hung, endResult, helper } = useMediaState();
  const [, force] = useState(0);
  const [confirm, setConfirm] = useState<string | null>(null);
  const apps = helper ? (hung?.apps ?? []) : [];
  const app = apps.find((a) => !dismissed.has(`${a.name}:${a.since}`)) ?? null;
  const now = useNow(app !== null);

  // The answer to "end this app" shows for a few seconds.
  const showResult = endResult !== null && Date.now() - endResult.at < 5000;
  useEffect(() => {
    if (!endResult) return;
    const t = setTimeout(() => mediaStore.clearEndResult(), Math.max(0, 5000 - (Date.now() - endResult.at)));
    return () => clearTimeout(t);
  }, [endResult]);

  return (
    <>
      <div className="pointer-events-none fixed inset-x-0 top-[max(env(safe-area-inset-top),6px)] z-40 flex flex-col items-center gap-2 px-4">
        {app && (
          <div
            role="alert"
            className="pointer-events-auto flex w-full max-w-[480px] items-center gap-2.5 rounded-full border border-crit/40 bg-[#1c0d0c]/95 py-1 pr-1 pl-3 shadow-[0_8px_30px_rgba(0,0,0,0.6)] backdrop-blur"
          >
            <CircleAlert className="size-[18px] shrink-0 text-crit" strokeWidth={2} />
            <div className="min-w-0 flex-1 truncate text-[13px] leading-tight">
              <span className="font-medium">{app.name}</span> <span className="text-muted">is not responding</span>
              <span className="ml-1.5 text-[11px] text-faint tabular-nums">{elapsed(app.since, now)}</span>
              {app.title && app.title !== app.name && <span className="ml-1.5 text-[11px] text-faint">· {app.title}</span>}
            </div>
            {!isProtected(app.name) && (
              <button
                onClick={() => setConfirm(app.name)}
                className="shrink-0 rounded-full bg-crit px-3.5 py-1 text-[12px] font-medium text-white active:opacity-80"
              >
                End
              </button>
            )}
            <button
              aria-label="Dismiss"
              onClick={() => {
                dismissed.add(`${app.name}:${app.since}`);
                force((x) => x + 1);
              }}
              className="flex size-7 shrink-0 items-center justify-center rounded-full text-muted active:bg-white/10"
            >
              <X className="size-4" strokeWidth={2} />
            </button>
          </div>
        )}
        {showResult && endResult && (
          <div
            role="status"
            className="pointer-events-auto max-w-[520px] rounded-full border border-border bg-[#141414]/95 px-4 py-1.5 text-[12px] shadow-[0_8px_30px_rgba(0,0,0,0.6)] backdrop-blur"
          >
            {endResult.ended > 0 ? (
              <span>
                <span className="text-ok">Ended</span> {endResult.name}
                {endResult.ended > 1 && <span className="text-faint"> · {endResult.ended} processes</span>}
                {endResult.error && <span className="text-muted"> · {endResult.error}</span>}
              </span>
            ) : (
              <span>
                <span className="text-crit">Couldn't end {endResult.name}</span>
                {endResult.error && <span className="text-muted"> · {endResult.error}</span>}
              </span>
            )}
          </div>
        )}
      </div>
      {confirm && <EndConfirm name={confirm} instances={null} onClose={() => setConfirm(null)} />}
    </>
  );
}
