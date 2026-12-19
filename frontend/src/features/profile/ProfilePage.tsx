import { Link, useNavigate } from 'react-router-dom';
import { useSession } from '../../app/session/SessionContext';
import { Button } from '../../shared/components/Button';
import { PageHeader } from '../../shared/components/PageHeader';
import styles from './profile.module.css';

export function ProfilePage() {
  const { session, signOut } = useSession();
  const navigate = useNavigate();

  function handleLogout() {
    signOut();
    navigate('/login', { replace: true });
  }

  return (
    <div className="page">
      <PageHeader title="我的" subtitle="查看账号信息和个人设置。" />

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

      <section className="card stack">
        <h2 className="section-title">个人内容与设置</h2>
        <div className={styles.links}>
          <Link className={styles.linkRow} to="/me/ai-reply">
            <span>AI 回复</span><span className={styles.linkHint}>默认开关 · 等待时间 · 模型来源 →</span>
          </Link>
          <Link className={styles.linkRow} to="/me/favorites">
            <span>我的收藏</span><span className={styles.linkHint}>收藏的帖子 →</span>
          </Link>
          <Link className={styles.linkRow} to="/me/reminders">
            <span>提醒设置</span>
            <span className={styles.linkHint}>管理个人提醒 →</span>
          </Link>
        </div>
      </section>
      {session?.role === 'Admin' && <section className="card stack"><h2 className="section-title">管理功能</h2><Link className={styles.linkRow} to="/admin/reviews">AI 回答复核 <span className={styles.linkHint}>管理员 →</span></Link></section>}
      <Button variant="dangerGhost" onClick={handleLogout}>退出登录</Button>
    </div>
  );
}
