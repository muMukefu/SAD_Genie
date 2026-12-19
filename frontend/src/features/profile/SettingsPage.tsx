import { Link } from 'react-router-dom';
import { PageHeader } from '../../shared/components/PageHeader';
import styles from './profile.module.css';

export function SettingsPage() {
  return <div className={`page ${styles.settingsPage}`}>
    <PageHeader title="设置" subtitle="调整个人使用偏好。" backTo="/me" backLabel="返回我的" />
    <div className={styles.settingsList}>
      <Link className={styles.settingRow} to="/me/ai-reply"><span><strong>AI 回复</strong><small>默认开关、等待时间与模型来源</small></span><span aria-hidden="true">→</span></Link>
      <Link className={styles.settingRow} to="/me/reminders"><span><strong>提醒</strong><small>提醒规则与免打扰</small></span><span aria-hidden="true">→</span></Link>
    </div>
  </div>;
}
