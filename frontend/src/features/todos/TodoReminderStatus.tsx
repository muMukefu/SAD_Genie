import { skipToken, useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import type { TodoResponse } from '../../api/types';
import { remindersApi } from '../../api/reminders';
import { formatDateTime } from '../../shared/lib/datetime';
import { keyOf, phoneSyncKey, type PhoneSync } from '../reminders/native';

// ReminderHost owns the requests and the native sync. Observe its results without polling twice.
export function TodoReminderStatus({ todo }: { todo: Pick<TodoResponse, 'id' | 'dueTime'> }) {
  const pending = useQuery({
    queryKey: ['reminders', 'pending'], queryFn: ({ signal }) => remindersApi.pending(signal), enabled: false,
  });
  const { data: phone } = useQuery<PhoneSync>({ queryKey: phoneSyncKey, queryFn: skipToken });
  const now = Date.now();
  const next = pending.data?.find(item => item.eventId === todo.id && Date.parse(item.scheduledTime) > now);
  function summary() {
    if (pending.isError) return '提醒计划加载失败，请检查网络';
    if (!pending.data) return '正在获取提醒计划…';
    if (!next) return todo.dueTime && Date.parse(todo.dueTime) <= now ? '已到截止时间' : '暂无后续提醒，请检查规则和免打扰时段';
    const at = formatDateTime(next.scheduledTime);
    if (next.channel === 'InApp') return at + ' · 仅应用内弹窗';
    if (phone === null) return at + ' · 同步失败，仅前台弹窗';
    if (!phone?.keys.includes(keyOf(next))) return at + ' · 正在同步到手机…';
    if (!phone.enabled) return at + ' · 未授权通知，仅前台弹窗';
    return at + (phone.exact ? ' · 已同步到手机' : ' · 已同步，未开启精确定时，可能延迟');
  }
  return <><span role="status">{summary()}</span>{' '}<Link to="/me/reminders?tab=settings">提醒设置</Link></>;
}
