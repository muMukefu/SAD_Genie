import { api } from './client';
import type {
  CommentResponse,
  LikeResponse,
  FavoriteResponse,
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
  searchPosts: (boardId: string, keyword: string, page: number, pageSize = 20, signal?: AbortSignal, zone?: PostZone) =>
    api.get<PostsPageResponse>('/posts', { boardId, search: keyword, zone, page, pageSize }, signal),
  favorites: (page: number, signal?: AbortSignal) => api.get<PostsPageResponse>('/posts/favorites', { page, pageSize: 10 }, signal),
  addFavorite: (postId: string) => api.put<FavoriteResponse>(`/posts/${postId}/favorite`),
  removeFavorite: (postId: string) => api.delete<FavoriteResponse>(`/posts/${postId}/favorite`),
  likePost: (postId: string) => api.post<LikeResponse>(`/posts/${postId}/like`),
  deleteComment: (commentId: string) => api.delete<void>(`/posts/comments/${commentId}`),
  createPost: (boardId: string, payload: CreatePostPayload) =>
    api.post<PostDetailResponse['post']>(`/boards/${boardId}/posts`, payload),
  post: (postId: string, signal?: AbortSignal) => api.get<PostDetailResponse>(`/posts/${postId}`, undefined, signal),
  comment: (postId: string, content: string) =>
    api.post<CommentResponse>(`/posts/${postId}/comments`, { content }),
  removePost: (postId: string) => api.delete<void>(`/posts/${postId}`),
};
