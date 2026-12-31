import { useState } from 'react';
import { useSession } from '../../app/session/SessionContext';
import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { homeApi, type AgendaRange } from '../../api/home';
import type { TodoType } from '../../api/types';
import { buttonClass } from '../../shared/components/Button';
import { PriorityBadge, ScopeBadge, TodoStatusBadge, TodoTypeBadge } from '../../shared/components/Badges';
import { ErrorState, LoadingState } from '../../shared/components/States';
import { TODO_TYPE_OPTIONS } from '../../shared/lib/labels';
import { formatPeriodLabel, weekdayLabel } from '../../shared/lib/periods';
import { semesterLabel } from '../../shared/lib/weeks';
import { formatDateTime, isOverdue } from '../../shared/lib/datetime';
import styles from './home.module.css';

const clock = new Intl.DateTimeFormat('zh-CN', {
  timeZone: 'Asia/Shanghai', hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
});

function dayLabel(date: string, weekday: number) {
  return `${date.slice(5).replace('-', '/')} · ${weekdayLabel(weekday)}`;
}

export function HomePage() {
  const { session } = useSession();
  const now = new Date();
  const hour = Number(new Intl.DateTimeFormat('en-GB', { timeZone: 'Asia/Shanghai', hour: '2-digit', hourCycle: 'h23' }).format(now));
  const greeting = hour < 12 ? '上午好' : hour < 18 ? '下午好' : '晚上好';
  const today = new Intl.DateTimeFormat('zh-CN', { timeZone: 'Asia/Shanghai', month: 'long', day: 'numeric', weekday: 'long' }).format(now);
  const [ratio, setRatio] = useState(() => { try { const v = Number(localStorage.getItem('genie-home-ratio-v2') || 50); return Number.isFinite(v) ? Math.max(40, Math.min(60, v)) : 50; } catch { return 50; } });
  const adjust = (v: number) => { setRatio(v); try { localStorage.setItem('genie-home-ratio-v2', String(v)); } catch { /* storage unavailable */ } };
  const [range, setRange] = useState<AgendaRange>(1);
  const [type, setType] = useState<TodoType | ''>('');
  const agenda = useQuery({
    queryKey: ['home', 'agenda', range, type],
    queryFn: ({ signal }) => homeApi.agenda(range, type, signal),
  });
  const data = agenda.data;
  const dayClass = range === 1 ? `${styles.day} ${styles.singleDate}` : styles.day;
  const courseDays = data?.days.filter((day) => day.courses.length) ?? [];
  const todoDays = data?.days.filter((day) => day.todos.length) ?? [];

  return (
    <div className={`page ${styles.homePage}`}>
      <div className={styles.breadcrumb}>工作台 / 首页</div>
      <header className="page-head">
        <div><h1 className="page-title">{greeting}，{session?.nickname || '同学'}</h1><p className="page-subtitle">{today}</p></div>
        <div className={styles.headerActions}>
          <Link className={styles.assistant} to="/genie"><span className={styles.assistantIcon} aria-hidden="true">✦</span> 问问小助手</Link>
          <Link className={buttonClass('primary')} to="/todos/new">＋ 新建待办</Link>
        </div>
      </header>
      <div className="row-between">
        <div className={styles.ranges} role="group" aria-label="日程范围">
          {([1, 3, 7] as const).map((days) => (
            <button key={days} aria-pressed={range === days} onClick={() => setRange(days)}>
              {days === 1 ? '今天' : `未来 ${days} 天`}
            </button>
          ))}
        </div>
        {data && <span className={`small muted ${range === 1 ? styles.singleDate : ''}`}>{data.from}{range > 1 && ` 至 ${data.to}`}</span>}
      </div>
      {agenda.isPending && <LoadingState label="正在加载日程…" />}
      {agenda.isError && <ErrorState error={agenda.error} onRetry={() => void agenda.refetch()} />}
      {data && (
        <div className={styles.columns} style={{ gridTemplateColumns: `minmax(0, ${ratio}fr) 12px minmax(0, ${100-ratio}fr)` }}>
          <section className={`stack ${styles.panel}`} aria-label="课程安排">
            <div className="row-between">
              <h2 className="section-title">{range === 1 ? '今日课程' : '课程安排'}</h2>
              <div className="row"><Link className="small" to="/courses/timetable">周课表 →</Link><button className={styles.expand} type="button" title={ratio === 60 ? '恢复均分' : '放大课程'} aria-label={ratio === 60 ? '恢复均分' : '放大课程'} aria-pressed={ratio === 60} onClick={() => adjust(ratio === 60 ? 50 : 60)}><svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">{ratio === 60 ? <path d="M4 4l7 7m-6 0h6V5m9 15-7-7m6 0h-6v6" /> : <path d="M14 4h6v6m0-6-7 7M10 20H4v-6m0 6 7-7" />}</svg></button></div>
            </div>
            {!!data.missingCalendars.length && (
              <div className="card stack" role="status">
                <p>以下学期缺少校历，暂时无法显示具体上课日期。</p>
                <p className="small muted">{data.missingCalendars.map((term) =>
                  term.replace(/ · ([123])$/, (_, number) => ' · ' + semesterLabel(number))).join('、')}</p>
                <Link to="/courses/import">导入课表补充校历 →</Link>
              </div>
            )}
            {!courseDays.length && !data.missingCalendars.length && (
              <div className={styles.courseEmpty}>
                <svg width="36" height="36" viewBox="0 0 36 36" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
                  <rect x="5" y="8" width="26" height="24" rx="4" />
                  <path d="M5 15h26M12 4v8M24 4v8M12 21h3M21 21h3M12 26h3" />
                </svg>
                <p>{range === 1 ? '今天没有排课' : '这几天没有排课'}</p><Link to="/courses/import">导入课表</Link>
              </div>
            )}
            {courseDays.map((day) => (
              <div className="stack" key={day.date}>
                <h3 className={dayClass}>{dayLabel(day.date, day.dayOfWeek)}</h3>
                {day.courses.map((lesson) => (
                  <Link key={lesson.scheduleId} className={styles.lesson} to={`/courses/${lesson.courseId}`}>
                    <div className={styles.time}>
                      <strong>{clock.format(new Date(lesson.startTime))}</strong>
                      <span className="small muted">{clock.format(new Date(lesson.endTime))}</span>
                    </div>
                    <div>
                      <strong>{lesson.courseName}</strong>
                      <p className="small muted">{[lesson.classroom || '教室待定', lesson.teacher].filter(Boolean).join(' · ')}
                        <span className={styles.lessonPeriod}>{formatPeriodLabel(lesson.startPeriod, lesson.endPeriod)} · 第 {lesson.week} 周</span>
                      </p>
                    </div>
                  </Link>
                ))}
              </div>
            ))}
          </section>
          <div className={styles.splitter} role="separator" aria-label="调整课程与待办宽度" aria-orientation="vertical" aria-valuemin={40} aria-valuemax={60} aria-valuenow={ratio} tabIndex={0}
            onKeyDown={(e) => { if (e.key === 'ArrowLeft' || e.key === 'ArrowRight') { e.preventDefault(); adjust(Math.max(40, Math.min(60, ratio + (e.key === 'ArrowLeft' ? -2 : 2)))); } }}
            onPointerDown={(e) => {
              e.preventDefault();
              const pointerId = e.pointerId;
              const bounds = e.currentTarget.parentElement!.getBoundingClientRect();
              const move = (event: PointerEvent) => {
                if (event.pointerId !== pointerId) return;
                adjust(Math.max(40, Math.min(60, Math.round((event.clientX - bounds.left) / bounds.width * 100))));
              };
              const stop = (event: PointerEvent) => {
                if (event.pointerId !== pointerId) return;
                window.removeEventListener('pointermove', move);
                window.removeEventListener('pointerup', stop);
                window.removeEventListener('pointercancel', stop);
              };
              window.addEventListener('pointermove', move);
              window.addEventListener('pointerup', stop);
              window.addEventListener('pointercancel', stop);
            }} />
          <section className={`stack ${styles.panel}`} aria-label="待办事项">
            <div className="row-between">
              <h2 className="section-title">待办事项</h2>
              <div className="row">
                <select className={styles.filter} aria-label="待办类型" value={type}
                  onChange={(event) => setType(event.target.value as TodoType | '')}>
                  <option value="">全部类型</option>
                  {TODO_TYPE_OPTIONS.map(([value, label]) => <option key={value} value={value}>{label}</option>)}
                </select>
                <Link className="small" to="/todos">全部待办 →</Link><button className={styles.expand} type="button" title={ratio === 40 ? '恢复均分' : '放大待办'} aria-label={ratio === 40 ? '恢复均分' : '放大待办'} aria-pressed={ratio === 40} onClick={() => adjust(ratio === 40 ? 50 : 40)}><svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">{ratio === 40 ? <path d="M4 4l7 7m-6 0h6V5m9 15-7-7m6 0h-6v6" /> : <path d="M14 4h6v6m0-6-7 7M10 20H4v-6m0 6 7-7" />}</svg></button>
              </div>
            </div>
            {!todoDays.length && <div className={styles.todoEmpty}><svg width="36" height="36" viewBox="0 0 36 36" fill="none" stroke="currentColor" strokeWidth="1.5" aria-hidden="true"><circle cx="18" cy="18" r="14"/><path d="m11 18 5 5 9-10"/></svg><p>{type ? '当前范围内没有这类待办' : '当前范围内没有待办事项'}</p><Link to="/todos/new">＋ 添加待办</Link></div>}
            {todoDays.map((day) => (
              <div className="stack" key={day.date}>
                <h3 className={dayClass}>{dayLabel(day.date, day.dayOfWeek)}</h3>
                {day.todos.map((todo) => (
                  <Link key={todo.id} className={styles.task} to={`/todos/${todo.id}`}>
                    <span className={styles.taskDot} aria-hidden="true" />
                    <div className={styles.taskBody}><span>{todo.title}</span><div className={styles.taskBadges}><TodoTypeBadge type={todo.type} /><TodoStatusBadge status={todo.status} /><PriorityBadge priority={todo.priority} /><ScopeBadge scope={todo.scope} /></div><div className={styles.taskMeta}><span>{todo.courseName || ''}</span><span className={todo.status === 'Published' && isOverdue(todo.dueTime) ? styles.late : undefined}>{todo.dueTime ? `截止 ${formatDateTime(todo.dueTime)}` : todo.startTime ? `开始 ${formatDateTime(todo.startTime)}` : '未设置时间'}</span></div></div>
                  </Link>
                ))}
              </div>
            ))}
          </section>
        </div>
      )}
    </div>
  );
}
