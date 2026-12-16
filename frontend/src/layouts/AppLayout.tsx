import { Link, NavLink, Outlet, useLocation } from 'react-router-dom';
import { useSession } from '../app/session/SessionContext';
import { ReminderHost } from '../features/reminders/ReminderHost';
import styles from './layout.module.css';

const NAV_ITEMS = [
  { to: '/home', label: '首页', icon: '⌂' },
  { to: '/courses', label: '课程', icon: '▤' },
  { to: '/boards', label: '论坛', icon: '◎' },
  { to: '/todos', label: '待办', icon: '✓' },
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
              G
            </span>
            济你太美 Genie
          </Link>
          <nav className={styles.nav} aria-label="主导航">
            {NAV_ITEMS.map((item) => (
              <NavLink key={item.to} to={item.to} className={({ isActive }) => navClass({ isActive: isActive || (inForum && item.to === '/boards') })}>
                {item.label}
              </NavLink>
            ))}
          </nav>
          <div className={styles.headerRight}>
            <Link to="/me" className={styles.userLink}>
              <span className={styles.avatar} aria-hidden="true">
                {initial}
              </span>
              {session?.nickname}
            </Link>
          </div>
        </div>
      </header>

      <div className={styles.mobileTop}>
        <Link to="/home" className={styles.brand}>
          <span className={styles.brandMark} aria-hidden="true">
            G
          </span>
          济你太美 Genie
        </Link>
        <Link to="/me" className={styles.avatar} aria-label={`我的：${session?.nickname ?? ''}`}>
          {initial}
        </Link>
      </div>

      <ReminderHost />
      <main className="app-main" key={location.pathname.split('/')[1] ?? 'root'}>
        <Outlet />
      </main>

      <nav className={styles.bottomNav} aria-label="底部导航">
        {NAV_ITEMS.map((item) => (
          <NavLink key={item.to} to={item.to} className={({ isActive }) => bottomClass({ isActive: isActive || (inForum && item.to === '/boards') })}>
            <span className={styles.bottomIcon} aria-hidden="true">
              {item.icon}
            </span>
            {item.label}
          </NavLink>
        ))}
      </nav>

    </div>
  );
}
