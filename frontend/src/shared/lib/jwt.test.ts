import { describe, expect, it } from 'vitest';
import { decodeJwtPayload, isTokenExpired } from './jwt';

function makeToken(payload: Record<string, unknown>): string {
  const encoded = btoa(JSON.stringify(payload)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return `header.${encoded}.signature`;
}

describe('jwt', () => {
  it('解析 payload', () => {
    const token = makeToken({ sub: 'user-1', exp: 2000000000 });
    expect(decodeJwtPayload(token)?.sub).toBe('user-1');
  });

  it('过期时间早于当前时间时判定过期', () => {
    const token = makeToken({ exp: 1_000 });
    expect(isTokenExpired(token, 0, 2_000_000)).toBe(true);
  });

  it('未到期时判定有效', () => {
    const token = makeToken({ exp: 1_000 });
    expect(isTokenExpired(token, 30, 900_000)).toBe(false);
  });

  it('缺少 exp 或格式非法时判定过期', () => {
    expect(isTokenExpired(makeToken({ sub: 'x' }))).toBe(true);
    expect(isTokenExpired('not-a-token')).toBe(true);
  });
});
