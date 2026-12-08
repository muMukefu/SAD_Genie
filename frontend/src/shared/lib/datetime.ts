// 校区时区为 Asia/Shanghai（固定 +08:00，无夏令时）。
export const SHANGHAI_OFFSET_MINUTES = 480;
const SHANGHAI_OFFSET_MS = SHANGHAI_OFFSET_MINUTES * 60 * 1000;
const DAY_MS = 24 * 60 * 60 * 1000;

const dateTimeFormatter = new Intl.DateTimeFormat('zh-CN', {
  timeZone: 'Asia/Shanghai',
  year: 'numeric',
  month: '2-digit',
  day: '2-digit',
  hour: '2-digit',
  minute: '2-digit',
  hour12: false,
});

const dateFormatter = new Intl.DateTimeFormat('zh-CN', {
  timeZone: 'Asia/Shanghai',
  year: 'numeric',
  month: '2-digit',
  day: '2-digit',
});

function pad(value: number): string {
  return String(value).padStart(2, '0');
}

export function formatDateTime(iso: string | null | undefined): string {
  if (!iso) return '未设置';
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return '时间无效';
  return dateTimeFormatter.format(date).replace(/\//g, '-');
}

export function formatDate(iso: string | null | undefined): string {
  if (!iso) return '未设置';
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return '时间无效';
  return dateFormatter.format(date).replace(/\//g, '-');
}

export function formatDateTimeWithWeekday(iso: string | null | undefined): string {
  if (!iso) return '未设置';
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return '时间无效';
  const weekday = new Intl.DateTimeFormat('zh-CN', { timeZone: 'Asia/Shanghai', weekday: 'short' }).format(date);
  return `${formatDateTime(iso)}（${weekday}）`;
}

/** 把 ISO 时间转换为上海时区下 datetime-local 输入框可用的值。 */
export function toDateTimeInputValue(iso: string | null | undefined): string {
  if (!iso) return '';
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return '';
  const shifted = new Date(date.getTime() + SHANGHAI_OFFSET_MS);
  return `${shifted.getUTCFullYear()}-${pad(shifted.getUTCMonth() + 1)}-${pad(shifted.getUTCDate())}T${pad(
    shifted.getUTCHours(),
  )}:${pad(shifted.getUTCMinutes())}`;
}

/** 把本地输入按校区时区（+08:00）序列化为带偏移的 ISO 8601。 */
export function fromDateTimeInputValue(value: string): string | null {
  const trimmed = value.trim();
  if (!trimmed) return null;
  const withSeconds = trimmed.length === 16 ? `${trimmed}:00` : trimmed;
  return `${withSeconds}+08:00`;
}

export function isDueWithin(iso: string | null | undefined, minutes: number, nowMs = Date.now()): boolean {
  if (!iso) return false;
  const time = new Date(iso).getTime();
  if (Number.isNaN(time)) return false;
  return time >= nowMs && time <= nowMs + minutes * 60 * 1000;
}

export function isOverdue(iso: string | null | undefined, nowMs = Date.now()): boolean {
  if (!iso) return false;
  const time = new Date(iso).getTime();
  return !Number.isNaN(time) && time < nowMs;
}

/** 首页未来 7 天窗口：[now, now + 7 天) 半开区间。 */
export function sevenDayWindow(nowMs = Date.now()): { from: string; to: string } {
  return {
    from: new Date(nowMs).toISOString(),
    to: new Date(nowMs + 7 * DAY_MS).toISOString(),
  };
}

export function isWithinHalfOpenWindow(iso: string | null | undefined, fromMs: number, toMs: number): boolean {
  if (!iso) return false;
  const time = new Date(iso).getTime();
  if (Number.isNaN(time)) return false;
  return time >= fromMs && time < toMs;
}

export function formatOffsetMinutes(minutes: number): string {
  if (minutes <= 0) return '截止时';
  if (minutes % 1440 === 0) return `${minutes / 1440} 天`;
  if (minutes % 60 === 0) return `${minutes / 60} 小时`;
  return `${minutes} 分钟`;
}
