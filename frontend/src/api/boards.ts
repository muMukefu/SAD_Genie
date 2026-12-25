import { api } from './client';
import type {
  CommentResponse,
  CourseTag,
  LikeResponse,
  FavoriteResponse,
  CreatePostPayload,
  PostDetailResponse,
  PostsPageResponse,
  PostZone,
} from './types';

export interface CommunitySearchResponse {
  query: string;
  summary: string | null;
  summaryPostCount: number;
  items: {
    postId: string;
    title: string;
    excerpt: string;
    authorNickname: string;
    boardName: string | null;
    courseTags: string[];
    createdAt: string;
    matchType: 'Exact' | 'Similar';
    similarity: number | null;
    url: string;
  }[];
}

interface Community {
  hot: { id: string; count: number }[];
  followed: string[];
  unread: number;
}

interface Activity {
  id: string;
  postId: string;
  title: string;
  createdAt: string;
  nickname?: string;
  readAt?: string | null;
  content: string | null;
}

export const boardsApi = {
  searchCommunity: (filters: { q: string; zone?: PostZone; courseTag?: string; limit?: number }, signal?: AbortSignal) =>
    api.get<CommunitySearchResponse>('/community/search', filters, signal),
  community: (signal?: AbortSignal) => api.get<Community>('/community', undefined, signal),
  follow: (id: string, active: boolean) => active
    ? api.put<void>(`/community/follows/${id}`) : api.delete<void>(`/community/follows/${id}`),
  activity: (view: 'comments' | 'messages', page: number, signal?: AbortSignal) =>
    api.get<{ items: Activity[]; total: number }>(`/community/${view}`, { page }, signal),
  read: (id?: string) => api.put<void>('/community/messages/read' + (id ? '?id=' + id : '')),
  highlight: (id: string, isPinned: boolean, isFeatured: boolean) =>
    api.put<void>(`/community/highlights/${id}`, { isPinned, isFeatured }),
  tags: (signal?: AbortSignal) => api.get<CourseTag[]>('/course-tags', undefined, signal),
  feed: (filters: { page: number; zone?: PostZone; sort: string; courseId?: string; search?: string }, signal?: AbortSignal) =>
    api.get<PostsPageResponse>('/posts', { ...filters, pageSize: 10 }, signal),
  publish: (payload: CreatePostPayload) => api.post<PostDetailResponse['post']>('/posts', payload),
  posts: (boardId: string, zone: PostZone | 'all', page: number, pageSize = 20, signal?: AbortSignal) =>
    api.get<PostsPageResponse>(`/boards/${boardId}/posts`, {
      zone: zone === 'all' ? undefined : zone,
      page,
      pageSize,
    }, signal),
  searchPosts: (boardId: string, keyword: string, page: number, pageSize = 20, signal?: AbortSignal, zone?: PostZone) =>
    api.get<PostsPageResponse>('/posts', { boardId, search: keyword, zone, page, pageSize }, signal),
  favorites: (page: number, signal?: AbortSignal) => api.get<PostsPageResponse>('/posts/favorites', { page, pageSize: 10 }, signal),
  liked: (page: number, signal?: AbortSignal) => api.get<PostsPageResponse>('/posts/liked', { page, pageSize: 10 }, signal),
  addFavorite: (postId: string) => api.put<FavoriteResponse>(`/posts/${postId}/favorite`),
  removeFavorite: (postId: string) => api.delete<FavoriteResponse>(`/posts/${postId}/favorite`),
  likePost: (postId: string) => api.post<LikeResponse>(`/posts/${postId}/like`),
  deleteComment: (commentId: string) => api.delete<void>(`/posts/comments/${commentId}`),
  post: (postId: string, signal?: AbortSignal) => api.get<PostDetailResponse>(`/posts/${postId}`, undefined, signal),
  comment: (postId: string, content: string, parentCommentId?: string) =>
    api.post<CommentResponse>(`/posts/${postId}/comments`, { content, parentCommentId }),
  removePost: (postId: string) => api.delete<void>(`/posts/${postId}`),
};
