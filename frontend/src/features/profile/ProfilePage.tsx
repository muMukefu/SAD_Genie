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
      <PageHeader title="我的" subtitle="查看登录信息、提醒与快捷入口。" />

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
        <div className="stack" style={{ gap: 2 }}>
          <span className={styles.linkHint}>用户 ID</span>
          <span className="small">{session?.userId}</span>
        </div>
        <p className="small muted">
          登录凭证保存在当前标签页的 sessionStorage 中，关闭标签页即失效；退出会清除会话与所有查询缓存。
        </p>
        <div className="row">
          <Button variant="dangerGhost" onClick={handleLogout}>
            安全退出
          </Button>
        </div>
      </section>

      <section className="card stack">
        <h2 className="section-title">快捷入口</h2>
        <div className={styles.links}>
          {session?.role === 'Admin' && (
            <Link className={styles.linkRow} to="/admin/reviews">
              <span>AI 回答复核</span>
              <span className={styles.linkHint}>管理员 →</span>
            </Link>
          )}
          <Link className={styles.linkRow} to="/me/reminders">
            <span>提醒设置</span>
            <span className={styles.linkHint}>待发送 · 规则 · 历史 →</span>
          </Link>
          <Link className={styles.linkRow} to="/boards">
            <span>课程板块</span>
            <span className={styles.linkHint}>学习问答 · 闲聊分享 →</span>
          </Link>
          <Link className={styles.linkRow} to="/genie">
            <span>Genie 查询</span>
            <span className={styles.linkHint}>事实检索与概念建议 →</span>
          </Link>
        </div>
      </section>

      <section className="card stack">
        <h2 className="section-title">尚未接入的能力</h2>
        <p className="small muted">
          课前提醒、按条提前量、免打扰、系统推送、课程资料与 Canvas 入口将在后端接口就绪后开放。
        </p>
      </section>
    </div>
  );
}
