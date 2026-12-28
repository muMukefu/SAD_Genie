import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { readStoredSession, writeStoredSession } from '../shared/lib/sessionStorage';

beforeEach(() => {
  let value: string | null = null;
  vi.stubGlobal('sessionStorage', {
    getItem: () => value,
    setItem: (_key: string, next: string) => { value = next; },
    removeItem: () => { value = null; },
  });
  vi.stubGlobal('window', { location: { origin: 'http://localhost' } });
});

afterEach(() => vi.unstubAllGlobals());

it.each(['Admin', 'Student', undefined] as const)('刷新后保留角色 %s，兼容旧会话', (role) => {
  const token = `header.${btoa(JSON.stringify({ exp: Math.floor(Date.now() / 1000) + 3600 }))}.signature`;
  writeStoredSession({ userId: 'u', nickname: '用户', email: 'user@example.test', token, role });
  expect(readStoredSession()?.role).toBe(role);
});
