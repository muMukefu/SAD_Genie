import { api } from './client';
import type { HomeTimelineResponse, TodoResponse, TodoType } from './types';

export type AgendaRange = 1 | 3 | 7;

interface Agenda {
  from: string;
  to: string;
  dayCount: number;
  missingCalendars: string[];
  days: {
    date: string;
    dayOfWeek: number;
    courses: {
      courseId: string;
      scheduleId: string;
      courseName: string;
      teacher: string | null;
      classroom: string | null;
      startPeriod: number;
      endPeriod: number;
      week: number;
      startTime: string;
      endTime: string;
    }[];
    todos: TodoResponse[];
  }[];
}

export const homeApi = {
  agenda: (days: AgendaRange, type: TodoType | '', signal?: AbortSignal) =>
    api.get<Agenda>('/home/agenda', { days, type: type || undefined, tzOffsetMinutes: 480 }, signal),
  timeline: (signal?: AbortSignal) => api.get<HomeTimelineResponse>('/home/timeline', { tzOffsetMinutes: 480 }, signal),
};
