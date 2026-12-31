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

const mobileItems = [
  { to: '/home', label: '首页', path: 'M3 10 12 3l9 7v9a2 2 0 0 1-2 2h-4v-7H9v7H5a2 2 0 0 1-2-2z' },
  { to: '/courses', label: '课程', path: 'M12 6Q8 3 2 5v14q6-2 10 1 4-3 10-1V5q-6-2-10 1v14' },
  { to: '/todos', label: '待办', path: 'M18 4H6a2 2 0 0 0-2 2v13a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V6a2 2 0 0 0-2-2ZM8 12l3 3 5-6' },
  { to: '/boards', label: '交流区', path: 'M21 11a9 8 0 0 1-9 8 12 12 0 0 1-4-.7L3 21l1.4-5.7A9 8 0 1 1 21 11ZM8 11h.1M12 11h.1M16 11h.1' },
  { to: '/me', label: '我的', path: 'M16 7a4 4 0 1 1-8 0 4 4 0 0 1 8 0ZM4 21a8 7 0 0 1 16 0' },
];

function MobileIcon({ path }: { path: string }) {
  return <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor"
    strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d={path} /></svg>;
}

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
        <Link to="/me/reminders" className={styles.reminderLink} aria-label="提醒中心">
          <MobileIcon path="M5 10a7 7 0 0 1 14 0c0 4 2 5 2 7H3c0-2 2-3 2-7ZM10 20q2 3 4 0" />
        </Link>
      </div>

      <ReminderHost />
      <PwaHost />
      <main className="app-main" key={location.pathname.split('/')[1] ?? 'root'}>
        <Outlet />
      </main>

      <nav className={styles.bottomNav} aria-label="底部导航">
        {mobileItems.map((item) => (
          <NavLink key={item.to} to={item.to} className={({ isActive }) => bottomClass({ isActive: isActive || (inForum && item.to === '/boards') })}>
            <span className={styles.bottomIcon} aria-hidden="true">
              <MobileIcon path={item.path} />
            </span>
            {item.label}
          </NavLink>
        ))}
      </nav>

    </div>
  );
}
