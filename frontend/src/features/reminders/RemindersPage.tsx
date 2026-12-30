import { useEffect, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Link, useSearchParams } from 'react-router-dom';
import { remindersApi } from '../../api/reminders';
import type { ReminderChannel, ReminderDeliveryResponse, ReminderRuleResponse, TodoType } from '../../api/types';
import { Badge, TodoTypeBadge } from '../../shared/components/Badges';
import { Button, buttonClass } from '../../shared/components/Button';
import { PageHeader } from '../../shared/components/PageHeader';
import { EmptyState, ErrorState, InlineError, LoadingState } from '../../shared/components/States';
import { Select, TextInput } from '../../shared/components/FormField';
import { formatDateTime, formatOffsetMinutes } from '../../shared/lib/datetime';
import {
  REMINDER_CHANNEL_LABELS,
  REMINDER_CHANNEL_OPTIONS,
  REMINDER_STATUS_LABELS,
  TODO_TYPE_LABELS,
  TODO_TYPE_OPTIONS,
} from '../../shared/lib/labels';
import { SettingsTab } from './SettingsTab';
import { android } from './native';
import styles from './reminders.module.css';

type Tab = 'pending' | 'rules' | 'logs' | 'settings';

const SNOOZE_OPTIONS = [10, 30, 60, 1440];

function deliveryStatusBadge(status: ReminderDeliveryResponse['status']) {
  if (status === 'Triggered') return <Badge tone="success">{REMINDER_STATUS_LABELS[status]}</Badge>;
  if (status === 'Failed') return <Badge tone="danger">{REMINDER_STATUS_LABELS[status]}</Badge>;
  if (status === 'Cancelled') return <Badge tone="neutral">{REMINDER_STATUS_LABELS[status]}</Badge>;
  return <Badge tone="primary">{REMINDER_STATUS_LABELS[status]}</Badge>;
}

function PendingTab() {
  const queryClient = useQueryClient();
  const [snoozeMinutes, setSnoozeMinutes] = useState<Record<string, number>>({});
  const [actionError, setActionError] = useState<unknown>(null);

  const query = useQuery({
    queryKey: ['reminders', 'pending'],
    queryFn: ({ signal }) => remindersApi.pending(signal),
  });

  const snooze = useMutation({
    mutationFn: ({ id, minutes }: { id: string; minutes: number }) => remindersApi.snooze(id, minutes),
    onSuccess: async () => {
      setActionError(null);
      await queryClient.invalidateQueries({ queryKey: ['reminders', 'pending'] });
    },
    onError: (error) => {
      setActionError(error);
      void queryClient.invalidateQueries({ queryKey: ['reminders', 'pending'] });
    },
  });

  if (query.isPending) return <LoadingState label="正在加载待发送提醒…" />;
  if (query.isError) return <ErrorState error={query.error} onRetry={() => void query.refetch()} />;

  const items = query.data
    .filter((item) => item.status === 'Pending' || item.status === 'Scheduled')
    .filter((item, index, list) => list.findIndex((entry) => entry.id === item.id) === index)
    .sort((left, right) => left.scheduledTime.localeCompare(right.scheduledTime));

  return (
    <div className={styles.tabBody}>
      <p className="small muted">
        页面可见时每分钟同步一次，回到前台会补发 15 分钟内的提醒。{android && '需要退出后提醒时，请在规则中选择手机系统通知并在设置中授权。'}
      </p>
      <InlineError error={actionError} />
      {items.length === 0 ? (
        <EmptyState title="没有待发送提醒" description="新建待办，或在设置中启用课前提醒并配置当前学期。" />
      ) : (
        items.map((item) => (
          <article key={item.id} className="card stack" style={{ gap: 8 }}>
            <div className="row">
              {item.kind === 'Class' ? <Badge tone="primary">课前提醒</Badge> : <TodoTypeBadge type={item.type} />}
              {deliveryStatusBadge(item.status)}
              <span className="small muted">{REMINDER_CHANNEL_LABELS[item.channel]}</span>
            </div>
            <Link className="strong" to={item.kind === 'Class' ? `/courses/${item.courseOfferingId}` : `/todos/${item.eventId}`}>
              {item.eventTitle}
            </Link>
            <span className="small muted">计划时间 {formatDateTime(item.scheduledTime)}</span>
            {item.classStartTime ? <span className="small muted">上课时间 {formatDateTime(item.classStartTime)}</span> : null}
            <div className="row">
              <label className="small muted" htmlFor={`snooze-${item.id}`}>
                稍后提醒
              </label>
              <Select
                id={`snooze-${item.id}`}
                value={snoozeMinutes[item.id] ?? 10}
                onChange={(event) =>
                  setSnoozeMinutes((prev) => ({ ...prev, [item.id]: Number(event.target.value) }))
                }
                style={{ width: 140 }}
              >
                {SNOOZE_OPTIONS.map((minutes) => (
                  <option key={minutes} value={minutes}>
                    {formatOffsetMinutes(minutes)}后
                  </option>
                ))}
              </Select>
              <Button
                size="sm"
                variant="secondary"
                loading={snooze.isPending && snooze.variables?.id === item.id}
                onClick={() => snooze.mutate({ id: item.id, minutes: snoozeMinutes[item.id] ?? 10 })}
              >
                推迟
              </Button>
            </div>
          </article>
        ))
      )}
    </div>
  );
}

