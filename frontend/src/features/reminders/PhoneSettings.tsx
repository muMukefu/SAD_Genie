import { useEffect, useState } from 'react';
import { useSession } from '../../app/session/SessionContext';
import { Button } from '../../shared/components/Button';
import { native, type PermissionStatus } from './native';

export function PhoneSettings() {
  const { session } = useSession();
  const [status, setStatus] = useState<PermissionStatus>();
  const [message, setMessage] = useState('');
  useEffect(() => {
    const refresh = () => {
      if (!document.hidden) void native.status().then(setStatus).catch(() => setMessage('无法读取手机权限'));
    };
    refresh();
    document.addEventListener('visibilitychange', refresh);
    return () => document.removeEventListener('visibilitychange', refresh);
  }, []);
  async function run(action: () => Promise<void>) {
    setMessage('');
    try { await action(); }
    catch (error) { setMessage(error instanceof Error ? error.message : '请检查手机通知设置'); }
  }
  return <div className="stack">
    <p className="small muted">选择手机系统通知后，前台显示弹窗，切到后台或关闭应用后由系统提醒。请在系统中允许横幅和锁屏通知。</p>
    <div className="row" style={{ flexWrap: 'wrap' }}>
      {!status?.enabled && <Button size="sm" onClick={() => run(async () => {
        const result = await native.allow();
        setStatus(result);
        if (!result.enabled) setMessage('尚未授权，请打开系统通知设置。');
        window.dispatchEvent(new Event('reminder-permission'));
      })}>允许手机通知</Button>}
      <Button size="sm" variant="secondary" onClick={() => run(() => native.settings({ exact: false }))}>系统通知设置</Button>
      {status?.enabled && <Button size="sm" onClick={() => run(async () => {
        if (!session) return;
        await native.test({ user: session.userId });
        setMessage('已安排 1 分钟后发送测试通知，现在可以返回桌面或锁屏。');
      })}>1 分钟后测试通知</Button>}
    </div>
    {status && <p className="small">{status.enabled ? '手机通知已开启' : '手机通知未开启，前台仍会弹窗'}
      {status.enabled && !status.exact && <>。系统可能延迟提醒。<Button size="sm" variant="ghost"
        onClick={() => run(() => native.settings({ exact: true }))}>允许精确定时</Button></>}
    </p>}
    {message && <p role="status">{message}</p>}
  </div>;
}
