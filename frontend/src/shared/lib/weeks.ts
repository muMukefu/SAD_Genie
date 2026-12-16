import type { WeekScheduleInput, CourseResponse, CourseScheduleResponse, WeekPattern } from '../../api/types';

export const WEEK_PATTERN_LABELS: Record<WeekPattern, string> = {
  Every: '每周',
  Odd: '单周',
  Even: '双周',
  Custom: '自定义周',
};

export const ZERO_GUID = '00000000-0000-0000-0000-000000000000';

/** 只有已确认且板块 ID 非空/非全零时，课程板块与发帖入口才可用。 */
export function hasUsableBoard(course: Pick<CourseResponse, 'status' | 'boardId'>): boolean {
  return course.status === 'Confirmed' && Boolean(course.boardId) && course.boardId !== ZERO_GUID;
}

export function isValidGuid(value: string | null | undefined): boolean {
  return Boolean(value) && value !== ZERO_GUID;
}

/** 解析逗号/中文逗号/空白分隔的自定义周次，忽略非法值。 */
export function parseCustomWeeks(value: string | null | undefined): number[] {
  if (!value) return [];
  const weeks = new Set<number>();
  for (const part of value.split(/[,，\s]+/)) {
    const week = Number(part);
    if (Number.isInteger(week) && week >= 1 && week <= 60) weeks.add(week);
  }
  return [...weeks].sort((left, right) => left - right);
}

/** 周次过滤：先看闭区间 [startWeek, endWeek]，再应用 Every/Odd/Even/Custom。 */
export function isScheduleActiveInWeek(
  schedule: Pick<CourseScheduleResponse, 'startWeek' | 'endWeek' | 'weekPattern' | 'customWeeks'>,
  week: number,
): boolean {
  if (week < schedule.startWeek || week > schedule.endWeek) return false;
  switch (schedule.weekPattern) {
    case 'Every':
      return true;
    case 'Odd':
      return week % 2 === 1;
    case 'Even':
      return week % 2 === 0;
    case 'Custom':
      return parseCustomWeeks(schedule.customWeeks).includes(week);
    default:
      return false;
  }
}

export interface TermOption {
  key: string;
  academicYear: string;
  semester: string;
  label: string;
}

/** Canonical API semester; preserve unrecognized custom values. */
export function normalizeSemester(semester: string): string {
  const value = semester.trim();
  const aliases: Record<string, string> = {};
  ['一', '二', '三', '四'].forEach((word, index) => {
    const number = String(index + 1);
    for (const alias of [number, `0${number}`, `第${word}学期`, `第${number}学期`, word]) aliases[alias] = number;
  });
  return aliases[value] ?? value;
}

const SEMESTER_ALIASES: Record<string, string> = {
  '1': '第一学期',
  '2': '第二学期',
  '3': '第三学期',
  '4': '第四学期',
  '第一学期': '第一学期',
  '第二学期': '第二学期',
  '第三学期': '第三学期',
  '暑期学期': '暑期学期',
};

/** 将数字学期和历史写法转换成统一的展示名称。 */
export function semesterLabel(semester: string): string {
  const value = normalizeSemester(semester);
  return Object.hasOwn(SEMESTER_ALIASES, value) ? SEMESTER_ALIASES[value] : value;
}

export function termKey(academicYear: string, semester: string): string {
  return JSON.stringify([academicYear.trim(), normalizeSemester(semester)]);
}

export function buildTermOptions(courses: Pick<CourseResponse, 'academicYear' | 'semester'>[]): TermOption[] {
  const map = new Map<string, TermOption>();
  for (const course of courses) {
    const year = course.academicYear.trim();
    const semester = normalizeSemester(course.semester);
    if (!year || !semester) continue;
    const key = termKey(year, semester);
    if (!map.has(key)) {
      map.set(key, { key, academicYear: year, semester, label: `${year} · ${semesterLabel(semester)}` });
    }
  }
  return [...map.values()].sort((left, right) => right.label.localeCompare(left.label, 'zh-CN'));
}

export function scheduleWeekLabel(schedule: WeekScheduleInput): string {
  const base = schedule.startWeek === schedule.endWeek
    ? `第 ${schedule.startWeek} 周`
    : `第 ${schedule.startWeek}–${schedule.endWeek} 周`;
  if (schedule.weekPattern === 'Every') return base;
  if (schedule.weekPattern === 'Custom') {
    const weeks = parseCustomWeeks(schedule.customWeeks);
    return weeks.length > 0 ? `${base}（第 ${weeks.join('、')} 周）` : `${base}（自定义周）`;
  }
  return `${base}（${WEEK_PATTERN_LABELS[schedule.weekPattern]}）`;
}

export function firstConflictWeek(a: WeekScheduleInput, b: WeekScheduleInput): number | null {
  if (a.dayOfWeek !== b.dayOfWeek || a.endPeriod < b.startPeriod || b.endPeriod < a.startPeriod) return null;
  const last = Math.min(a.endWeek, b.endWeek);
  for (let week = Math.max(a.startWeek, b.startWeek); week <= last; week++) {
    if (isScheduleActiveInWeek(a, week) && isScheduleActiveInWeek(b, week)) return week;
  }
  return null;
}
