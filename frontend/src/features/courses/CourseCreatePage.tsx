import type { WeekScheduleInput } from '../../api/types';
import { ScheduleFormDialog } from './ScheduleFormDialog';
import { firstConflictWeek, normalizeSemester, scheduleWeekLabel } from '../../shared/lib/weeks';
import { formatPeriodLabel, weekdayLabel } from '../../shared/lib/periods';
import { invalidateCourseData } from './invalidateCourses';
import { useState, type FormEvent } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { coursesApi } from '../../api/courses';
import { ApiError } from '../../api/client';
import { Button } from '../../shared/components/Button';
import { FormField, Select, TextInput } from '../../shared/components/FormField';
import { PageHeader } from '../../shared/components/PageHeader';
import { errorMessage, fieldError } from '../../shared/lib/errors';
import styles from './courses.module.css';

const SEMESTERS = ['第一学期', '第二学期', '暑期学期'];

export function CourseCreatePage() {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [schedules, setSchedules] = useState<WeekScheduleInput[]>([]);
  const [slot, setSlot] = useState<number | null>(null);
  const [name, setName] = useState('');
  const [code, setCode] = useState('');
  const [teacher, setTeacher] = useState('');
  const [academicYear, setAcademicYear] = useState('2026-2027');
  const [semester, setSemester] = useState(normalizeSemester(SEMESTERS[0]));
  const [firstWeekMonday, setFirstWeekMonday] = useState('');
  const [error, setError] = useState<unknown>(null);

  const version = useQuery({
    queryKey: ['courses', 'version', academicYear.trim(), normalizeSemester(semester)],
    queryFn: () => coursesApi.termVersion(academicYear.trim(), normalizeSemester(semester)),
    enabled: Boolean(academicYear.trim() && semester),
    refetchOnWindowFocus: false,
  });
  const calendar = useQuery({
    queryKey: ['courses', 'calendar', academicYear.trim(), normalizeSemester(semester)],
    queryFn: async () => {
      try { return await coursesApi.termCalendar(academicYear.trim(), normalizeSemester(semester)); }
      catch (err) { if (err instanceof ApiError && err.status === 404) return null; throw err; }
    },
    enabled: Boolean(academicYear.trim() && semester),
    retry: false,
  });
  async function lookup(input: HTMLInputElement) {
    const number = input.value.trim();
    if (!number) return;
    try {
      const info = await coursesApi.lookup(number);
      if (!info || input.value.trim() !== number) return;
      setName(info.name);
      setTeacher(info.teacher ?? '');
      setAcademicYear(info.academicYear);
      setSemester(info.semester);
      if (info.schedules.length) setSchedules(current => current.length ? current : info.schedules);
    } catch (err) { setError(err); }
  }

  const mutation = useMutation({
    mutationFn: () =>
      coursesApi.create({
        schedules,
        name: name.trim(),
        code: code.trim() || null,
        teacher: teacher.trim() || null,
        academicYear: academicYear.trim(),
        semester: normalizeSemester(semester),
        firstWeekMonday: calendar.data ? null : firstWeekMonday,
      }, version.data ?? 0),
    onSuccess: async (course) => {
      await invalidateCourseData(queryClient);
      navigate(`/courses/${course.id}`, { replace: true, state: { justCreated: true } });
    },
    onError: (err) => setError(err),
  });

  function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (mutation.isPending || !schedules.length) return;
    if (!code.trim()) return setError(new Error("请填写课程号"));
    if (calendar.isError) return setError(calendar.error);
    if (!calendar.data && (!firstWeekMonday || new Date(`${firstWeekMonday}T00:00:00Z`).getUTCDay() !== 1))
      return setError(new Error('请填写第一教学周的周一日期'));
    setError(null);
    mutation.mutate();
  }

  return (
    <div className="page">
      <PageHeader
        title="手动新建课程"
        subtitle="创建后为待确认状态，核对信息并确认后才会触发提醒。"
        backTo="/courses"
        backLabel="返回课程列表"
      />

      <form className={`card stack-lg ${styles.formCard}`} onSubmit={handleSubmit} noValidate>
        {error ? (
          <p className="form-error" role="alert">
            {errorMessage(error)}
          </p>
        ) : null}

          <FormField label="课程号" htmlFor="course-code" required hint="输入后自动匹配正式资料" error={fieldError(error, 'code')}>
            <TextInput
              id="course-code" required onBlur={event => void lookup(event.currentTarget)}
              maxLength={50}
              value={code}
              onChange={(event) => setCode(event.target.value)}
              placeholder="例如：CS310"
            />
          </FormField>

        <FormField label="课程名称" htmlFor="course-name" required error={fieldError(error, 'name')}>
          <TextInput
            id="course-name"
            required
            maxLength={100}
            value={name}
            invalid={Boolean(fieldError(error, 'name'))}
            onChange={(event) => setName(event.target.value)}
            placeholder="例如：数据库系统"
          />
        </FormField>

        <div className={styles.filters}>
          <FormField label="学年" htmlFor="course-year" required error={fieldError(error, 'academicYear')}>
            <TextInput
              id="course-year"
              required
              maxLength={20}
              value={academicYear}
              invalid={Boolean(fieldError(error, 'academicYear'))}
              onChange={(event) => setAcademicYear(event.target.value)}
              placeholder="2026-2027"
            />
          </FormField>
          <FormField label="学期" htmlFor="course-semester" required error={fieldError(error, 'semester')}>
            <Select
              id="course-semester"
              required
              value={semester}
              invalid={Boolean(fieldError(error, 'semester'))}
              onChange={(event) => setSemester(event.target.value)}
            >
              {SEMESTERS.map((item) => (
                <option key={item} value={normalizeSemester(item)}>
                  {item}
                </option>
              ))}
            </Select>
          </FormField>
        </div>

        <FormField label="第一教学周周一" htmlFor="course-first-week" hint={calendar.data
          ? `本学期校历已设置：${calendar.data.firstWeekMonday}`
          : '首次手动建课必填，用于把教学周换算成首页日期和课前提醒。'}>
          <TextInput id="course-first-week" type="date" value={calendar.data?.firstWeekMonday ?? firstWeekMonday}
            disabled={Boolean(calendar.data)} onChange={(event) => setFirstWeekMonday(event.target.value)} />
        </FormField>

        <div className={styles.filters}>
          <FormField label="授课教师" htmlFor="course-teacher" hint="选填，最多 50 字符" error={fieldError(error, 'teacher')}>
            <TextInput
              id="course-teacher"
              maxLength={50}
              value={teacher}
              onChange={(event) => setTeacher(event.target.value)}
              placeholder="例如：张老师"
            />
          </FormField>
        </div>

        <section className="stack">
          <div className="row-between">
            <h2 className="section-title">排课安排</h2>
            <Button variant="secondary" size="sm" disabled={mutation.isPending} onClick={() => setSlot(schedules.length)}>
              ＋ 添加排课
            </Button>
          </div>
          {!schedules.length && <p className="small muted">至少添加一条排课。同一门课可安排多个上课时段。</p>}
          {schedules.map((item, index) => (
            <div key={index} className={styles.scheduleRow}>
              <div>
                <strong>{weekdayLabel(item.dayOfWeek)} · {formatPeriodLabel(item.startPeriod, item.endPeriod)}</strong>
                <p className="small muted">{[scheduleWeekLabel(item), item.classroom || '教室待定', item.teacher || teacher].filter(Boolean).join(' · ')}</p>
              </div>
              <div className="row">
                <Button variant="secondary" size="sm" disabled={mutation.isPending} onClick={() => setSlot(index)}>编辑</Button>
                <Button variant="dangerGhost" size="sm" disabled={mutation.isPending}
                  onClick={() => setSchedules(schedules.filter((_, i) => i !== index))}>移除</Button>
              </div>
            </div>
          ))}
        </section>
        <p className="small muted">创建成功后进入课程详情，可核对信息并点击「确认课程」。</p>

        <div className="row">
          <Button type="submit" loading={mutation.isPending} disabled={!schedules.length || !name.trim() || !academicYear.trim() || calendar.isPending}>
            {mutation.isPending ? '创建中…' : '创建课程'}
          </Button>
          <Button variant="secondary" onClick={() => navigate('/courses')} disabled={mutation.isPending}>
            取消
          </Button>
        </div>
      </form>
      {slot !== null && (
        <ScheduleFormDialog
          initial={schedules[slot]}
          courseName={name}
          onSave={async (item) => {
            for (const [i, other] of schedules.entries()) {
              if (i === slot) continue;
              const week = firstConflictWeek(other, item);
              if (week) throw new Error(`第 ${week} 周与第 ${i + 1} 条排课冲突，请调整时间。`);
            }
            const next = [...schedules];
            next[slot] = item;
            setSchedules(next);
          }}
          onClose={() => setSlot(null)}
        />
      )}
    </div>
  );
}
