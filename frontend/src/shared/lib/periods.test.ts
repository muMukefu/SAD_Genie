import { describe, expect, it } from 'vitest';
import { formatPeriodLabel, formatPeriodTime, periodSlot, weekdayLabel } from './periods';

describe('节次表', () => {
  it('节次映射到具体时间', () => {
    expect(periodSlot(1)).toEqual({ period: 1, start: '08:00', end: '08:45' });
    expect(periodSlot(99)).toBeNull();
  });

  it('连续节次展示起止时间（同济节次表）', () => {
    expect(formatPeriodLabel(1, 2)).toBe('第 1–2 节');
    expect(formatPeriodLabel(3, 3)).toBe('第 3 节');
    expect(formatPeriodTime(1, 2)).toBe('08:00–09:35');
    expect(formatPeriodTime(1, 99)).toBe('时间待配置');
  });

  it('星期标签', () => {
    expect(weekdayLabel(1)).toBe('周一');
    expect(weekdayLabel(7)).toBe('周日');
  });
});
