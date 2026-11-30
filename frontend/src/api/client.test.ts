import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError, normalizeErrorBody, request } from './client';

type Handler = () => { events: string[] };

function stubBrowser(): Handler {
  const events: string[] = [];
  const store: Record<string, string> = {
    'genie.session': JSON.stringify({ token: 'token', userId: 'u1', email: 'a@b.com', nickname: 'tester' }),
  };
  vi.stubGlobal('window', {
    location: { origin: 'http://localhost:5173' },
    dispatchEvent: (event: Event) => {
      events.push(event.type);
      return true;
    },
  });
  vi.stubGlobal('sessionStorage', {
    getItem: (key: string) => store[key] ?? null,
    setItem: (key: string, value: string) => {
      store[key] = value;
    },
    removeItem: (key: string) => {
      delete store[key];
    },
  });
  return () => ({ events });
}

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('request 的 401 语义', () => {
  it('论坛业务 401 不触发全局登出', async () => {
    const read = stubBrowser();
    vi.stubGlobal(
      'fetch',
      vi.fn(async () =>
        new Response(JSON.stringify({ title: '未授权', detail: '请先加入该课程', status: 401 }), {
          status: 401,
          headers: { 'Content-Type': 'application/problem+json' },
        }),
      ),
    );

    await expect(request('/boards/1/posts')).rejects.toMatchObject({ status: 401, message: '请先加入该课程' });
    expect(read().events).not.toContain('genie:unauthorized');
  });

  it('无响应体的 401 触发登出', async () => {
    const read = stubBrowser();
    vi.stubGlobal('fetch', vi.fn(async () => new Response(null, { status: 401 })));

    await expect(request('/courses')).rejects.toBeInstanceOf(ApiError);
    expect(read().events).toContain('genie:unauthorized');
  });

  it('204 视为空响应', async () => {
    stubBrowser();
    vi.stubGlobal('fetch', vi.fn(async () => new Response(null, { status: 204 })));
    await expect(request('/events/1/complete', { method: 'POST' })).resolves.toBeUndefined();
  });
});

describe('normalizeErrorBody', () => {
  it('读取 ProblemDetails.detail', () => {
    const error = normalizeErrorBody(400, { status: 400, title: '请求无法处理', detail: '只能为已加入的课程创建事件' });
    expect(error).toBeInstanceOf(ApiError);
    expect(error.message).toBe('只能为已加入的课程创建事件');
    expect(error.status).toBe(400);
  });

  it('优先展示字段校验错误并保留 errors', () => {
    const error = normalizeErrorBody(400, {
      title: 'One or more validation errors occurred.',
      errors: { Title: ['标题不能为空'], DueTime: ['开始时间和截止时间至少填写一个'] },
    });
    expect(error.message).toBe('标题不能为空');
    expect(error.fieldErrors.DueTime).toEqual(['开始时间和截止时间至少填写一个']);
  });

  it('读取 message 字段', () => {
    expect(normalizeErrorBody(409, { message: '该邮箱已注册' }).message).toBe('该邮箱已注册');
  });

  it('空响应体回退到状态码文案', () => {
    expect(normalizeErrorBody(401, null).message).toBe('请求失败（401）');
  });

  it('纯文本响应体作为消息', () => {
    expect(normalizeErrorBody(500, '请求处理失败，请稍后重试').message).toBe('请求处理失败，请稍后重试');
  });
});
