import { api } from './client';
import type { ReviewStatus } from './types';

export interface ReviewItem {
  commentId: string;
  content: string;
  confidence: number | null;
  negativeCount: number;
  reviewStatus: ReviewStatus;
  isHidden: boolean;
  answerCreatedAt: string;
  firstFeedbackAt: string | null;
  postId: string;
  postTitle: string;
  boardId: string;
  courseName: string;
}

interface ReviewPage {
  items: ReviewItem[];
  total: number;
  page: number;
  pageSize: number;
}

export const adminApi = {
  queue: (page: number, signal?: AbortSignal) =>
    api.get<ReviewPage>('/admin/review-queue', { page, pageSize: 10 }, signal),
  review: ({ item, decision }: { item: ReviewItem; decision: 'pass' | 'reject' }) =>
    api.post<void>(`/admin/reviews/${item.commentId}/${decision}`),
};
