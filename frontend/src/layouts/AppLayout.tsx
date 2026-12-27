import { Link, NavLink, Outlet, useLocation } from 'react-router-dom';
import { useSession } from '../app/session/SessionContext';
import { PwaHost } from '../app/pwa/PwaHost';
import { ReminderHost } from '../features/reminders/ReminderHost';
import styles from './layout.module.css';

const NAV_ITEMS = [
  { to: '/home', label: '学业工作台', icon: '⌂' },
  { to: '/courses', label: '我的课程', icon: '▤' },
  { to: '/courses/timetable', label: '周课表', icon: '▦' },
  { to: '/todos', label: '待办事项', icon: '✓' },
  { to: '/genie', label: '问答小助手', icon: '✦' },
  { to: '/boards', label: '学习交流区', icon: '◎' },
  { to: '/me', label: '我的', icon: '◉' },
];

function navClass({ isActive }: { isActive: boolean }): string {
  return [styles.navLink, isActive ? styles.navLinkActive : ''].filter(Boolean).join(' ');
}

function bottomClass({ isActive }: { isActive: boolean }): string {
  return [styles.bottomItem, isActive ? styles.bottomItemActive : ''].filter(Boolean).join(' ');
}

export function AppLayout() {
  const { session } = useSession();
  const location = useLocation();
  const inForum = location.pathname.startsWith('/posts/');
  const initial = session?.nickname?.trim().slice(0, 1) || 'G';

  return (
    <div className="app-shell">
      <header className={styles.header}>
        <div className={styles.headerInner}>
          <Link to="/home" className={styles.brand}>
            <span className={styles.brandMark} aria-hidden="true">
              济
            </span>
            一济通
          </Link>
          <nav className={styles.nav} aria-label="主导航">
            {NAV_ITEMS.filter((item) => item.to !== '/me').map((item) => (
              <NavLink key={item.to} to={item.to} end={item.to === '/courses' && location.pathname.startsWith('/courses/timetable')} className={({ isActive }) => navClass({ isActive: isActive || (inForum && item.to === '/boards') })}>
                <span className={styles.sideIcon} aria-hidden="true">{item.icon}</span>{item.label}
              </NavLink>
            ))}
          </nav>
          <div className={styles.headerRight}>
            <Link to="/me" className={styles.userLink}>
              <span className={styles.avatar} aria-hidden="true">
                {initial}
              </span>
              <span>{session?.nickname}<small className={styles.accountHint}>个人设置</small></span>
            </Link>
          </div>
        </div>
      </header>

      <div className={styles.mobileTop}>
        <Link to="/home" className={styles.brand}>
          <span className={styles.brandMark} aria-hidden="true">
            济
          </span>
          一济通
        </Link>
        <Link to="/me" className={styles.avatar} aria-label={`我的：${session?.nickname ?? ''}`}>
          {initial}
        </Link>
      </div>

      <ReminderHost />
      <PwaHost />
      <main className="app-main" key={location.pathname.split('/')[1] ?? 'root'}>
        <Outlet />
      </main>

      <nav className={styles.bottomNav} aria-label="底部导航">
        {NAV_ITEMS.filter((item) => item.to !== '/courses/timetable' && item.to !== '/genie').map((item) => (
          <NavLink key={item.to} to={item.to} className={({ isActive }) => bottomClass({ isActive: isActive || (inForum && item.to === '/boards') })}>
            <span className={styles.bottomIcon} aria-hidden="true">
              {item.icon}
            </span>
            {({ '/home': '首页', '/courses': '课程', '/boards': '交流区', '/todos': '待办', '/me': '我的' } as Record<string, string>)[item.to]}
          </NavLink>
        ))}
      </nav>

    </div>
  );
}