function RuleTypeEditor({ type, initial }: { type: TodoType; initial: ReminderRuleResponse[] }) {
  const queryClient = useQueryClient();
  const [offsets, setOffsets] = useState<number[]>(initial.map((rule) => rule.offsetMinutes));
  const [channel, setChannel] = useState<ReminderChannel>(initial[0]?.channel ?? (android ? 'LocalNotification' : 'InApp'));
  const [draftOffset, setDraftOffset] = useState('30');
  const [localError, setLocalError] = useState<string | null>(null);
  const [savedRules, setSavedRules] = useState<string | null>(null);
  const currentRules = JSON.stringify(offsets.map((offsetMinutes) => ({ offsetMinutes, channel })));

  const mutation = useMutation({
    mutationFn: async (rules: { offsetMinutes: number; channel: ReminderChannel }[]) => {
      const startedAt = performance.now();
      try {
        return await remindersApi.replaceRules(type, rules);
      } finally {
        // Keep quick requests from producing a one-frame opacity flash.
        const remaining = 150 - (performance.now() - startedAt);
        if (remaining > 0) await new Promise<void>((resolve) => window.setTimeout(resolve, remaining));
      }
    },
    onSuccess: async (_data, rules) => {
      setLocalError(null);
      setSavedRules(JSON.stringify(rules));
      await queryClient.invalidateQueries({ queryKey: ['reminders', 'rules'] });
      await queryClient.invalidateQueries({ queryKey: ['reminders', 'pending'] });
    },
  });

  function addOffset() {
    const value = Number(draftOffset);
    if (!Number.isInteger(value) || value < 0 || value > 525600) {
      setLocalError('提前量需为 0–525600 的整数（分钟）');
      return;
    }
    if (offsets.includes(value)) {
      setLocalError('该提前量已存在');
      return;
    }
    setOffsets((prev) => [...prev, value].sort((a, b) => b - a));
    setLocalError(null);
    setDraftOffset('30');
  }

  function save() {
    if (mutation.isPending) return;
    if (offsets.length === 0) {
      setLocalError('请先点击“添加”将提前量加入规则列表，再保存');
      return;
    }
    setLocalError(null);
    setSavedRules(null);
    mutation.mutate(offsets.map((offsetMinutes) => ({ offsetMinutes, channel })));
  }

  return (
    <section className="card stack">
      <div className="row-between">
        <h2 className="section-title">{TODO_TYPE_LABELS[type]}</h2>
        <span className="small muted">{offsets.length > 0 ? `${offsets.length} 条规则` : '使用后端默认规则'}</span>
      </div>

      {offsets.length === 0 ? (
        <p className="small muted">未配置时由后端按类型默认规则生成提醒。</p>
      ) : (
        <div className="stack" style={{ gap: 8 }}>
          {offsets.map((offset) => (
            <div key={offset} className={styles.ruleRow}>
              <span>{offset === 0 ? '到点提醒（0 分钟）' : <>截止前 {formatOffsetMinutes(offset)}（{offset} 分钟）</>}</span>
              <Button
                size="sm"
                variant="ghost"
                onClick={() => setOffsets((prev) => prev.filter((value) => value !== offset))}
              >
                移除
              </Button>
            </div>
          ))}
        </div>
      )}

      <div className={styles.ruleEditor}>
        <p className="small muted">输入提前量后点击“添加”，确认上方出现规则，再点击下方保存。</p>
        <div className="row">
          <label className="small muted" htmlFor={`rule-offset-${type}`}>
            新增提前量（分钟）
          </label>
          <TextInput
            id={`rule-offset-${type}`}
            type="number"
            min={0}
            max={525600}
            value={draftOffset}
            className={styles.offsetInput}
            onChange={(event) => setDraftOffset(event.target.value)}
          />
          <Button size="sm" variant="secondary" onClick={addOffset}>
            添加
          </Button>
        </div>
        <div className="row">
          <label className="small muted" htmlFor={`rule-channel-${type}`}>
            提醒渠道
          </label>
          <Select
            id={`rule-channel-${type}`}
            value={channel}
            onChange={(event) => setChannel(event.target.value as ReminderChannel)}
            style={{ width: 180 }}
          >
            {REMINDER_CHANNEL_OPTIONS.map(([value, label]) => (
              <option key={value} value={value} disabled={value === 'Push'}>
                {label}
              </option>
            ))}
          </Select>
        </div>
      </div>

      <InlineError error={localError ?? mutation.error} />
      <div className="row">
        <Button size="sm" className={styles.ruleSaveButton} aria-disabled={mutation.isPending || undefined} onClick={save}>
          保存{TODO_TYPE_LABELS[type]}规则
        </Button>
        <span className="small muted">保存会整体替换该类型的规则并重建现有事件提醒。</span>
      </div>
      <div className={styles.ruleSaveStatus} role="status">{savedRules === currentRules ? `${TODO_TYPE_LABELS[type]}规则已保存` : '\u00a0'}</div>
    </section>
  );
}

