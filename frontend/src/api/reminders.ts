import { api } from './client';
import type {
  ReminderDeliveryResponse,
  ReminderSettings,
  ReminderRuleItem,
  ReminderRuleResponse,
  TodoType,
} from './types';

export const remindersApi = {
  getSettings: (signal?: AbortSignal) => api.get<ReminderSettings>('/reminders/settings', undefined, signal),
  updateSettings: (payload: ReminderSettings) => api.put<ReminderSettings>('/reminders/settings', payload),
  pending: (signal?: AbortSignal) => api.get<ReminderDeliveryResponse[]>('/reminders/pending', undefined, signal),
  triggered: (deliveryId: string) => api.post<void>(`/reminders/${deliveryId}/triggered`),
  snooze: (deliveryId: string, snoozeMinutes: number) =>
    api.post<void>(`/reminders/${deliveryId}/snooze`, { snoozeMinutes }),
  rules: (signal?: AbortSignal) => api.get<ReminderRuleResponse[]>('/reminders/rules', undefined, signal),
  replaceRules: (type: TodoType, rules: ReminderRuleItem[]) =>
    api.put<ReminderRuleResponse[]>('/reminders/rules', { type, rules }),
  logs: (limit = 100, signal?: AbortSignal) =>
    api.get<ReminderDeliveryResponse[]>('/reminders/logs', { limit }, signal),
};
