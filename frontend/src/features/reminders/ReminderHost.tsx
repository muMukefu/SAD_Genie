import { useEffect, useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '../../api/client';
import { remindersApi } from '../../api/reminders';
import type { ReminderDeliveryResponse } from '../../api/types';
import { useSession } from '../../app/session/SessionContext';
import { Button } from '../../shared/components/Button';
import { TodoTypeBadge } from '../../shared/components/Badges';
import { formatDateTime } from '../../shared/lib/datetime';
import { REMINDER_STATUS_LABELS } from '../../shared/lib/labels';
import { hasBeenShown, markShown } from './dedupe';
import styles from './reminders.module.css';

const DUE_WINDOW_MS = 15 * 60 * 1000;

export function ReminderHost() {
  const { session } = useSession();
  const userId = session?.userId ?? '';
  const queryClient = useQueryClient();
  const [now, setNow] = useState(() => Date.now());
  const [active, setActive] = useState<ReminderDeliveryResponse | null>(null);
  const [dismissed, setDismissed] = useState<string[]>([]);
  const [triggerError, setTriggerError] = useState<unknown>(null);

  const pending = useQuery({
    queryKey: ['reminders', 'pending'],
    queryFn: ({ signal }) => remindersApi.pending(signal),
    enabled: Boolean(userId),
    refetchInterval: 60_000,
  });

  const trigger = useMutation({
    mutationFn: (id: string) => remindersApi.triggered(id),
    onSuccess: async () => {
      setTriggerError(null);
      await queryClient.invalidateQueries({ queryKey: ['reminders', 'pending'] });
    },
    onError: (error) => {
      if (error instanceof ApiError && error.status === 404) {
        void queryClient.invalidateQueries({ queryKey: ['reminders', 'pending'] });
      }
      setTriggerError(error);
    },
  });

  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), 30_000);
    const onVisible = () => {
      if (document.visibilityState === 'visible') {
        setNow(Date.now());
        void pending.refetch();
      }
    };
    document.addEventListener('visibilitychange', onVisible);
    return () => {
      window.clearInterval(timer);
      document.removeEventListener('visibilitychange', onVisible);
    };
    // 只在挂载时绑定监听，查询引用不参与依赖。
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const due = useMemo(() => {
    return (pending.data ?? [])
      .filter((item: ReminderDeliveryResponse) => {
        if (item.status !== 'Pending' && item.status !== 'Scheduled') return false;
        if (dismissed.includes(item.id)) return false;
        const scheduled = new Date(item.scheduledTime).getTime();
        if (Number.isNaN(scheduled)) return false;
        if (scheduled > now) return false;
        if (now - scheduled > DUE_WINDOW_MS) return false;
        if (!userId) return false;
        return !hasBeenShown(userId, item.id);
      })
      .sort((left, right) => left.scheduledTime.localeCompare(right.scheduledTime));
  }, [pending.data, dismissed, now, userId]);

  useEffect(() => {
    if (!userId || active) return;
    const next = due[0];
    if (!next) return;
    markShown(userId, next.id);
    setActive(next);
    setTriggerError(null);
    trigger.mutate(next.id);
    // trigger 为 useMutation 返回值，语义稳定。
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [due, active, userId]);

  if (!active) return null;

  return (
    <div className={styles.banner} role="alert" aria-live="assertive">
      <div className={styles.bannerHead}>
        <TodoTypeBadge type={active.type} />
        <span className={styles.bannerTitle}>{active.eventTitle}</span>
      </div>
      <div className={styles.bannerMeta}>
        计划时间 {formatDateTime(active.scheduledTime)} · {REMINDER_STATUS_LABELS[active.status]} · 页面内提醒
      </div>
      {triggerError ? (
        <div className="small">
          回传失败：{triggerError instanceof Error ? triggerError.message : '网络异常'}
          <Button
            size="sm"
            variant="ghost"
            loading={trigger.isPending}
            onClick={() => {
              setTriggerError(null);
              trigger.mutate(active.id);
            }}
          >
            重试
          </Button>
        </div>
      ) : null}
      <div className={styles.bannerActions}>
        <Button
          size="sm"
          onClick={() => {
            setDismissed((prev) => [...prev, active.id]);
            setActive(null);
            setTriggerError(null);
            void pending.refetch();
          }}
        >
          知道了
        </Button>
      </div>
    </div>
  );
}
