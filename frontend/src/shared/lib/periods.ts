export interface PeriodSlot {
  period: number;
  start: string;
  end: string;
}

// 节次→时间映射由前端节次表完成（后端 nextClass 只返回节次）。
export const PERIOD_SLOTS: PeriodSlot[] = [
  { period: 1, start: '08:00', end: '08:45' },
  { period: 2, start: '08:55', end: '09:40' },
  { period: 3, start: '10:00', end: '10:45' },
  { period: 4, start: '10:55', end: '11:40' },
  { period: 5, start: '13:30', end: '14:15' },
  { period: 6, start: '14:25', end: '15:10' },
  { period: 7, start: '15:30', end: '16:15' },
  { period: 8, start: '16:25', end: '17:10' },
  { period: 9, start: '18:30', end: '19:15' },
  { period: 10, start: '19:25', end: '20:10' },
  { period: 11, start: '20:20', end: '21:05' },
  { period: 12, start: '21:15', end: '22:00' },
];

export function periodSlot(period: number): PeriodSlot | null {
  return PERIOD_SLOTS.find((slot) => slot.period === period) ?? null;
}

export function formatPeriodLabel(startPeriod: number, endPeriod: number): string {
  return startPeriod === endPeriod ? `第 ${startPeriod} 节` : `第 ${startPeriod}–${endPeriod} 节`;
}

export function formatPeriodTime(startPeriod: number, endPeriod: number): string {
  const start = periodSlot(startPeriod);
  const end = periodSlot(endPeriod);
  if (!start || !end) return '时间待配置';
  return `${start.start}–${end.end}`;
}

export function weekdayLabel(dayOfWeek: number): string {
  const labels = ['周一', '周二', '周三', '周四', '周五', '周六', '周日'];
  return labels[dayOfWeek - 1] ?? `第 ${dayOfWeek} 天`;
}
