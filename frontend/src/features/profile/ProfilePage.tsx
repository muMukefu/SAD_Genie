import { Link, useNavigate } from 'react-router-dom';
import { useSession } from '../../app/session/SessionContext';
import { Button } from '../../shared/components/Button';
import styles from './profile.module.css';

export function ProfilePage() {
  const { session, signOut } = useSession();
  const navigate = useNavigate();

  function handleLogout() {
    signOut();
    navigate('/login', { replace: true });
  }

  return (
    <div className={`page ${styles.profilePage}`}>
      <div className={styles.profileHeader}><h1 className="page-title">我的</h1><Link className={styles.settingsButton} to="/me/settings">⚙ 设置</Link></div>

      <section className={`card ${styles.profileCard}`}>
        <div className={styles.identity}>
          <span className={styles.avatar} aria-hidden="true">
            {session?.nickname?.trim().slice(0, 1) || 'G'}
          </span>
          <div className="stack" style={{ gap: 2 }}>
            <span className={styles.name}>{session?.nickname ?? '未登录'}</span>
            <span className="small muted">{session?.email}</span>
          </div>
        </div>
        <Link className={styles.savedRow} to="/me/favorites"><span aria-hidden="true">☆</span><span>我的收藏</span><span aria-hidden="true">→</span></Link>
      </section>

      {session?.role === 'Admin' && <section className={styles.adminSection}><h2 className="section-title">管理功能</h2><Link className={styles.settingRow} to="/admin/reviews"><span><strong>AI 回答复核</strong><small>查看并处理待复核回答</small></span><span aria-hidden="true">→</span></Link></section>}
      <Button className={styles.logoutButton} variant="dangerGhost" size="sm" onClick={handleLogout}>退出登录</Button>
    </div>
  );
}
