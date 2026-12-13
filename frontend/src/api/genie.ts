import { api } from './client';
import type { GenieQueryResponse } from './types';

export const genieApi = {
  commentFeedback: (commentId: string, kind: 'Dislike' | 'Report') =>
    api.post<void>(`/genie/comments/${commentId}/feedback`, { kind }),
  query: (question: string) =>
    api.post<GenieQueryResponse>('/genie/query', { question }, { tzOffsetMinutes: 480 }),
  feedback: (logId: string, liked: boolean) =>
    api.post<void>(`/genie/query/${logId}/feedback`, { liked }),
};
