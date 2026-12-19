import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Link, NavLink, Outlet, useLocation, useNavigate, useOutletContext } from 'react-router-dom';
import { useSession } from '../../app/session/SessionContext';
import { ApiError } from '../../api/client';
import { moderationApi, type Overview } from '../../api/moderation';
import layout from '../../layouts/layout.module.css';
import { PageHeader } from '../../shared/components/PageHeader';
import { Button } from '../../shared/components/Button';
import { ErrorState, LoadingState } from '../../shared/components/States';
import { LogEntry } from './ManagementPages';
import s from './admin.module.css';

const paths = {
  overview: 'M3 3h7v7H3zM14 3h7v7h-7zM3 14h7v7H3zM14 14h7v7h-7z',
  reports: 'M5 21V4q4-2 8 0t7 0v11q-3 2-7 0t-8 0',
  reviews: 'M10 3Q11 11 19 12Q11 13 10 21Q9 13 2 12Q9 11 10 3ZM19 2v6m-3-3h6',
  content: 'M5 3h14v18H5zM9 8h6m-6 4h6m-6 4h4',
  users: 'M15 20v-2a6 5 0 0 0-12 0v2M13 7a4 4 0 1 1-8 0 4 4 0 1 1 8 0M17 4a3 3 0 0 1 0 6m1 4q4 1 3 6',
  actions: 'M3 10a9 9 0 1 1 1 7M3 4v6h6m3-3v5l4 2',
  muted: 'M3 3l18 18M9 5a3 3 0 0 1 6 1v5M9 9v3a3 3 0 0 0 4 3M5 11a7 7 0 0 0 11 6m3-6-1 3m-6 4v4',
  comments: 'M3 5h18v13H9l-6 4zM8 10h8m-8 4h4',
  refresh: 'M21 10a9 9 0 1 0-1 7m1-13v6h-6',
  arrow: 'M6 12h12m-5-5 5 5-5 5',
};
function Icon({ name }: { name: keyof typeof paths }) {
  return <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor"
    strokeLinecap="round" strokeLinejoin="round" strokeWidth="1.7" aria-hidden><path d={paths[name]} /></svg>;
}
const sections = [
  ['overview', '管理概览', '概览'], ['reports', '举报处理', '举报'], ['reviews', 'AI 复核', '复核'],
  ['content', '内容管理', '内容'], ['users', '用户管理', '用户'], ['actions', '操作日志', '日志'],
] as const;

export function AdminLayout() {
  const { session, signOut } = useSession();
  const navigate = useNavigate();
  const location = useLocation();
  const client = useQueryClient();
  const title = sections.find(([key]) => key === location.pathname.split('/')[2])?.[1] ?? sections[0][1];
  const query = useQuery({
    queryKey: ['management', 'overview'], queryFn: ({ signal }) => moderationApi.overview(signal),
    refetchInterval: 60000, retry: false,
  });
  const denied = query.error instanceof ApiError && query.error.status === 403;
  const refresh = () => {
    void client.invalidateQueries({ queryKey: ['management'] });
    void client.invalidateQueries({ queryKey: ['reviewQueue'] });
  };
  const brand = <Link to="/admin" className={layout.brand}>
    <span className={layout.brandMark} aria-hidden>G</span>Genie 管理台
  </Link>;
  const logout = <Button variant="ghost" size="sm" onClick={() => {
    signOut();
    navigate('/login', { replace: true });
  }}>退出登录</Button>;

  function links(mobile: boolean) {
    const base = mobile ? layout.bottomItem : layout.navLink;
    const active = mobile ? layout.bottomItemActive : layout.navLinkActive;
    return sections.map(([key, label, short]) => {
      const count = key === 'reports' ? query.data?.pending : key === 'reviews' ? query.data?.reviews : 0;
      return <NavLink key={key} to={key === 'overview' ? '/admin' : '/admin/' + key} end
        className={({ isActive }) => isActive ? base + ' ' + active : base}>
        <span className={mobile ? layout.bottomIcon : layout.sideIcon}><Icon name={key} /></span>
        {mobile ? short : label}
        {!!count && !denied && <span className={s.count}>{count}</span>}
      </NavLink>;
    });
  }

  return <div className="app-shell">
    <header className={layout.header}>
      <div className={layout.headerInner}>
        {brand}
        <nav className={layout.nav} aria-label="后台导航">{links(false)}</nav>
        <div className={layout.headerRight}>
          <span className={layout.avatar} aria-hidden>{session?.nickname?.trim().slice(0, 1) || 'G'}</span>
          <span className={s.identity}>{session?.nickname}<small className={layout.accountHint}>管理员</small></span>
          {logout}
        </div>
      </div>
    </header>
    <div className={layout.mobileTop}>{brand}{logout}</div>
    <main className="app-main">
      <div className="page">
        <PageHeader title={title} subtitle={new Date().toLocaleDateString('zh-CN', { dateStyle: 'full' })}
          actions={<Button variant="secondary" onClick={refresh} disabled={query.isFetching}><Icon name="refresh" />刷新</Button>} />
        {query.isError ? <ErrorState error={query.error} onRetry={() => void query.refetch()} />
          : query.isPending ? <LoadingState label="正在读取管理数据…" /> : <Outlet context={query.data} />}
      </div>
    </main>
    <nav className={layout.bottomNav + ' ' + s.bottom} aria-label="后台底部导航">{links(true)}</nav>
  </div>;
}

