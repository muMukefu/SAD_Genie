import { api } from './client';
import type {
  CommentResponse,
  CreatePostPayload,
  PostDetailResponse,
  PostsPageResponse,
  PostZone,
} from './types';

export const boardsApi = {
  posts: (boardId: string, zone: PostZone | 'all', page: number, pageSize = 20, signal?: AbortSignal) =>
    api.get<PostsPageResponse>(`/boards/${boardId}/posts`, {
      zone: zone === 'all' ? undefined : zone,
      page,
      pageSize,
    }, signal),
  createPost: (boardId: string, payload: CreatePostPayload) =>
    api.post<PostDetailResponse['post']>(`/boards/${boardId}/posts`, payload),
  post: (postId: string, signal?: AbortSignal) => api.get<PostDetailResponse>(`/posts/${postId}`, undefined, signal),
  comment: (postId: string, content: string) =>
    api.post<CommentResponse>(`/posts/${postId}/comments`, { content }),
  removePost: (postId: string) => api.delete<void>(`/posts/${postId}`),
};
