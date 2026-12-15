import { normalizeSemester, semesterLabel } from '../../shared/lib/weeks';
import { useState, type FormEvent } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Link, useLocation, useNavigate, useParams } from 'react-router-dom';
import { coursesApi } from '../../api/courses';
import { ApiError } from '../../api/client';
import type { CourseScheduleResponse, CourseResponse, UpdateCoursePayload } from '../../api/types';
import { Badge } from '../../shared/components/Badges';
import { Button, buttonClass } from '../../shared/components/Button';
import { ConfirmDialog } from '../../shared/components/ConfirmDialog';
import { ScheduleFormDialog } from './ScheduleFormDialog';
import { FormField, TextInput } from '../../shared/components/FormField';
import { PageHeader } from '../../shared/components/PageHeader';
import { EmptyState, ErrorState, InlineError, LoadingState } from '../../shared/components/States';
import { formatPeriodLabel, formatPeriodTime, weekdayLabel } from '../../shared/lib/periods';
import { COURSE_STATUS_LABELS } from '../../shared/lib/labels';
import { hasUsableBoard, scheduleWeekLabel } from '../../shared/lib/weeks';
import { invalidateCourseData } from './invalidateCourses';
import { TodoCard } from '../todos/TodoCard';
import styles from './courses.module.css';

const EDIT_CODE_MAX_LENGTH = 20;

function CourseEditForm({ course, onDone }: { course: CourseResponse; onDone: () => void }) {
  const queryClient = useQueryClient();
  const [originalCourse] = useState(course);
  const [name, setName] = useState(originalCourse.name);
  const [code, setCode] = useState(originalCourse.code ?? '');
  const [teacher, setTeacher] = useState(originalCourse.teacher ?? '');
  const [academicYear, setAcademicYear] = useState(originalCourse.academicYear);
  const [semester, setSemester] = useState(semesterLabel(originalCourse.semester));
  const [localError, setLocalError] = useState<Error | null>(null);

  const mutation = useMutation({
    mutationFn: (payload: UpdateCoursePayload) => coursesApi.update(course.id, payload),
    onSuccess: async () => {
      await invalidateCourseData(queryClient, course.id);
      onDone();
    },
  });

  function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (mutation.isPending) return;
    if (!name.trim() || !academicYear.trim() || !semester.trim()) {
      setLocalError(new Error('课程名称、学年、学期不能为空'));
      return;
    }
    const payload: UpdateCoursePayload = {};
    if (name.trim() !== originalCourse.name.trim()) payload.name = name.trim();
    if (code.trim() !== (originalCourse.code ?? '').trim()) payload.code = code.trim();
    if (teacher.trim() !== (originalCourse.teacher ?? '').trim()) payload.teacher = teacher.trim();
    if (academicYear.trim() !== originalCourse.academicYear.trim()) payload.academicYear = academicYear.trim();
    if (semester.trim() !== originalCourse.semester.trim()) payload.semester = normalizeSemester(semester);
    if (typeof payload.code === 'string' && payload.code.length > EDIT_CODE_MAX_LENGTH) {
      setLocalError(new Error(`课程代码最多允许 ${EDIT_CODE_MAX_LENGTH} 个字符`));
      return;
    }
    if (Object.keys(payload).length === 0) {
      setLocalError(new Error('没有需要保存的改动'));
      return;
    }
    setLocalError(null);
    mutation.mutate(payload);
  }

  return (
    <form className="card stack-lg" onSubmit={handleSubmit} noValidate>
      <h2 className="section-title">编辑课程信息</h2>
      <InlineError error={localError ?? mutation.error} />

      <FormField label="课程名称" htmlFor="edit-name" required>
        <TextInput
          id="edit-name"
          required
          maxLength={100}
          value={name}
          onChange={(event) => setName(event.target.value)}
        />
      </FormField>

      <div className={styles.filters}>
        <FormField label="学年" htmlFor="edit-year" required hint="最多 9 字符，例如 2026-2027">
          <TextInput
            id="edit-year"
            required
            maxLength={9}
            value={academicYear}
            onChange={(event) => setAcademicYear(event.target.value)}
          />
        </FormField>
        <FormField label="学期" htmlFor="edit-semester" required>
          <TextInput
            id="edit-semester"
            required
            maxLength={20}
            value={semester}
            onChange={(event) => setSemester(event.target.value)}
          />
        </FormField>
      </div>

      <div className={styles.filters}>
        <FormField label="课程代码" htmlFor="edit-code" hint={`修改时最多 ${EDIT_CODE_MAX_LENGTH} 个字符，留空表示清空`}>
          <TextInput
            id="edit-code"
            maxLength={EDIT_CODE_MAX_LENGTH}
            value={code}
            onChange={(event) => setCode(event.target.value)}
          />
        </FormField>
        <FormField label="授课教师" htmlFor="edit-teacher" hint="留空表示清空">
          <TextInput
            id="edit-teacher"
            maxLength={100}
            value={teacher}
            onChange={(event) => setTeacher(event.target.value)}
          />
        </FormField>
      </div>

      <p className="small muted">只提交发生改动的字段；把教师或课程代码清空会传空字符串。</p>

      <div className="row">
        <Button type="submit" loading={mutation.isPending}>
          保存修改
        </Button>
        <Button variant="secondary" onClick={onDone} disabled={mutation.isPending}>
          取消
        </Button>
      </div>
    </form>
  );
}

