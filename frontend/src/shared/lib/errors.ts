import { ApiError } from '../../api/client';

/** 读取后端字段校验错误（字段名大小写不敏感）。 */
export function fieldError(error: unknown, field: string): string | undefined {
  if (!(error instanceof ApiError)) return undefined;
  const key = Object.keys(error.fieldErrors).find((name) => name.toLowerCase() === field.toLowerCase());
  if (!key) return undefined;
  return error.fieldErrors[key]?.[0];
}

export function errorMessage(error: unknown): string | undefined {
  if (!error) return undefined;
  return error instanceof Error ? error.message : '操作失败，请稍后重试';
}
