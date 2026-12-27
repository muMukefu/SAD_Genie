import { readFileSync } from 'node:fs';
import { runInNewContext } from 'node:vm';
import { expect, it, vi } from 'vitest';

it('首次安装预缓存入口脚本和样式，断网导航回退到应用壳，API 不回退', async () => {
  const origin = 'https://example.test';
  const handlers = new Map<string, (event: unknown) => void>();
  const addAll = vi.fn();
  const match = vi.fn().mockResolvedValue('shell');
  const fetch = vi.fn().mockResolvedValueOnce({
    ok: true,
    json: async () => ({
      'index.html': { file: 'assets/main.js', css: ['assets/main.css'] },
      'page.tsx': { file: 'assets/page.js', css: ['assets/main.css'] },
    }),
  }).mockRejectedValue(new Error('offline'));
  runInNewContext(readFileSync('public/sw.js', 'utf8'), {
    URL, fetch, caches: { open: async () => ({ addAll }), match },
    self: { location: { origin }, addEventListener: handlers.set.bind(handlers) },
  });
  let ready: Promise<void> | undefined;
  handlers.get('install')!({ waitUntil: (p: Promise<void>) => { ready = p; } });
  await ready;
  expect(fetch).toHaveBeenCalledWith('/shell-assets.json', { cache: 'no-store' });
  expect(addAll).toHaveBeenCalledWith(expect.arrayContaining([
    '/index.html', '/assets/main.js', '/assets/main.css', '/assets/page.js',
  ]));
  const respondWith = vi.fn();
  const navigate = (path: string) => handlers.get('fetch')!({
    request: { method: 'GET', mode: 'navigate', url: origin + path }, respondWith,
  });
  navigate('/api/posts');
  expect(respondWith).not.toHaveBeenCalled();
  navigate('/home');
  await expect(respondWith.mock.calls[0][0]).resolves.toBe('shell');
  expect(match).toHaveBeenCalledWith('/index.html');
});