export function CourseDetailPage() {
  const { courseId = '' } = useParams();
  const location = useLocation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [editing, setEditing] = useState(false);
  const [confirmDelete, setConfirmDelete] = useState(false);
  const [removeNotice, setRemoveNotice] = useState<string | null>(null);
  const [slot, setSlot] = useState<CourseScheduleResponse | 'new' | null>(null);
  const [deleting, setDeleting] = useState<CourseScheduleResponse | null>(null);
  const deleteSlot = useMutation({
    mutationFn: (id: string) => coursesApi.deleteSchedule(courseId, id),
    onSettled: async () => {
      setDeleting(null);
      await invalidateCourseData(queryClient, courseId);
    },
  });
  const justCreated = Boolean((location.state as { justCreated?: boolean } | null)?.justCreated);

  const courses = useQuery({ queryKey: ['courses'], queryFn: ({ signal }) => coursesApi.list(signal) });
  const course = courses.data?.find((item) => item.id === courseId);

  const schedule = useQuery({
    queryKey: ['courseSchedule', courseId],
    queryFn: ({ signal }) => coursesApi.schedule(courseId, signal),
    enabled: Boolean(courseId) && Boolean(course),
  });

  const events = useQuery({
    queryKey: ['courseEvents', courseId],
    queryFn: ({ signal }) => coursesApi.events(courseId, undefined, signal),
    enabled: Boolean(courseId) && Boolean(course),
  });

  const confirm = useMutation({
    mutationFn: () => coursesApi.confirm(courseId),
    onSuccess: async () => {
      await invalidateCourseData(queryClient);
    },
  });

  const remove = useMutation({
    mutationFn: () => coursesApi.remove(courseId),
    onSuccess: async () => {
      await invalidateCourseData(queryClient);
      navigate('/courses', { replace: true });
    },
    onError: async (error) => {
      setConfirmDelete(false);
      if (error instanceof ApiError && error.status === 404) {
        setRemoveNotice('课程已不存在或当前账号已退出，已刷新课程列表。');
        await invalidateCourseData(queryClient);
      }
    },
  });

  if (courses.isPending) {
    return (
      <div className="page">
        <PageHeader title="课程详情" backTo="/courses" backLabel="返回课程列表" />
        <LoadingState label="正在加载课程…" />
      </div>
    );
  }

  if (courses.isError) {
    return (
      <div className="page">
        <PageHeader title="课程详情" backTo="/courses" backLabel="返回课程列表" />
        <ErrorState error={courses.error} onRetry={() => void courses.refetch()} />
      </div>
    );
  }

  if (!course) {
    return (
      <div className="page">
        <PageHeader title="课程详情" backTo="/courses" backLabel="返回课程列表" />
        <EmptyState
          title="课程不存在或已退出"
          description="课程可能已被删除，或当前账号不在选课名单内。"
          action={
            <Link className={buttonClass('secondary', 'sm')} to="/courses">
              返回课程列表
            </Link>
          }
        />
      </div>
    );
  }

  const boardReady = hasUsableBoard(course);

  return (
    <div className="page">
      <PageHeader
        title={course.name}
        subtitle={`${course.academicYear} · ${semesterLabel(course.semester)}`}
        backTo="/courses"
        backLabel="返回课程列表"
        actions={
          <>
            <Link className={buttonClass('secondary', 'sm')} to="/courses/timetable">
              周课表
            </Link>
            {boardReady ? (
              <Link className={buttonClass('primary', 'sm')} to={`/boards/${course.boardId}`}>
                进入课程板块
              </Link>
            ) : null}
          </>
        }
      />

      {justCreated ? (
        <div className={`card ${styles.notice}`} role="status">
          <strong>已加入课程，请核对后确认。</strong>
          <span className="small muted">
            {course.status === 'Pending' ? '确认后会生成课程板块并开放提醒。' : '课程已确认，可直接使用板块。'}
          </span>
        </div>
      ) : null}

      <div className="row">
        <Badge tone={course.status === 'Confirmed' ? 'success' : 'defense'}>
          {COURSE_STATUS_LABELS[course.status]}
        </Badge>
        {course.code ? <span className="small muted">课程代码 {course.code}</span> : null}
        {course.teacher ? <span className="small muted">教师 {course.teacher}</span> : null}
        {!course.code && !course.teacher ? <span className="small muted">未填写课程代码与教师</span> : null}
      </div>

      <div className="row">
        {course.status === 'Pending' ? (
          <Button onClick={() => confirm.mutate()} loading={confirm.isPending}>
            确认课程
          </Button>
        ) : null}
        {!editing ? (
          <Button variant="secondary" onClick={() => setEditing(true)}>
            编辑信息
          </Button>
        ) : null}
        <Button variant="dangerGhost" onClick={() => setConfirmDelete(true)}>
          退课
        </Button>
      </div>

      <InlineError error={confirm.error} />
      <InlineError error={remove.error} />
      {removeNotice ? (
        <div className="card row-between" role="alert">
          <span className="small">{removeNotice}</span>
          <Link className={buttonClass('secondary', 'sm')} to="/courses">
            返回课程列表
          </Link>
        </div>
      ) : null}

      {editing ? <CourseEditForm key={course.id} course={course} onDone={() => setEditing(false)} /> : null}

      <section className="card stack">
        <div className="row-between">
          <h2 className="section-title">排课</h2>
          <div className="row" style={{ alignItems: 'center' }}>
            <Button variant="secondary" size="sm" onClick={() => setSlot('new')}>
              添加排课
            </Button>
            <Link className="small" to="/courses/timetable">
              在周课表中查看 →
            </Link>
          </div>
        </div>
        {course.status === 'Pending' ? (
          <p className="small muted">课程待确认，确认后板块与提醒才会生效；排课可先行核对。</p>
        ) : null}
        <InlineError error={deleteSlot.error} />
        {schedule.isPending ? <LoadingState label="正在加载排课…" /> : null}
        {schedule.isError ? (
          <ErrorState error={schedule.error} onRetry={() => void schedule.refetch()} />
        ) : null}
        {schedule.isSuccess && schedule.data.length === 0 ? (
          <EmptyState
            title={course.status === 'Pending' ? '待确认，暂无排课' : '已确认，但暂无排课'}
            description="可手动录入排课，或通过 ICS / 教务导入整份课表。"
            action={
              <div className="row">
                <Button variant="primary" size="sm" onClick={() => setSlot('new')}>
                  手动添加排课
                </Button>
                <Link className={buttonClass('secondary', 'sm')} to="/courses/import">
                  去导入课表
                </Link>
              </div>
            }
          />
        ) : null}
        {schedule.isSuccess && schedule.data.length > 0 ? (
          <div className="stack" style={{ gap: 8 }}>
            {schedule.data.map((item) => (
              <div key={item.id} className={styles.scheduleRow}>
                <div className="stack" style={{ gap: 2 }}>
                  <span className="strong">
                    {weekdayLabel(item.dayOfWeek)} · {formatPeriodLabel(item.startPeriod, item.endPeriod)}
                  </span>
                  <span className="small muted">
                    {formatPeriodTime(item.startPeriod, item.endPeriod)} · {scheduleWeekLabel(item)}
                  </span>
                </div>
                <span className="small">{item.classroom ?? '教室待定'}</span>
                <div className="row">
                  <Button variant="secondary" size="sm" onClick={() => setSlot(item)}>编辑排课</Button>
                  <Button variant="dangerGhost" size="sm" onClick={() => setDeleting(item)}>删除排课</Button>
                </div>
              </div>
            ))}
          </div>
        ) : null}
      </section>

      <section className="stack">
        <div className="row-between">
          <h2 className="section-title">课程待办</h2>
          <Link className="small" to="/todos">
            全部待办 →
          </Link>
        </div>
        {events.isPending ? <LoadingState label="正在加载课程待办…" /> : null}
        {events.isError ? <ErrorState error={events.error} onRetry={() => void events.refetch()} /> : null}
        {events.isSuccess && events.data.length === 0 ? (
          <EmptyState title="暂无课程事件" description="老师发布的作业、考试等会显示在这里。" />
        ) : null}
        {events.isSuccess
          ? events.data.map((todo) => <TodoCard key={todo.id} todo={todo} />)
          : null}
      </section>

      <ConfirmDialog
        open={confirmDelete}
        title="退出这门课程？"
        description="退课后课程会从你的个人课表移除；如果你是最后一名成员，课程及板块内容也会被清理。"
        confirmLabel="确认退课"
        danger
        busy={remove.isPending}
        onConfirm={() => remove.mutate()}
        onCancel={() => setConfirmDelete(false)}
      />

      <ConfirmDialog
        open={!!deleting}
        title="删除这条排课？"
        description={deleting ? `${course.name} · ${weekdayLabel(deleting.dayOfWeek)} · ${formatPeriodLabel(deleting.startPeriod, deleting.endPeriod)} · ${scheduleWeekLabel(deleting)}。课程本身会保留。` : ''}
        confirmLabel="确认删除"
        danger
        busy={deleteSlot.isPending}
        onConfirm={() => deleting && deleteSlot.mutate(deleting.id)}
        onCancel={() => setDeleting(null)}
      />
      {slot && (
        <ScheduleFormDialog
          initial={slot === 'new' ? undefined : slot}
          courseName={course.name}
          onSave={async (item) => {
            if (slot === 'new') await coursesApi.addSchedule(courseId, item);
            else await coursesApi.updateSchedule(courseId, slot.id, item);
            await invalidateCourseData(queryClient, courseId);
          }}
          onClose={() => setSlot(null)}
        />
      )}
    </div>
  );
}
