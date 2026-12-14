import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { homeApi } from '../../api/home';
import { eventsApi } from '../../api/events';
import { buttonClass } from '../../shared/components/Button';
import { EmptyState, ErrorState, LoadingState } from '../../shared/components/States';
import { TodoCard } from '../todos/TodoCard';
import { formatDateTime, isWithinHalfOpenWindow, sevenDayWindow } from '../../shared/lib/datetime';
import { formatPeriodLabel, formatPeriodTime, weekdayLabel } from '../../shared/lib/periods';
import styles from '../todos/todos.module.css';

async function fetchUpcomingAssignments() {
  const { from, to } = sevenDayWindow();
  const items = await eventsApi.list({ type: 'Assignment', status: 'Published', from, to });
  const fromMs = Date.parse(from);
  const toMs = Date.parse(to);
  return items
    .filter((item) => Boolean(item.dueTime) && isWithinHalfOpenWindow(item.dueTime, fromMs, toMs))
    .sort((left, right) => (left.dueTime ?? '').localeCompare(right.dueTime ?? ''));
}

export function HomePage() {
  const timeline = useQuery({ queryKey: ['home', 'timeline'], queryFn: ({ signal }) => homeApi.timeline(signal) });
  const assignments = useQuery({
    queryKey: ['home', 'assignments'],
    queryFn: fetchUpcomingAssignments,
  });

  return (
    <div className="page">
      <div className="page-head">
        <div className="stack" style={{ gap: 4 }}>
          <h1 className="page-title">首页</h1>
          <p className="page-subtitle">打开就知道现在该做什么。</p>
        </div>
        <Link className="card card-tight" to="/genie" style={{ fontWeight: 650 }}>
          ✦ 问问 Genie
        </Link>
      </div>

      {timeline.isPending ? <LoadingState label="正在加载首页…" /> : null}
      {timeline.isError ? <ErrorState error={timeline.error} onRetry={() => void timeline.refetch()} /> : null}

      {timeline.isSuccess ? (
        <section className={timeline.data.nextClass ? styles.hero : `${styles.hero} ${styles.heroEmpty}`} aria-label="今日课表参考">
          <span className={styles.heroLabel}>今日课表参考</span>
          {timeline.data.nextClass ? (
            <>
              <h2 className={styles.heroTitle}>{timeline.data.nextClass.courseName}</h2>
              <div className={styles.heroMeta}>
                <span>
                  {weekdayLabel(timeline.data.nextClass.dayOfWeek)} ·{' '}
                  {formatPeriodLabel(timeline.data.nextClass.startPeriod, timeline.data.nextClass.endPeriod)}
                </span>
                <span>{formatPeriodTime(timeline.data.nextClass.startPeriod, timeline.data.nextClass.endPeriod)}</span>
                <span>{timeline.data.nextClass.classroom ?? '教室待定'}</span>
              </div>
              <p className="small" style={{ opacity: 0.82 }}>
                {timeline.data.nextClass.note}
              </p>
            </>
          ) : (
            <>
              <h2 className={styles.heroTitle} style={{ color: 'var(--color-text)' }}>
                今天没有排课
              </h2>
              <p className="small">还没导入课表？导入后就能在首页查看当天的课程安排。</p>
              <div className="row">
                <Link className={buttonClass('secondary', 'sm')} to="/courses/import">
                  导入课表
                </Link>
              </div>
            </>
          )}
        </section>
      ) : null}

      <section className={styles.quickGrid} aria-label="快捷入口">
        <Link className={styles.quickItem} to="/courses">
          <span className={styles.quickIcon} aria-hidden="true">
            ▤
          </span>
          课程与板块
        </Link>
        <Link className={styles.quickItem} to="/todos/new">
          <span className={styles.quickIcon} aria-hidden="true">
            ＋
          </span>
          记一条待办
        </Link>
        <Link className={styles.quickItem} to="/genie">
          <span className={styles.quickIcon} aria-hidden="true">
            ✦
          </span>
          Genie 查询
        </Link>
      </section>

      <section className="stack">
        <div className="row-between">
          <h2 className="section-title">今天安排</h2>
          <Link className="small" to="/todos">
            全部待办 →
          </Link>
        </div>
        {timeline.isSuccess && timeline.data.today.length === 0 ? (
          <EmptyState title="今天没有需要关注的事项" description="新建个人待办后会出现在这里。" />
        ) : null}
        {timeline.isSuccess
          ? timeline.data.today.map((todo) => <TodoCard key={todo.id} todo={todo} />)
          : null}
      </section>

      <section className="stack">
        <div className="row-between">
          <h2 className="section-title">未来 7 天作业</h2>
          <span className="small muted">截止时间从当前时刻起算</span>
        </div>
        {assignments.isPending ? <LoadingState label="正在加载作业…" /> : null}
        {assignments.isError ? (
          <ErrorState error={assignments.error} onRetry={() => void assignments.refetch()} />
        ) : null}
        {assignments.isSuccess && assignments.data.length === 0 ? (
          <EmptyState title="未来 7 天没有作业截止" description="新建作业待办后会按截止时间出现在这里。" />
        ) : null}
        {assignments.isSuccess
          ? assignments.data.map((todo) => (
              <TodoCard
                key={todo.id}
                todo={todo}
                actions={<span className="small muted">截止 {formatDateTime(todo.dueTime)}</span>}
              />
            ))
          : null}
      </section>
    </div>
  );
}
