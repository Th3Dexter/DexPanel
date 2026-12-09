import { Component, type ReactNode } from 'react';

/** A rendering bug must never leave the display blank: show what happened and a way out. */
export class ErrorBoundary extends Component<{ children: ReactNode }, { error: Error | null }> {
  override state: { error: Error | null } = { error: null };

  static getDerivedStateFromError(error: Error) {
    return { error };
  }

  override componentDidCatch(error: Error) {
    console.error('DexPanel UI error', error);
  }

  override render() {
    if (!this.state.error) return this.props.children;
    return (
      <main className="safe-area flex h-full flex-col items-center justify-center gap-4 text-center">
        <p className="label">Display error</p>
        <p className="max-w-sm text-[13px] text-muted">{this.state.error.message}</p>
        <button onClick={() => window.location.reload()} className="h-10 rounded-[10px] border border-border px-5 text-[14px]">
          Reload
        </button>
      </main>
    );
  }
}
