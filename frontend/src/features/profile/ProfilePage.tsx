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
      <div className={styles.profileHeader}><div><h1 className="page-title">我的</h1><p className="page-subtitle">个人账号与收藏内容</p></div><Link className={styles.settingsButton} to="/me/settings">⚙ 设置</Link></div>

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
      </section>

      <nav className={styles.profileTabs} aria-label="个人内容"><Link className={styles.activeTab} to="/me/favorites">☆ 我的收藏 <span aria-hidden="true">→</span></Link></nav>
      {session?.role === 'Admin' && <section className={styles.adminSection}><h2 className="section-title">管理功能</h2><Link className={styles.settingRow} to="/admin/reviews"><span><strong>AI 回答复核</strong><small>查看并处理待复核回答</small></span><span aria-hidden="true">→</span></Link></section>}
      <Button variant="dangerGhost" onClick={handleLogout}>退出登录</Button>
    </div>
  );
}
