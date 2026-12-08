export interface PeriodSlot {
  period: number;
  start: string;
  end: string;
}

// 同济大学本科生作息时间表（节次→时间），与后端 TongjiPeriodTable 保持一致。
// 每节 45 分钟，小课间 5 分钟，大课间 25 分钟。
export const PERIOD_SLOTS: PeriodSlot[] = [
  { period: 1, start: '08:00', end: '08:45' },
  { period: 2, start: '08:50', end: '09:35' },
  { period: 3, start: '10:00', end: '10:45' },
  { period: 4, start: '10:50', end: '11:35' },
  { period: 5, start: '13:30', end: '14:15' },
  { period: 6, start: '14:20', end: '15:05' },
  { period: 7, start: '15:30', end: '16:15' },
  { period: 8, start: '16:20', end: '17:05' },
  { period: 9, start: '18:30', end: '19:15' },
  { period: 10, start: '19:20', end: '20:05' },
  { period: 11, start: '20:10', end: '20:55' },
];

export const MAX_PERIOD = PERIOD_SLOTS.length;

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

export function periodTimeLabel(period: number): string {
  const slot = periodSlot(period);
  return slot ? `${slot.start}–${slot.end}` : '待配置';
}

export function weekdayLabel(dayOfWeek: number): string {
  const labels = ['周一', '周二', '周三', '周四', '周五', '周六', '周日'];
  return labels[dayOfWeek - 1] ?? `第 ${dayOfWeek} 天`;
}

export const WEEKDAYS = [1, 2, 3, 4, 5, 6, 7] as const;
