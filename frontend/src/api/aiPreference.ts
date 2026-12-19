import { api } from './client';

export interface AiPreference {
  AiReplyDefaultEnabled: boolean;
  AiReplyDelayMinutes: number;
  AiProvider: 'School' | 'Custom';
  AiBaseUrl: string | null;
  AiModel: string | null;
  HasCustomCredential: boolean;
  DailyQuota: { Limit: number; Used: number; Date: string };
}

const path = '/users/me/ai-preference';
export const aiPreferenceApi = {
  get: (signal?: AbortSignal) => api.get<AiPreference>(path, undefined, signal),
  save: (value: Pick<AiPreference, 'AiReplyDefaultEnabled' | 'AiReplyDelayMinutes' | 'AiProvider'>) => api.put<void>(path, value),
  saveCredential: (value: { BaseUrl: string; Model: string; ApiKey: string }) => api.post<void>('/users/me/ai-credential', value),
  clearCredential: () => api.delete<void>('/users/me/ai-credential'),
};
