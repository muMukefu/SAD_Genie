import { api } from './client';

export interface Overview {
  users: number; posts: number; comments: number; muted: number; pending: number; reviews: number;
  trend: { date: string; posts: number; comments: number }[];
}
export interface Report {
  id: string; postId: string; commentId?: string | null; author: string; reporter: string;
  postTitle: string; content: string; reason: string; createdUtc: string; resolution?: string;
  state: 'Pending' | 'Dismissed' | 'Withdrawn' | 'Removed';
}
export interface Member {
  id: string; nickname: string; email: string; role: 'Admin' | 'Student';
  postCount: number; isMuted: boolean; muteReason: string | null;
}
export interface Publication {
  id: string; postId: string; title: string; content: string; author: string; createdAt: string;
  replyCount?: number; isPinned?: boolean; isFeatured?: boolean; zone?: 'QnA' | 'Casual';
}
export interface ActionLog {
  id: number; actor: string; action: string; target: string; targetId: string; actorId: string;
  reason: string | null; createdUtc: string;
}
interface Page<T> { page: number; pageSize: number; total: number; items: T[] }
export interface Sections { users: Member; reports: Report; actions: ActionLog; content: Publication }

export const moderationApi = {
  overview: (signal?: AbortSignal) => api.get<Overview>('/admin/overview', undefined, signal),
  page: <K extends keyof Sections>(section: K, page: number, search: string, alternate: boolean, signal?: AbortSignal) =>
    api.get<Page<Sections[K]>>(`/admin/${section}`, { page, search: search || undefined,
      closed: section === 'reports' ? alternate : undefined, comments: section === 'content' ? alternate : undefined }, signal),
  report: (postId: string, commentId: string | null, reason: string) =>
    api.post<void>('/reports', { postId, commentId, reason }),
  decide: (id: string, operation: 'dismiss' | 'remove', reason: string) =>
    api.post<void>(`/admin/reports/${id}/${operation}`, { reason }),
  remove: (postId: string, commentId: string | null, reason: string) =>
    api.post<void>('/admin/remove', { postId, commentId, reason }),
  changeUser: (id: string, operation: 'mute' | 'unmute' | 'promote' | 'demote', reason: string) =>
    api.post<void>(`/admin/users/${id}/${operation}`, { reason }),
};
