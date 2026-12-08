import { api } from './client';
import type { HomeTimelineResponse } from './types';

export const homeApi = {
  timeline: (signal?: AbortSignal) => api.get<HomeTimelineResponse>('/home/timeline', { tzOffsetMinutes: 480 }, signal),
};
