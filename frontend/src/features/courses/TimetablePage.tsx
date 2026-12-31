import { useEffect, useMemo, useState, type CSSProperties } from 'react';
import { useQueries, useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { coursesApi } from '../../api/courses';
import type { CourseResponse, CourseScheduleResponse } from '../../api/types';
import { Button, buttonClass } from '../../shared/components/Button';
import { PageHeader } from '../../shared/components/PageHeader';
import { EmptyState, ErrorState, LoadingState } from '../../shared/components/States';
import { Select } from '../../shared/components/FormField';
import {
  MAX_PERIOD,
  WEEKDAYS,
  formatPeriodLabel,
  formatPeriodTime,
  periodTimeLabel,
  weekdayLabel,
} from '../../shared/lib/periods';
import {
  WEEK_PATTERN_LABELS,
  buildTermOptions,
  isScheduleActiveInWeek,
  termKey,
} from '../../shared/lib/weeks';
import styles from './courses.module.css';

const ROW_HEIGHT = 64;

interface Lesson {
  key: string;
  course: CourseResponse;
  schedule: CourseScheduleResponse;
  lane: number;
  laneCount: number;
}

function layoutDay(items: { key: string; course: CourseResponse; schedule: CourseScheduleResponse }[]): Lesson[] {
  const sorted = [...items].sort(
    (left, right) =>
      left.schedule.startPeriod - right.schedule.startPeriod ||
      left.schedule.endPeriod - right.schedule.endPeriod,
  );
  const result: Lesson[] = [];

  // 按重叠簇分组，簇内用贪心分配泳道。
  let currentCluster: typeof sorted = [];
  let currentMaxEnd = -1;
  const clusters: (typeof sorted)[] = [];
  for (const entry of sorted) {
    if (currentCluster.length > 0 && entry.schedule.startPeriod > currentMaxEnd) {
      clusters.push(currentCluster);
      currentCluster = [];
      currentMaxEnd = -1;
    }
    currentCluster.push(entry);
    currentMaxEnd = Math.max(currentMaxEnd, entry.schedule.endPeriod);
  }
  if (currentCluster.length > 0) clusters.push(currentCluster);

  for (const group of clusters) {
    const lanes: { key: string; lane: number }[] = [];
    const ends: number[] = [];
    for (const entry of group) {
      let lane = ends.findIndex((end) => end < entry.schedule.startPeriod);
      if (lane === -1) {
        lane = ends.length;
        ends.push(entry.schedule.endPeriod);
      } else {
        ends[lane] = entry.schedule.endPeriod;
      }
      lanes.push({ key: entry.key, lane });
    }
    const laneCount = ends.length;
    for (const entry of group) {
      const lane = lanes.find((item) => item.key === entry.key)?.lane ?? 0;
      result.push({ ...entry, lane, laneCount });
    }
  }

  return result;
}

export function TimetablePage() {
  const coursesQuery = useQuery({ queryKey: ['courses'], queryFn: ({ signal }) => coursesApi.list(signal) });
  const courses = useMemo(() => coursesQuery.data?.filter(c => c.status === 'Confirmed') ?? [], [coursesQuery.data]);
  const terms = useMemo(() => buildTermOptions(courses), [courses]);
  const [selectedTerm, setSelectedTerm] = useState('');
  const [chosenWeek, setWeek] = useState<number | null>(null);
  const [openedAt] = useState(() => Date.now());
  const term = terms.find((item) => item.key === selectedTerm);
  const calendar = useQuery({
    queryKey: ['courses', 'calendar', term?.academicYear, term?.semester],
    queryFn: ({ signal }) => coursesApi.termCalendar(term!.academicYear, term!.semester, signal),
    enabled: Boolean(term),
    retry: false,
  });

  useEffect(() => {
    if (terms.length > 0 && !terms.some((term) => term.key === selectedTerm)) {
      setSelectedTerm(terms[0].key);
      setWeek(null);
    }
  }, [terms, selectedTerm]);

  const termCourses = useMemo(
    () => courses.filter((course) => termKey(course.academicYear, course.semester) === selectedTerm),
    [courses, selectedTerm],
  );

  const scheduleQueries = useQueries({
    queries: termCourses.map((course) => ({
      queryKey: ['courseSchedule', course.id],
      queryFn: ({ signal }: { signal: AbortSignal }) => coursesApi.schedule(course.id, signal),
      staleTime: 60_000,
    })),
  });

  const schedules = useMemo(() => {
    const map = new Map<string, CourseScheduleResponse[]>();
    termCourses.forEach((course, index) => {
      const data = scheduleQueries[index]?.data;
      if (data) map.set(course.id, data);
    });
    return map;
  }, [termCourses, scheduleQueries]);

  const maxWeek = useMemo(() => {
    let max = 20;
    for (const list of schedules.values()) {
      for (const item of list) max = Math.max(max, item.endWeek);
    }
    return Math.min(30, max);
  }, [schedules]);

  // 与首页日程采用相同的北京时间。手动选周优先，缺少校历时仍可从第 1 周浏览。
  const start = Date.parse(`${calendar.data?.firstWeekMonday}T00:00:00+08:00`);
  const currentWeek = Math.floor((openedAt - start) / (7 * 86400000)) + 1;
  const week = chosenWeek === null
    ? (currentWeek >= 1 && currentWeek <= maxWeek ? currentWeek : 1)
    : Math.min(chosenWeek, maxWeek);

  const lessonsByDay = useMemo(() => {
    const base = new Map<number, { key: string; course: CourseResponse; schedule: CourseScheduleResponse }[]>();
    for (const day of WEEKDAYS) base.set(day, []);
    for (const course of termCourses) {
      for (const schedule of schedules.get(course.id) ?? []) {
        if (!isScheduleActiveInWeek(schedule, week)) continue;
        base.get(schedule.dayOfWeek)?.push({ key: schedule.id, course, schedule });
      }
    }
    const placed = new Map<number, Lesson[]>();
    for (const day of WEEKDAYS) placed.set(day, layoutDay(base.get(day) ?? []));
    return placed;
  }, [termCourses, schedules, week]);

  const hasLessons = WEEKDAYS.some((day) => (lessonsByDay.get(day)?.length ?? 0) > 0);
  const loading = coursesQuery.isPending || scheduleQueries.some((query) => query.isPending);
  const failed = termCourses
    .map((course, index) => ({ course, query: scheduleQueries[index] }))
    .filter((item) => item.query?.isError);

  return (
    <div className="page">
      <PageHeader
        title="周课表"
        subtitle="按学期查看排课，支持单双周与自定义周次；移动端可左右滑动。"
        backTo="/courses"
        backLabel="返回课程列表"
        actions={
          <Link className={buttonClass('secondary', 'sm')} to="/courses/import">
            导入课表
          </Link>
        }
      />

      {coursesQuery.isPending ? <LoadingState label="正在加载课程…" /> : null}
      {coursesQuery.isError ? (
        <ErrorState error={coursesQuery.error} onRetry={() => void coursesQuery.refetch()} />
      ) : null}

      {coursesQuery.isSuccess && terms.length === 0 ? (
        <EmptyState
          title="还没有课程"
          description="先手动建课或导入课表，才能查看周课表。"
          action={
            <div className="row">
              <Link className={buttonClass('primary', 'sm')} to="/courses/new">
                手动新建
              </Link>
              <Link className={buttonClass('secondary', 'sm')} to="/courses/import">
                导入课表
              </Link>
            </div>
          }
        />
      ) : null}

      {terms.length > 0 ? (
        <>
          <div className={styles.weekToolbar}>
            <label className="small muted" htmlFor="timetable-term">
              学期
            </label>
            <Select
              id="timetable-term"
              value={selectedTerm}
              onChange={(event) => {
                setSelectedTerm(event.target.value);
                setWeek(null);
              }}
              className={styles.termSelect}
            >
              {terms.map((term) => (
                <option key={term.key} value={term.key}>
                  {term.label}
                </option>
              ))}
            </Select>

            <div className="row">
              <Button variant="secondary" size="sm" onClick={() => setWeek(Math.max(1, week - 1))} aria-label="上一周">
                ‹
              </Button>
              <span className="small strong">第 {week} 周</span>
              <Button
                variant="secondary"
                size="sm"
                onClick={() => setWeek(Math.min(maxWeek, week + 1))}
                aria-label="下一周"
              >
                ›
              </Button>
            </div>

            <label className="small muted" htmlFor="timetable-week">
              选周
            </label>
            <Select
              id="timetable-week"
              value={week}
              onChange={(event) => setWeek(Number(event.target.value))}
              className={styles.weekSelect}
            >
              {Array.from({ length: maxWeek }, (_, index) => index + 1).map((value) => (
                <option key={value} value={value}>
                  第 {value} 周
                </option>
              ))}
            </Select>
            <span className="small muted">共 {maxWeek} 周</span>
          </div>

          {failed.length > 0 ? (
            <div className="stack" style={{ gap: 8 }}>
              {failed.map(({ course, query }) => (
                <div key={course.id} className={styles.scheduleError} role="alert">
                  <span>
                    「{course.name}」排课加载失败：{query.error instanceof Error ? query.error.message : '未知错误'}
                  </span>
                  <Button size="sm" variant="secondary" onClick={() => void query.refetch()}>
                    重试
                  </Button>
                </div>
              ))}
            </div>
          ) : null}

          {loading && termCourses.length > 0 && schedules.size === 0 ? (
            <LoadingState label="正在加载排课…" />
          ) : null}

          {!loading && !hasLessons ? (
            <EmptyState title={`第 ${week} 周没有课程`} description="切换周次或学期试试，也可以补充导入课表。" />
          ) : null}

          {termCourses.length > 0 && (hasLessons || schedules.size > 0) ? (
            <div className={styles.timetableShell}>
              <div className={styles.timetable}>
                <div className={styles.timetableHead}>节次</div>
                {WEEKDAYS.map((day) => (
                  <div key={day} className={styles.timetableHead}>
                    {weekdayLabel(day)}
                  </div>
                ))}

                <div className={styles.periodColumn}>
                  {Array.from({ length: MAX_PERIOD }, (_, index) => index + 1).map((period) => (
                    <div key={period} className={styles.periodCell} style={{ height: ROW_HEIGHT }}>
                      <span className={styles.periodNo}>第 {period} 节</span>
                      <span>{periodTimeLabel(period)}</span>
                    </div>
                  ))}
                </div>

                {WEEKDAYS.map((day) => (
                  <div
                    key={day}
                    className={styles.dayColumn}
                    style={{ '--row-height': `${ROW_HEIGHT}px`, height: MAX_PERIOD * ROW_HEIGHT } as CSSProperties}
                  >
                    {(lessonsByDay.get(day) ?? []).map((lesson) => {
                      const top = (lesson.schedule.startPeriod - 1) * ROW_HEIGHT + 2;
                      const height = (lesson.schedule.endPeriod - lesson.schedule.startPeriod + 1) * ROW_HEIGHT - 4;
                      const width = 100 / lesson.laneCount;
                      const teacher = lesson.schedule.teacher || lesson.course.teacher;
                      const compact = lesson.schedule.startPeriod === lesson.schedule.endPeriod;
                      const room = lesson.schedule.classroom ?? '教室待定';
                      return (
                        <Link
                          key={lesson.key}
                          to={`/courses/${lesson.course.id}`}
                          className={compact ? `${styles.lessonBlock} ${styles.compactLesson}` : styles.lessonBlock}
                          style={{
                            top,
                            height,
                            left: `calc(${lesson.lane * width}% + 2px)`,
                            width: `calc(${width}% - 4px)`,
                          }}
                          title={`${lesson.course.name} · ${formatPeriodLabel(
                            lesson.schedule.startPeriod,
                            lesson.schedule.endPeriod,
                          )} · ${formatPeriodTime(lesson.schedule.startPeriod, lesson.schedule.endPeriod)} · ${room}${teacher ? ` · ${teacher}` : ''}`}
                        >
                          <span className={styles.lessonName}>{lesson.course.name}</span>
                          {teacher && <span className={styles.lessonMeta}>{teacher}</span>}
                          {!compact && <span className={styles.lessonMeta}>
                            {formatPeriodLabel(lesson.schedule.startPeriod, lesson.schedule.endPeriod)}
                          </span>}
                          <span className={styles.lessonMeta}>{room}</span>
                        </Link>
                      );
                    })}
                  </div>
                ))}
              </div>
            </div>
          ) : null}

          <div className="row small muted">
            {(['Every', 'Odd', 'Even', 'Custom'] as const).map((pattern) => (
              <span key={pattern}>{WEEK_PATTERN_LABELS[pattern]}</span>
            ))}
            <span>· 相邻重叠课程会并排显示</span>
            <span>· 左右滑动查看整周</span>
          </div>
        </>
      ) : null}
    </div>
  );
}
