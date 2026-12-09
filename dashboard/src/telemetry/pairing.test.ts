import { describe, expect, it } from 'vitest';
import { formatToken, getOrCreateClientId, isValidToken, loadToken, normalizeToken, saveToken, tokenFromHash, type KeyValueStore } from './pairing';

const memoryStore = (): KeyValueStore => {
  const m = new Map<string, string>();
  return {
    getItem: (k) => m.get(k) ?? null,
    setItem: (k, v) => void m.set(k, v),
    removeItem: (k) => void m.delete(k),
  };
};

const TOKEN = 'K7QM4XPA';

describe('pairing', () => {
  it('reads a token from the URL fragment', () => {
    expect(tokenFromHash(`#pair=${TOKEN}`)).toBe(TOKEN);
  });

  it('ignores missing or malformed fragments', () => {
    expect(tokenFromHash('')).toBeNull();
    expect(tokenFromHash('#pair=short')).toBeNull();
    expect(tokenFromHash('#pair=<script>alert(1)</script>xxxxxxxxxxxxxxxxxxxxxxxxx')).toBeNull();
  });

  it('validates the 8-character code and forgives how it is typed', () => {
    expect(isValidToken(TOKEN)).toBe(true);
    expect(isValidToken('k7qm-4xpa')).toBe(true);
    expect(isValidToken(' K7QM 4XPA ')).toBe(true);
    expect(isValidToken('K7QM4XP')).toBe(false); // too short
    expect(isValidToken('K7QM4XPO')).toBe(false); // O is not in the alphabet
    expect(isValidToken('TtaHjdcoILs-6oh2s_Z4k_IXdkAyY6aZynf4JTN7AIs')).toBe(false); // old long token
  });

  it('normalizes and formats codes', () => {
    expect(normalizeToken('k7qm-4xpa')).toBe('K7QM4XPA');
    expect(formatToken('k7qm4')).toBe('K7QM-4');
    expect(formatToken('K7QM')).toBe('K7QM');
    expect(formatToken('k7qm4xpa99')).toBe('K7QM-4XPA');
  });

  it('stores the canonical form', () => {
    const s = memoryStore();
    saveToken(s, 'k7qm-4xpa');
    expect(loadToken(s)).toBe(TOKEN);
    expect(tokenFromHash('#pair=k7qm-4xpa')).toBe(TOKEN);
  });

  it('round-trips a token and refuses invalid ones', () => {
    const s = memoryStore();
    saveToken(s, TOKEN);
    expect(loadToken(s)).toBe(TOKEN);
    expect(() => saveToken(s, 'bad')).toThrow();
  });

  it('creates a stable client id', () => {
    const s = memoryStore();
    const id = getOrCreateClientId(s);
    expect(id).toMatch(/^[A-Za-z0-9_-]{8,64}$/);
    expect(getOrCreateClientId(s)).toBe(id);
  });
});
