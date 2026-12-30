import { Capacitor } from '@capacitor/core';
import type { AuthResponse } from './types';

const BASE_URL = (import.meta.env.VITE_API_BASE_URL as string | undefined)?.replace(/\/$/, '')
  || (Capacitor.isNativePlatform() ? 'http://127.0.0.1:5220/api' : '/api');
const SESSION_STORAGE_KEY = 'genie.session';
const UNAUTHORIZED_EVENT = 'genie:unauthorized';

export type ApiErrorKind = 'network' | 'http' | 'parse';

export interface ProblemDetailsLike {
  status?: number;
  title?: string;
  detail?: string;
  message?: string;
  errors?: Record<string, string[]>;
}

export class ApiError extends Error {
  readonly kind: ApiErrorKind;
  readonly status: number;
  readonly fieldErrors: Record<string, string[]>;

  constructor(kind: ApiErrorKind, message: string, status = 0, fieldErrors: Record<string, string[]> = {}) {
    super(message);
    this.name = 'ApiError';
    this.kind = kind;
    this.status = status;
    this.fieldErrors = fieldErrors;
  }
}

/**
 * 把后端 ProblemDetails / { message } / 字段 errors / 空响应体归一化为可读错误。
 */
export function normalizeErrorBody(status: number, body: unknown): ApiError {
  if (body == null) {
    return new ApiError('http', `请求失败（${status}）`, status);
  }

  if (typeof body === 'string') {
    const text = body.trim();
    return new ApiError('http', text || `请求失败（${status}）`, status);
  }

  if (typeof body !== 'object') {
    return new ApiError('http', `请求失败（${status}）`, status);
  }

  const problem = body as ProblemDetailsLike;
  const fieldErrors: Record<string, string[]> = {};
  if (problem.errors && typeof problem.errors === 'object') {
    for (const [field, messages] of Object.entries(problem.errors)) {
      if (Array.isArray(messages) && messages.length > 0) {
        fieldErrors[field] = messages.filter((message): message is string => typeof message === 'string');
      }
    }
  }

  const firstFieldMessage = Object.values(fieldErrors).flat()[0];
  const message =
    firstFieldMessage ||
    (typeof problem.message === 'string' && problem.message.trim() ? problem.message : '') ||
    (typeof problem.detail === 'string' && problem.detail.trim() ? problem.detail : '') ||
    (typeof problem.title === 'string' && problem.title.trim() ? problem.title : '') ||
    `请求失败（${status}）`;

  return new ApiError('http', message, status, fieldErrors);
}

function readToken(): string | null {
  try {
    const raw = sessionStorage.getItem(SESSION_STORAGE_KEY);
    if (!raw) return null;
    const parsed = JSON.parse(raw) as { token?: unknown };
    return typeof parsed.token === 'string' ? parsed.token : null;
  } catch {
    return null;
  }
}

export interface RequestOptions {
  method?: 'GET' | 'POST' | 'PUT' | 'DELETE';
  body?: unknown;
  query?: Record<string, string | number | boolean | null | undefined>;
  signal?: AbortSignal;
  /** 认证接口失败时不应触发全局登出 */
  skipAuthRedirect?: boolean;
}

function buildUrl(path: string, query?: RequestOptions['query']): string {
  const url = new URL(`${BASE_URL}${path}`, window.location.origin);
  if (query) {
    for (const [key, value] of Object.entries(query)) {
      if (value === undefined || value === null || value === '') continue;
      url.searchParams.set(key, String(value));
    }
  }
  // 相对 base 时保持同源路径；绝对 base 时返回完整地址。
  return url.origin === window.location.origin ? `${url.pathname}${url.search}` : url.toString();
}

/** 业务错误（如论坛 401「请先加入该课程」）会带 detail/message，不应触发全局登出。 */
function hasProblemMessage(payload: unknown): boolean {
  if (!payload || typeof payload !== 'object') return false;
  const problem = payload as ProblemDetailsLike;
  return Boolean(
    (typeof problem.detail === 'string' && problem.detail.trim()) ||
      (typeof problem.message === 'string' && problem.message.trim()) ||
      (problem.errors && Object.keys(problem.errors).length > 0),
  );
}

export async function request<T>(path: string, options: RequestOptions = {}): Promise<T> {
  const { method = 'GET', body, query, signal, skipAuthRedirect = false } = options;
  const isFormData = typeof FormData !== 'undefined' && body instanceof FormData;
  const headers: Record<string, string> = { Accept: 'application/json' };
  // FormData 交给浏览器生成 multipart Content-Type 与 boundary。
  if (body !== undefined && !isFormData) headers['Content-Type'] = 'application/json';

  const token = readToken();
  if (token) headers.Authorization = `Bearer ${token}`;

  let response: Response;
  try {
    response = await fetch(buildUrl(path, query), {
      method,
      headers,
      body: body === undefined ? undefined : isFormData ? (body as FormData) : JSON.stringify(body),
      signal,
    });
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') throw error;
    throw new ApiError('network', '网络连接失败，请检查网络后重试');
  }

  if (response.status === 204) {
    return undefined as T;
  }

  const text = await response.text();
  let payload: unknown = null;
  if (text) {
    try {
      payload = JSON.parse(text) as unknown;
    } catch {
      payload = text;
    }
  }

  if (!response.ok) {
    const authFailure = response.status === 401 && !skipAuthRedirect && token && !hasProblemMessage(payload);
    if (authFailure) {
      window.dispatchEvent(new CustomEvent(UNAUTHORIZED_EVENT));
    }
    throw normalizeErrorBody(response.status, payload);
  }

  return payload as T;
}

type QueryValues = Record<string, string | number | boolean | null | undefined>;

export const api = {
  get: <T>(path: string, query?: QueryValues, signal?: AbortSignal) => request<T>(path, { query, signal }),
  post: <T>(path: string, body?: unknown, query?: QueryValues, signal?: AbortSignal) =>
    request<T>(path, { method: 'POST', body, query, signal }),
  upload: <T>(path: string, formData: FormData, query?: QueryValues, signal?: AbortSignal) =>
    request<T>(path, { method: 'POST', body: formData, query, signal }),
  put: <T>(path: string, body?: unknown) => request<T>(path, { method: 'PUT', body }),
  delete: <T>(path: string) => request<T>(path, { method: 'DELETE' }),
};

export const authApi = {
  guest: () => request<AuthResponse>('/demo/guest', { method: 'POST', skipAuthRedirect: true }),
  login: (email: string, password: string) =>
    request<AuthResponse>('/auth/login', {
      method: 'POST',
      body: { email, password },
      skipAuthRedirect: true,
    }),
  register: (email: string, password: string, nickname: string) =>
    request<AuthResponse>('/auth/register', {
      method: 'POST',
      body: { email, password, nickname },
      skipAuthRedirect: true,
    }),
};

export { SESSION_STORAGE_KEY, UNAUTHORIZED_EVENT };
