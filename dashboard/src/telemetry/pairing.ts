// Pairing token + persistent client identity.
//
// The pairing URL printed by the agent carries the token in the URL *fragment*
// (`/#pair=<token>`). Fragments are never sent to the server, so the token never appears in
// request logs. We store it locally and immediately strip it from the address bar.

const TOKEN_KEY = 'dexpanel.token';
const CLIENT_ID_KEY = 'dexpanel.clientId';
// 8-character pairing code: digits 2–9 and capitals without I, L, O (no look-alikes).
const TOKEN_PATTERN = /^[2-9A-HJKMNP-Z]{8}$/;

export interface KeyValueStore {
  getItem(key: string): string | null;
  setItem(key: string, value: string): void;
  removeItem(key: string): void;
}

/** Canonical code: upper case, without the dash and spaces people type ("abcd-2345" → "ABCD2345"). */
export const normalizeToken = (t: string) => t.replace(/[\s-]/g, '').toUpperCase();

/** Accepts any typed form ("abcd 2345", "ABCD-2345"). */
export const isValidToken = (t: string) => TOKEN_PATTERN.test(normalizeToken(t));

/** "ABCD2345" → "ABCD-2345" (also for partial input while typing). */
export const formatToken = (t: string) => {
  const n = normalizeToken(t).slice(0, 8);
  return n.length > 4 ? `${n.slice(0, 4)}-${n.slice(4)}` : n;
};

/** Extracts a pairing token from a location hash such as "#pair=abc…". */
export function tokenFromHash(hash: string): string | null {
  const params = new URLSearchParams(hash.replace(/^#/, ''));
  const token = params.get('pair')?.trim();
  return token && isValidToken(token) ? normalizeToken(token) : null;
}

export function loadToken(store: KeyValueStore): string | null {
  const t = store.getItem(TOKEN_KEY);
  return t && isValidToken(t) ? t : null;
}

export function saveToken(store: KeyValueStore, token: string): void {
  if (!isValidToken(token)) throw new Error('Invalid pairing code format.');
  store.setItem(TOKEN_KEY, normalizeToken(token));
}

export function clearToken(store: KeyValueStore): void {
  store.removeItem(TOKEN_KEY);
}

/**
 * Stable per-device id so the agent can replace this device's stale socket on reconnect.
 * Uses getRandomValues (works in non-secure http:// contexts, unlike crypto.randomUUID).
 */
export function getOrCreateClientId(store: KeyValueStore): string {
  const existing = store.getItem(CLIENT_ID_KEY);
  if (existing && /^[A-Za-z0-9_-]{8,64}$/.test(existing)) return existing;
  const bytes = new Uint8Array(16);
  crypto.getRandomValues(bytes);
  const id = btoa(String.fromCharCode(...bytes)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  store.setItem(CLIENT_ID_KEY, id);
  return id;
}

/** Reads a token from the current URL (if present), persists it and cleans the address bar. */
export function consumePairingFromLocation(store: KeyValueStore): string | null {
  const token = tokenFromHash(window.location.hash);
  if (window.location.hash) {
    history.replaceState(null, '', window.location.pathname + window.location.search);
  }
  if (token) saveToken(store, token);
  return token;
}