function RulesTab() {
  const query = useQuery({
    queryKey: ['reminders', 'rules'],
    queryFn: ({ signal }) => remindersApi.rules(signal),
  });

  if (query.isPending) return <LoadingState label="正在加载提醒规则…" />;
  if (query.isError) return <ErrorState error={query.error} onRetry={() => void query.refetch()} />;

  return (
    <div className={styles.tabBody}>
      <p className="small muted">按待办类型整体替换提醒规则；提前量为截止前分钟数。</p>
      <div className={styles.rulesGrid}>
        {TODO_TYPE_OPTIONS.map(([type]) => {
          const initial = query.data.filter((rule) => rule.type === type);
          return (
            <RuleTypeEditor
              key={type}
              type={type}
              initial={initial}
            />
          );
        })}
      </div>
    </div>
  );
}

function LogsTab() {
  const query = useQuery({
    queryKey: ['reminders', 'logs'],
    queryFn: ({ signal }) => remindersApi.logs(100, signal),
  });

  if (query.isPending) return <LoadingState label="正在加载提醒历史…" />;
  if (query.isError) return <ErrorState error={query.error} onRetry={() => void query.refetch()} />;

  return (
    <div className={styles.tabBody}>
      {query.data.length === 0 ? (
        <EmptyState title="还没有提醒历史" description="提醒触发或失败后会记录在这里。" />
      ) : (
        <section className="card">
          {query.data.map((item) => (
            <div key={item.id} className={styles.logRow}>
              <div className="row-between">
                <Link to={item.kind === 'Class' ? `/courses/${item.courseOfferingId}` : `/todos/${item.eventId}`} className="strong">
                  {item.eventTitle}
                </Link>
                {deliveryStatusBadge(item.status)}
              </div>
              <div className={styles.logMeta}>
                {item.kind === 'Class' ? <Badge tone="primary">课前提醒</Badge> : <TodoTypeBadge type={item.type} />}
                <span>{REMINDER_CHANNEL_LABELS[item.channel]}</span>
                <span>计划 {formatDateTime(item.scheduledTime)}</span>
              </div>
            </div>
          ))}
        </section>
      )}
    </div>
  );
}

export function RemindersPage() {
  const [params] = useSearchParams();
  const [tab, setTab] = useState<Tab>(params.get('tab') === 'settings' ? 'settings' : 'pending');
  useEffect(() => {
    if (params.get('tab') === 'settings') setTab('settings');
  }, [params]);
  const tabs: { key: Tab; label: string }[] = [
    { key: 'pending', label: '待发送' },
    { key: 'rules', label: '规则' },
    { key: 'logs', label: '历史' },
    { key: 'settings', label: '设置' },
  ];

  return (
    <div className="page">
      <PageHeader
        title="提醒"
        subtitle="站内待提醒、按类型的提醒规则，以及已触发/失败历史。"
        backTo="/me"
        backLabel="返回我的"
      />

      <div className="row" role="tablist" aria-label="提醒分区">
        {tabs.map((item) => (
          <button
            key={item.key}
            type="button"
            role="tab"
            aria-selected={tab === item.key}
            className={buttonClass(tab === item.key ? 'primary' : 'secondary', 'sm')}
            onClick={() => setTab(item.key)}
          >
            {item.label}
          </button>
        ))}
      </div>

      {tab === 'pending' ? <PendingTab /> : null}
      {tab === 'rules' ? <><Button size="sm" variant="secondary" onClick={() => setTab('settings')}>设置课前提醒规则</Button><RulesTab /></> : null}
      {tab === 'logs' ? <LogsTab /> : null}
      {tab === 'settings' ? <SettingsTab /> : null}
    </div>
  );
}
