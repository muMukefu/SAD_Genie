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

function versions(course: CourseResponse, suffix = '') {
  return `revision${suffix}=${course.revision ?? 0}&scheduleRevision${suffix}=${course.scheduleRevision ?? 0}`;
}

export const coursesApi = {
  termVersion: (academicYear: string, semester: string) =>
    api.get<number>('/courses/terms/version', {academicYear, semester}),
  termCalendar: (academicYear: string, semester: string, signal?: AbortSignal) =>
    api.get<{ academicYear: string; semester: string; firstWeekMonday: string }>('/courses/terms/calendar', { academicYear, semester }, signal),
  list: (signal?: AbortSignal) => api.get<CourseResponse[]>('/courses', undefined, signal),
  lookup: (code: string) => api.get<{name:string; teacher:string|null; academicYear:string; semester:string; schedules:WeekScheduleInput[]} | null>('/courses/lookup', {code}),
  create: (payload: CreateCoursePayload, version: number) => api.post<CourseResponse>(`/courses?scheduleRevision=${version}`, payload),
  update: (course: CourseResponse, payload: UpdateCoursePayload) =>
    api.put<CourseResponse>(`/courses/${course.id}?${versions(course)}`, payload),
  remove: (course: CourseResponse) => api.delete<void>(`/courses/${course.id}?${versions(course)}`),
  confirm: (course: CourseResponse) => api.post<CourseResponse>(`/courses/${course.id}/confirm?${versions(course)}`),
  schedule: (courseId: string, signal?: AbortSignal) =>
    api.get<CourseScheduleResponse[]>(`/courses/${courseId}/schedule`, undefined, signal),
  enroll: (courseId: string, scheduleRevision: number) => api.post<void>(`/courses/${courseId}/enroll?scheduleRevision=${scheduleRevision}`),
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
  planImport: (token: string, courses: IcsCourseDraft[], sourceKey: string) =>
    api.post<{token: string; changes: string[]}>('/courses/import/plan', { token, courses, sourceKey }),
  confirmImport: (token: string) =>
    api.post<IcsImportConfirmResponse>('/courses/import/ics/confirm', { token }),
  importHistory: (signal?: AbortSignal) =>
    api.get<ImportHistoryItem[]>('/courses/import/history', undefined, signal),
  addSchedule: (course: CourseResponse, schedule: WeekScheduleInput) =>
    api.post<CourseScheduleResponse[]>(`/courses/${course.id}/schedules?${versions(course)}`, { schedules: [schedule] }),
  updateSchedule: (course: CourseResponse, id: string, schedule: WeekScheduleInput) =>
    api.put<CourseScheduleResponse>(`/courses/${course.id}/schedules/${id}?${versions(course)}`, schedule),
  deleteSchedule: (course: CourseResponse, id: string) =>
    api.delete<void>(`/courses/${course.id}/schedules/${id}?${versions(course)}`),
  batchUnenroll: (courses: CourseResponse[]) =>
    api.post<{ requestedCount: number; distinctCount: number; deletedCount: number }>(
      `/courses/batch-unenroll?${courses.map(c => versions(c, '.' + c.id)).join('&')}`, { courseIds: courses.map(c => c.id) },
    ),
};
