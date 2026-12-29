import { Link, useNavigate } from 'react-router-dom';
import { PageHeader } from '../../shared/components/PageHeader';
import { Button } from '../../shared/components/Button';
import { useSession } from '../../app/session/SessionContext';
import styles from './profile.module.css';

export function SettingsPage() {
  const { signOut } = useSession();
  const navigate = useNavigate();
  function handleLogout() {
    signOut();
    navigate('/login', { replace: true });
  }
  return <div className={`page ${styles.settingsPage}`}>
    <PageHeader title="设置" subtitle="调整个人使用偏好。" backTo="/me" backLabel="返回我的" />
    <div className={styles.settingsList}>
      <Link className={styles.settingRow} to="/me/ai-model"><span><strong>AI 模型设置</strong><small>问答小助手与搜索摘要的模型来源和用量</small></span><span aria-hidden="true">→</span></Link>
      <Link className={styles.settingRow} to="/me/reminders"><span><strong>提醒</strong><small>提醒规则与免打扰</small></span><span aria-hidden="true">→</span></Link>
    </div>
    <div className={styles.settingsFooter}><Button variant="dangerGhost" size="sm" onClick={handleLogout}>退出登录</Button></div>
  </div>;
}
