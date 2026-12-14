import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { readStoredSession, writeStoredSession } from '../shared/lib/sessionStorage';
import { adminApi } from './admin';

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

it('按页查询复核队列，用回答 ID 提交决定，并保留重复处理的 404', async () => {
  const fetchMock = vi.fn()
    .mockResolvedValueOnce(Response.json({ items: [{ commentId: 'answer', postId: 'post' }], total: 11, page: 2, pageSize: 10 }))
    .mockResolvedValueOnce(new Response(null, { status: 204 }))
    .mockResolvedValueOnce(new Response(null, { status: 404 }));
  vi.stubGlobal('fetch', fetchMock);
  const { items: [item] } = await adminApi.queue(2);
  expect(fetchMock).toHaveBeenCalledWith('/api/admin/review-queue?page=2&pageSize=10', expect.objectContaining({ method: 'GET' }));
  await adminApi.review({ item, decision: 'pass' });
  expect(fetchMock).toHaveBeenCalledWith('/api/admin/reviews/answer/pass', expect.objectContaining({ method: 'POST' }));
  await expect(adminApi.review({ item, decision: 'reject' })).rejects.toMatchObject({ status: 404 });
  expect(fetchMock).toHaveBeenCalledWith('/api/admin/reviews/answer/reject', expect.objectContaining({ method: 'POST' }));
});
