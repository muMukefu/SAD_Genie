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
    <div className={`page ${styles.profilePage}`}>
      <PageHeader title="我的" subtitle="管理个人内容与使用偏好。" />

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

      <div className={styles.contentGrid}>
        <section className={styles.collectionSection} aria-labelledby="my-content-title">
          <h2 className="section-title" id="my-content-title">我的内容</h2>
          <Link className={styles.collectionCard} to="/me/favorites">
            <span className={styles.collectionIcon} aria-hidden="true">☆</span>
            <strong>我的收藏</strong>
            <span className="small muted">继续查看保存过的论坛帖子</span>
            <span className={styles.collectionAction}>查看收藏 →</span>
          </Link>
        </section>
        <section className={styles.settingsSection} aria-labelledby="my-settings-title">
          <h2 className="section-title" id="my-settings-title">偏好设置</h2>
          <div className={styles.settingsList}>
            <Link className={styles.settingRow} to="/me/ai-reply"><span><strong>AI 回复</strong><small>默认开关、等待时间与模型来源</small></span><span aria-hidden="true">→</span></Link>
            <Link className={styles.settingRow} to="/me/reminders"><span><strong>提醒</strong><small>提醒规则、免打扰与发送记录</small></span><span aria-hidden="true">→</span></Link>
          </div>
        </section>
      </div>
      {session?.role === 'Admin' && <section className={styles.adminSection}><h2 className="section-title">管理功能</h2><Link className={styles.settingRow} to="/admin/reviews"><span><strong>AI 回答复核</strong><small>查看并处理待复核回答</small></span><span aria-hidden="true">→</span></Link></section>}
      <Button variant="dangerGhost" onClick={handleLogout}>退出登录</Button>
    </div>
  );
}