function Trend({ days }: { days: Overview['trend'] }) {
  const step = Math.ceil(Math.max(1, ...days.flatMap(d => [d.posts, d.comments])) / 4);
  return <section className="card">
    <div className="row-between">
      <h2 className="section-title">近七天社区动态</h2>
      <div className={s.legend}><span>帖子</span><span>评论</span></div>
    </div>
    <div className={s.chart}>
      {[0, 1, 2, 3, 4].map(n => <div className={s.tick} key={n} style={{ bottom: n * 25 + '%' }}><span>{n * step}</span></div>)}
      {days.map(d => {
        const label = d.date + '，' + d.posts + ' 条帖子，' + d.comments + ' 条评论';
        return <div key={d.date} className={s.bars} title={label}>
          <span className="sr-only">{label}</span>
          {[d.posts, d.comments].map((v, i) => <i key={i} style={{ height: v / step * 25 + '%' }}>
            {!!v && <b aria-hidden>{v}</b>}
          </i>)}
          <small aria-hidden>{d.date}</small>
        </div>;
      })}
    </div>
  </section>;
}

export function OverviewPage() {
  const data = useOutletContext<Overview>();
  const logs = useQuery({
    queryKey: ['management', 'actions', 1, '', false],
    queryFn: ({ signal }) => moderationApi.page('actions', 1, '', false, signal),
  });
  const metrics = [
    ['users', '注册用户', data.users, 'users'], ['content', '公开帖子', data.posts, 'content'],
    ['comments', '用户评论', data.comments, 'content?comments=1'], ['muted', '禁言用户', data.muted, 'users'],
  ] as const;
  return <div className="stack-lg">
    <div className={s.metrics + ' card'}>{metrics.map(([key, label, value, to]) =>
      <Link key={key} to={to}>
        <span className="row"><Icon name={key} />{label}</span>
        <strong>{value.toLocaleString()}</strong>
      </Link>)}</div>
    <div className={s.split}>
      <Trend days={data.trend} />
      <section className="card">
        <div className="row-between"><h2 className="section-title">待处理事项</h2><span className="muted small">共 {data.pending + data.reviews} 条</span></div>
        <Link className={s.task} to="reports"><Icon name="reports" />内容举报<b>{data.pending}</b><Icon name="arrow" /></Link>
        <Link className={s.task} to="reviews"><Icon name="reviews" />AI 回答复核<b>{data.reviews}</b><Icon name="arrow" /></Link>
      </section>
    </div>
    <section className={'card ' + s.recent}>
      <div className="row-between"><h2 className="section-title">最近操作</h2><Link className="row small" to="actions">全部日志<Icon name="arrow" /></Link></div>
      {logs.isError ? <ErrorState error={logs.error} onRetry={() => void logs.refetch()} />
        : logs.isPending ? <LoadingState label="正在加载日志…" />
        : logs.data.items.length ? logs.data.items.slice(0, 5).map(log => <LogEntry key={log.id} entry={log} compact />)
        : <p className={s.empty}><Icon name="actions" />暂无管理员操作记录</p>}
    </section>
  </div>;
}
