import { api } from './client';
import type {
  ReminderDeliveryResponse,
  ReminderRuleItem,
  ReminderRuleResponse,
  TodoType,
} from './types';

export const remindersApi = {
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
