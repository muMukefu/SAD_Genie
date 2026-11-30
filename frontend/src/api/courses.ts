import { api } from './client';
import type { CourseResponse, CreateCoursePayload, TodoResponse } from './types';

export const coursesApi = {
  list: (signal?: AbortSignal) => api.get<CourseResponse[]>('/courses', undefined, signal),
  create: (payload: CreateCoursePayload) => api.post<CourseResponse>('/courses', payload),
  enroll: (courseId: string) => api.post<void>(`/courses/${courseId}/enroll`),
  events: (courseId: string, type?: string) =>
    api.get<TodoResponse[]>(`/courses/${courseId}/events`, type ? { type } : undefined),
};
