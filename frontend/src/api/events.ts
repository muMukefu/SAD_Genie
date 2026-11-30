import { api } from './client';
import type { TodoPayload, TodoResponse, TodoStatus, TodoType } from './types';

export interface EventFilters {
  type?: TodoType | '';
  from?: string;
  to?: string;
  courseId?: string;
  scope?: string;
  status?: TodoStatus | '';
}

export const eventsApi = {
  list: (filters: EventFilters = {}, signal?: AbortSignal) =>
    api.get<TodoResponse[]>('/events', { ...filters }, signal),
  get: (id: string, signal?: AbortSignal) => api.get<TodoResponse>(`/events/${id}`, undefined, signal),
  create: (payload: TodoPayload) => api.post<TodoResponse>('/events', payload),
  update: (id: string, payload: TodoPayload) => api.put<TodoResponse>(`/events/${id}`, payload),
  remove: (id: string) => api.delete<void>(`/events/${id}`),
  complete: (id: string) => api.post<TodoResponse>(`/events/${id}/complete`),
  subscribe: (id: string) => api.post<void>(`/events/${id}/subscribe`),
  unsubscribe: (id: string) => api.delete<void>(`/events/${id}/subscribe`),
};
