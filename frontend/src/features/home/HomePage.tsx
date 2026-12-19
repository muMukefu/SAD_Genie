import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { homeApi, type AgendaRange } from '../../api/home';
import type { TodoType } from '../../api/types';
import { buttonClass } from '../../shared/components/Button';
import { EmptyState, ErrorState, LoadingState } from '../../shared/components/States';
import { TODO_TYPE_OPTIONS } from '../../shared/lib/labels';
import { formatPeriodLabel, weekdayLabel } from '../../shared/lib/periods';
import { semesterLabel } from '../../shared/lib/weeks';
import { TodoCard } from '../todos/TodoCard';
import styles from './home.module.css';

const clock = new Intl.DateTimeFormat('zh-CN', {
  timeZone: 'Asia/Shanghai', hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
});

function dayLabel(date: string, weekday: number) {
  return `${date.slice(5).replace('-', '/')} · ${weekdayLabel(weekday)}`;
}

export function HomePage() {
  const [range, setRange] = useState<AgendaRange>(1);
  const [type, setType] = useState<TodoType | ''>('');
  const agenda = useQuery({
    queryKey: ['home', 'agenda', range, type],
    queryFn: ({ signal }) => homeApi.agenda(range, type, signal),
  });
  const data = agenda.data;
  const courseDays = data?.days.filter((day) => day.courses.length) ?? [];
  const todoDays = data?.days.filter((day) => day.todos.length) ?? [];

  return (
    <div className="page">
      <header className="page-head">
        <h1 className="page-title">首页</h1>
      </header>
      <nav className={styles.shortcuts} aria-label="快捷入口">
        <Link to="/courses">我的课程</Link>
        <Link to="/courses/new">＋ 新建课程</Link>
        <Link to="/todos/new">＋ 新建待办</Link>
      </nav>
      <Link className={`card ${styles.genieEntry}`} to="/genie">
        <span className={styles.genieIcon} aria-hidden="true">✦</span>
        <span><strong>问问 Genie</strong><span className="small muted">查询课程、作业和校园信息</span></span>
        <span aria-hidden="true">→</span>
      </Link>
      <div className="row-between">
        <div className={styles.ranges} role="group" aria-label="日程范围">
          {([1, 3, 7] as const).map((days) => (
            <button key={days} aria-pressed={range === days} onClick={() => setRange(days)}>
              {days === 1 ? '今天' : `未来 ${days} 天`}
            </button>
          ))}
        </div>
        {data && <span className="small muted">{data.from}{range > 1 && ` 至 ${data.to}`}</span>}
      </div>
      {agenda.isPending && <LoadingState label="正在加载日程…" />}
      {agenda.isError && <ErrorState error={agenda.error} onRetry={() => void agenda.refetch()} />}
      {data && (
        <>
          <section className="stack" aria-label="课程安排">
            <div className="row-between">
              <h2 className="section-title">课程安排</h2>
              <Link className="small" to="/courses/timetable">周课表 →</Link>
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
              <EmptyState title={range === 1 ? '今天没有排课' : '这几天没有排课'}
                action={<Link className={buttonClass('secondary', 'sm')} to="/courses/import">导入课表</Link>} />
            )}
            {courseDays.map((day) => (
              <div className="stack" key={day.date}>
                <h3 className={styles.day}>{dayLabel(day.date, day.dayOfWeek)}</h3>
                {day.courses.map((lesson) => (
                  <Link key={lesson.scheduleId} className={`card ${styles.lesson}`} to={`/courses/${lesson.courseId}`}>
                    <div className={styles.time}>
                      <strong>{clock.format(new Date(lesson.startTime))}</strong>
                      <span className="small muted">{clock.format(new Date(lesson.endTime))}</span>
                    </div>
                    <div>
                      <strong>{lesson.courseName}</strong>
                      <p className="small muted">{[lesson.classroom || '教室待定', lesson.teacher,
                        formatPeriodLabel(lesson.startPeriod, lesson.endPeriod), `第 ${lesson.week} 周`].filter(Boolean).join(' · ')}</p>
                    </div>
                  </Link>
                ))}
              </div>
            ))}
          </section>
          <section className="stack" aria-label="待办事项">
            <div className="row-between">
              <h2 className="section-title">待办事项</h2>
              <div className="row">
                <select className={styles.filter} aria-label="待办类型" value={type}
                  onChange={(event) => setType(event.target.value as TodoType | '')}>
                  <option value="">全部类型</option>
                  {TODO_TYPE_OPTIONS.map(([value, label]) => <option key={value} value={value}>{label}</option>)}
                </select>
                <Link className="small" to="/todos">全部待办 →</Link>
              </div>
            </div>
            {!todoDays.length && <EmptyState title={type ? '当前范围内没有这类待办' : '当前范围内没有待办'} />}
            {todoDays.map((day) => (
              <div className="stack" key={day.date}>
                <h3 className={styles.day}>{dayLabel(day.date, day.dayOfWeek)}</h3>
                {day.todos.map((todo) => <TodoCard key={todo.id} todo={todo} />)}
              </div>
            ))}
          </section>
        </>
      )}
    </div>
  );
}
