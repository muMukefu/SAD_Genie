import { useEffect, useRef, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Link, useNavigate } from 'react-router-dom';
import { remindersApi } from '../../api/reminders';
import type { ReminderDeliveryResponse as Delivery } from '../../api/types';
import { useSession } from '../../app/session/SessionContext';
import { Button } from '../../shared/components/Button';
import { Badge, TodoTypeBadge } from '../../shared/components/Badges';
import { formatDateTime } from '../../shared/lib/datetime';
import { showBrowserNotification } from './browserNotification';
import { hasBeenShown, markShown } from './dedupe';
import { android, detailPath, keyOf, native, nativeJobs, phoneSyncKey, type PhoneSync } from './native';
import styles from './reminders.module.css';

const windowMs = 15 * 60_000;
const queryKey = ['reminders', 'pending'];

export function ReminderHost() {
  const { session } = useSession();
  return session ? <DeliveryQueue key={session.userId} user={session.userId} /> : null;
}

function DeliveryQueue({ user }: { user: string }) {
  const client = useQueryClient();
  const navigate = useNavigate();
  const [active, setActive] = useState<Delivery | null>(null);
  const [hint, setHint] = useState('');
  const [tick, setTick] = useState(0);
  const acknowledged = useRef(new Set<string>());
  const handled = useRef(new Set<string>());
  const { data, dataUpdatedAt } = useQuery({
    queryKey, queryFn: ({ signal }) => remindersApi.pending(signal), refetchInterval: 60_000,
  });

  useEffect(() => {
    function refresh() {
      if (document.hidden) return;
      setTick(t => t + 1);
      void client.invalidateQueries({ queryKey });
    }
    document.addEventListener('visibilitychange', refresh);
    window.addEventListener('reminder-permission', refresh);
    const listener = android ? native.addListener('openReminder', event => {
      if (event.user === user) navigate(event.path);
    }) : null;
    if (android) void native.account({ user }).catch(() => setHint('手机提醒初始化失败'));
    return () => {
      document.removeEventListener('visibilitychange', refresh);
      window.removeEventListener('reminder-permission', refresh);
      void listener?.then(handle => handle.remove());
    };
  }, [client, navigate, user]);

  useEffect(() => {
    if (!data) return;
    let cancelled = false;
    const items = data.filter(item => item.channel !== 'Push'
      && (item.status === 'Pending' || item.status === 'Scheduled')
      && Number.isFinite(Date.parse(item.scheduledTime)))
      .sort((a, b) => Date.parse(a.scheduledTime) - Date.parse(b.scheduledTime));
    const now = Date.now();
    const next = items.find(item => Date.parse(item.scheduledTime) > now);
    const timer = next && window.setTimeout(() => setTick(t => t + 1),
      Math.min(60_000, Math.max(1, Date.parse(next.scheduledTime) - Date.now())));

    async function deliver() {
      const sent = new Set<string>();
      let warning = '';
      if (android) {
        const jobs = nativeJobs(items);
        try {
          const result = await native.sync({ user, items: jobs, cutoff: now });
          if (cancelled) return;
          result.sent.forEach(key => sent.add(key));
          client.setQueryData(phoneSyncKey, {
            keys: jobs.filter(job => job.at > now && !sent.has(job.key)).map(job => job.key),
            enabled: result.enabled, exact: result.exact,
          } satisfies PhoneSync);
          if (!result.enabled && jobs.length) warning = '未开启手机通知，退出应用后无法提醒。';
        } catch {
          if (!cancelled) client.setQueryData<PhoneSync>(phoneSyncKey, null);
          warning = '手机通知同步失败，当前仅支持前台弹窗。';
        }
      }
      if (cancelled) return;
      setHint(warning);
      let candidate: Delivery | null = null;
      const receipts: Delivery[] = [];
      for (const item of items) {
        const key = keyOf(item);
        const age = now - Date.parse(item.scheduledTime);
        if (age < 0 || acknowledged.current.has(key)) continue;
        if (sent.has(key) || handled.current.has(key) || hasBeenShown(user, key)) {
          receipts.push(item);
        } else if (age <= windowMs && !document.hidden && !active && !candidate) {
          if (!android && item.channel === 'LocalNotification' && showBrowserNotification(item, user)) {
            markShown(user, key);
            receipts.push(item);
          } else candidate = item;
        }
      }
      if (active && !items.some(item => keyOf(item) === keyOf(active))) setActive(null);
      if (candidate) setActive(candidate);
      // A scheduled alarm is not a delivery. Only acknowledge posted notifications or handled dialogs.
      for (const item of receipts) {
        const key = keyOf(item);
        if (acknowledged.current.has(key)) continue;
        acknowledged.current.add(key);
        handled.current.add(key);
        markShown(user, key);
        void remindersApi.triggered(item.id).then(() => {
          void client.invalidateQueries({ queryKey });
        }).catch(() => {
          acknowledged.current.delete(key);
          setHint('提醒状态将在下一次同步时重试。');
        });
      }
    }
    void deliver();
    return () => { cancelled = true; window.clearTimeout(timer); };
  }, [active, client, data, dataUpdatedAt, tick, user]);

  if (!active) return hint ? <div className={styles.permissionHint} role="status">
    {hint}<Link to="/me/reminders?tab=settings">提醒设置</Link>
  </div> : null;

  return <ReminderDialog item={active} onDone={(action) => {
    if (action !== 'snooze') {
      handled.current.add(keyOf(active));
      markShown(user, keyOf(active));
    } else acknowledged.current.add(keyOf(active));
    setActive(null);
    if (action === 'view') navigate(detailPath(active));
    if (action === 'snooze') void client.invalidateQueries({ queryKey });
  }} />;
}

function ReminderDialog({ item, onDone }: {
  item: Delivery; onDone: (action: 'view' | 'dismiss' | 'snooze') => void;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  useEffect(() => {
    const node = dialog.current;
    if (node && !node.open) {
      if (node.showModal) node.showModal();
      else node.setAttribute('open', '');
    }
  }, []);
  const lesson = item.kind === 'Class';
  async function snooze() {
    setBusy(true);
    try {
      await remindersApi.snooze(item.id, 10);
      onDone('snooze');
    } catch {
      setError('无法稍后提醒，请检查网络或剩余时间。');
      setBusy(false);
    }
  }
  return <dialog ref={dialog} className={styles.popup} aria-labelledby="reminder-title"
    onCancel={event => { event.preventDefault(); if (!busy) onDone('dismiss'); }}>
    <div className={styles.bannerHead}>
      {lesson ? <Badge tone="primary">课前提醒</Badge> : <><Badge tone="primary">待办提醒</Badge><TodoTypeBadge type={item.type} /></>}
    </div>
    <h2 id="reminder-title">{item.eventTitle}</h2>
    <p className="muted">{item.classStartTime ? '上课时间 ' + formatDateTime(item.classStartTime)
      : '提醒时间 ' + formatDateTime(item.scheduledTime)}</p>
    {error && <p role="alert">{error}</p>}
    <div className={styles.bannerActions}>
      <Button disabled={busy} onClick={() => onDone('view')}>{lesson ? '查看课表' : '查看详情'}</Button>
      {(!item.classStartTime || Date.parse(item.classStartTime) > Date.now() + 600000) &&
        <Button variant="secondary" loading={busy} onClick={snooze}>10 分钟后提醒</Button>}
      <Button disabled={busy} variant="ghost" onClick={() => onDone('dismiss')}>知道了</Button>
    </div>
  </dialog>;
}
