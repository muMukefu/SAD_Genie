import { describe, expect, it } from 'vitest';
import {
  buildTermOptions,
  firstConflictWeek,
  hasUsableBoard,
  isScheduleActiveInWeek,
  parseCustomWeeks,
  semesterLabel,
  normalizeSemester,
  termKey,
} from './weeks';

const base = {
  startWeek: 3,
  endWeek: 12,
  weekPattern: 'Every' as const,
  customWeeks: null,
};

describe('周次过滤', () => {
  it('先看闭区间', () => {
    expect(isScheduleActiveInWeek(base, 2)).toBe(false);
    expect(isScheduleActiveInWeek(base, 3)).toBe(true);
    expect(isScheduleActiveInWeek(base, 12)).toBe(true);
    expect(isScheduleActiveInWeek(base, 13)).toBe(false);
  });

  it('单双周', () => {
    expect(isScheduleActiveInWeek({ ...base, weekPattern: 'Odd' }, 3)).toBe(true);
    expect(isScheduleActiveInWeek({ ...base, weekPattern: 'Odd' }, 4)).toBe(false);
    expect(isScheduleActiveInWeek({ ...base, weekPattern: 'Even' }, 4)).toBe(true);
    expect(isScheduleActiveInWeek({ ...base, weekPattern: 'Even' }, 5)).toBe(false);
  });

  it('自定义周支持逗号与中文逗号', () => {
    const schedule = { ...base, weekPattern: 'Custom' as const, customWeeks: '3, 5，9' };
    expect(parseCustomWeeks(schedule.customWeeks)).toEqual([3, 5, 9]);
    expect(isScheduleActiveInWeek(schedule, 5)).toBe(true);
    expect(isScheduleActiveInWeek(schedule, 6)).toBe(false);
  });
});

describe('学期与板块', () => {
  it('兼容数字与中文学期写法', () => {
    expect(normalizeSemester(' 第一学期 ')).toBe('1');
    expect(normalizeSemester('02')).toBe('2');
    expect(normalizeSemester('第3学期')).toBe('3');
    expect(termKey('2026-2027', '第一学期')).toBe(JSON.stringify(['2026-2027', '1']));
    expect(semesterLabel('1')).toBe('第一学期');
    expect(semesterLabel('第一学期')).toBe('第一学期');
    expect(semesterLabel('暑期学期')).toBe('暑期学期');
    const courses = [
      { academicYear: '2026-2027', semester: '1' },
      { academicYear: ' 2026-2027 ', semester: ' 第一学期 ' },
      { academicYear: '2026-2027', semester: '第二学期' },
      { academicYear: '2025-2026', semester: '1' },
    ];
    const options = buildTermOptions(courses);
    const firstTerm = options.find((option) => option.key === termKey('2026-2027', '1'));
    expect(options).toHaveLength(3);
    expect(firstTerm?.label).toBe('2026-2027 · 第一学期');
    expect(courses.filter((course) => termKey(course.academicYear, course.semester) === firstTerm?.key))
      .toEqual(courses.slice(0, 2));
  });

  it('只有已确认且 boardId 有效时可用板块', () => {
    expect(hasUsableBoard({ status: 'Pending', boardId: '00000000-0000-0000-0000-000000000000' })).toBe(false);
    expect(hasUsableBoard({ status: 'Confirmed', boardId: '00000000-0000-0000-0000-000000000000' })).toBe(false);
    expect(hasUsableBoard({ status: 'Confirmed', boardId: 'b1' })).toBe(true);
  });
});

describe('全周排课冲突', () => {
  const slot = { ...base, dayOfWeek: 1, startPeriod: 1, endPeriod: 2, classroom: null };
  it('跨周且节次边界重叠', () => {
    expect(firstConflictWeek(slot, { ...slot, startPeriod: 2, startWeek: 12 })).toBe(12);
  });
  it('单双周错开、不同星期、相邻节次不冲突', () => {
    expect(firstConflictWeek({ ...slot, weekPattern: 'Odd' }, { ...slot, weekPattern: 'Even' })).toBeNull();
    expect(firstConflictWeek(slot, { ...slot, dayOfWeek: 2 })).toBeNull();
    expect(firstConflictWeek(slot, { ...slot, startPeriod: 3, endPeriod: 4 })).toBeNull();
  });
  it('自定义周只比较实际共同生效的周次', () => {
    expect(firstConflictWeek({ ...slot, weekPattern: 'Custom', customWeeks: '3,9,12' },
      { ...slot, weekPattern: 'Custom', customWeeks: '5,12' })).toBe(12);
  });
});
