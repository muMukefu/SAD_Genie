import { Capacitor, registerPlugin, type PluginListenerHandle } from '@capacitor/core';
import type { ReminderDeliveryResponse as Delivery } from '../../api/types';
import { formatDateTime } from '../../shared/lib/datetime';

export const android = Capacitor.getPlatform() === 'android';
export const localLabel = android ? '手机系统通知' : '浏览器通知';
export type PermissionStatus = { enabled: boolean; exact: boolean };
export type PhoneSync = { keys: string[]; enabled: boolean; exact: boolean } | null;
export const phoneSyncKey = ['phone-reminder-sync'] as const;
export const keyOf = (item: Delivery) => item.id + ':' + Date.parse(item.scheduledTime);
export const detailPath = (item: Delivery) => item.kind === 'Class'
  ? '/courses/timetable' : '/todos/' + encodeURIComponent(item.eventId);

export function nativeJobs(items: Delivery[]) {
  return items.filter(item => item.channel === 'LocalNotification'
    && (item.status === 'Scheduled' || item.status === 'Pending')
    && Number.isFinite(Date.parse(item.scheduledTime)))
    .map(item => ({
      key: keyOf(item), at: Date.parse(item.scheduledTime),
      title: item.kind === 'Class' ? '课前提醒' : '待办提醒',
      body: item.eventTitle + (item.classStartTime ? ' · ' + formatDateTime(item.classStartTime) + ' 上课' : ''),
      path: detailPath(item),
    }));
}

export const native = registerPlugin<{
  account(args: { user: string }): Promise<void>;
  status(): Promise<PermissionStatus>;
  allow(): Promise<PermissionStatus>;
  settings(args: { exact: boolean }): Promise<void>;
  sync(args: { user: string; items: ReturnType<typeof nativeJobs>; cutoff: number }): Promise<PermissionStatus & { sent: string[] }>;
  test(args: { user: string }): Promise<void>;
  addListener(event: 'openReminder', fn: (data: { user: string; path: string }) => void): Promise<PluginListenerHandle>;
}>('CampusReminders');
