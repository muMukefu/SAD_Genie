import { api } from './client';
import type {
  CourseResponse,
  CourseScheduleResponse,
  CreateCoursePayload,
  IcsCourseDraft,
  IcsImportConfirmResponse,
  IcsImportPreviewResponse,
  ImportHistoryItem,
  TodoResponse,
  UpdateCoursePayload,
  UrpTermOption,
  WeekScheduleInput,
} from './types';

export const coursesApi = {
  termCalendar: (academicYear: string, semester: string, signal?: AbortSignal) =>
    api.get<{ academicYear: string; semester: string; firstWeekMonday: string }>('/courses/terms/calendar', { academicYear, semester }, signal),
  list: (signal?: AbortSignal) => api.get<CourseResponse[]>('/courses', undefined, signal),
  create: (payload: CreateCoursePayload) => api.post<CourseResponse>('/courses', payload),
  update: (courseId: string, payload: UpdateCoursePayload) =>
    api.put<CourseResponse>(`/courses/${courseId}`, payload),
  remove: (courseId: string) => api.delete<void>(`/courses/${courseId}`),
  confirm: (courseId: string) => api.post<CourseResponse>(`/courses/${courseId}/confirm`),
  schedule: (courseId: string, signal?: AbortSignal) =>
    api.get<CourseScheduleResponse[]>(`/courses/${courseId}/schedule`, undefined, signal),
  enroll: (courseId: string) => api.post<void>(`/courses/${courseId}/enroll`),
  events: (courseId: string, type?: string, signal?: AbortSignal) =>
    api.get<TodoResponse[]>(`/courses/${courseId}/events`, type ? { type } : undefined, signal),

  fetchTerms: (studentId: string, password: string, signal?: AbortSignal) =>
    api
      .post<{ terms: UrpTermOption[] }>('/courses/import/fetch/terms', { studentId, password }, undefined, signal)
      .then((response) => response.terms),
  fetchUrpPreview: (studentId: string, password: string, termName?: string, signal?: AbortSignal) =>
    api.post<IcsImportPreviewResponse>(
      '/courses/import/fetch',
      { studentId, password, termName: termName || null },
      undefined,
      signal,
    ),
  previewIcs: (
    formData: FormData,
    options: { academicYear?: string; semester?: string; firstMonday?: string },
    signal?: AbortSignal,
  ) => api.upload<IcsImportPreviewResponse>('/courses/import/ics', formData, options, signal),
  confirmImport: (source: string, courses: IcsCourseDraft[], firstWeekMonday?: string | null) =>
    api.post<IcsImportConfirmResponse>('/courses/import/ics/confirm', { source, courses, firstWeekMonday }),
  importHistory: (signal?: AbortSignal) =>
    api.get<ImportHistoryItem[]>('/courses/import/history', undefined, signal),
  addSchedule: (courseId: string, schedule: WeekScheduleInput) =>
    api.post<CourseScheduleResponse[]>(`/courses/${courseId}/schedules`, { schedules: [schedule] }),
  updateSchedule: (courseId: string, id: string, schedule: WeekScheduleInput) =>
    api.put<CourseScheduleResponse>(`/courses/${courseId}/schedules/${id}`, schedule),
  deleteSchedule: (courseId: string, id: string) =>
    api.delete<void>(`/courses/${courseId}/schedules/${id}`),
  batchUnenroll: (courseIds: string[]) =>
    api.post<{ requestedCount: number; distinctCount: number; deletedCount: number }>(
      '/courses/batch-unenroll', { courseIds },
    ),
};
