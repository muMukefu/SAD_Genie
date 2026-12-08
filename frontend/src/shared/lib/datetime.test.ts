import { describe, expect, it } from 'vitest';
import {
  formatOffsetMinutes,
  fromDateTimeInputValue,
  isWithinHalfOpenWindow,
  sevenDayWindow,
  toDateTimeInputValue,
} from './datetime';

describe('datetime', () => {
  it('本地输入按 +08:00 序列化', () => {
    expect(fromDateTimeInputValue('2026-11-25T23:59')).toBe('2026-11-25T23:59:00+08:00');
    expect(fromDateTimeInputValue('2026-11-25T23:59:30')).toBe('2026-11-25T23:59:30+08:00');
    expect(fromDateTimeInputValue('')).toBeNull();
  });

  it('ISO 时间转换为上海时区输入值', () => {
    expect(toDateTimeInputValue('2026-11-25T23:59:00+08:00')).toBe('2026-11-25T23:59');
    expect(toDateTimeInputValue('2026-11-25T15:59:00Z')).toBe('2026-11-25T23:59');
    expect(toDateTimeInputValue(null)).toBe('');
  });

  it('7 天窗口是半开区间', () => {
    const now = Date.parse('2026-11-01T00:00:00Z');
    const { from, to } = sevenDayWindow(now);
    expect(Date.parse(to) - Date.parse(from)).toBe(7 * 24 * 60 * 60 * 1000);
    expect(isWithinHalfOpenWindow(from, Date.parse(from), Date.parse(to))).toBe(true);
    expect(isWithinHalfOpenWindow(to, Date.parse(from), Date.parse(to))).toBe(false);
  });

  it('提前量可读化', () => {
    expect(formatOffsetMinutes(1440)).toBe('1 天');
    expect(formatOffsetMinutes(120)).toBe('2 小时');
    expect(formatOffsetMinutes(30)).toBe('30 分钟');
    expect(formatOffsetMinutes(0)).toBe('截止时');
  });
});
