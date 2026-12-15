import type { ReminderDeliveryResponse } from '../../api/types';

export function browserNotificationPermission(): NotificationPermission | 'unsupported' {
  return typeof Notification === 'undefined' ? 'unsupported' : Notification.permission;
}

export async function requestBrowserNotifications(): Promise<NotificationPermission | 'unsupported'> {
  if (typeof Notification === 'undefined') return 'unsupported';
  return Notification.requestPermission();
}

export function showBrowserNotification(item: ReminderDeliveryResponse, userId: string): boolean {
  if (browserNotificationPermission() !== 'granted') return false;
  try {
    new Notification(item.kind === 'Class' ? '课前提醒' : '待办提醒', {
      body: item.eventTitle,
      tag: `genie:${userId}:${item.id}`,
    });
    return true;
  } catch {
    return false;
  }
}
