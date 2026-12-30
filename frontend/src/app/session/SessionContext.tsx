import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { UNAUTHORIZED_EVENT } from '../../api/client';
import { android, native } from '../../features/reminders/native';
import type { AuthResponse } from '../../api/types';
import { clearStoredSession, readStoredSession, writeStoredSession } from '../../shared/lib/sessionStorage';

interface SessionContextValue {
  session: AuthResponse | null;
  signIn: (session: AuthResponse) => void;
  signOut: () => void;
}

const SessionContext = createContext<SessionContextValue | null>(null);

export function SessionProvider({ children }: { children: ReactNode }) {
  const queryClient = useQueryClient();
  const [session, setSession] = useState<AuthResponse | null>(() => readStoredSession());

  const signIn = useCallback((next: AuthResponse) => {
    if (android) void native.account({ user: next.userId }).catch(console.error);
    queryClient.clear();
    writeStoredSession(next);
    setSession(next);
  }, [queryClient]);

  const signOut = useCallback(() => {
    if (android) void native.account({ user: '' }).catch(console.error);
    clearStoredSession();
    setSession(null);
    queryClient.cancelQueries();
    queryClient.clear();
  }, [queryClient]);

  useEffect(() => {
    const handleUnauthorized = () => {
      signOut();
    };
    window.addEventListener(UNAUTHORIZED_EVENT, handleUnauthorized);
    return () => window.removeEventListener(UNAUTHORIZED_EVENT, handleUnauthorized);
  }, [signOut]);

  // 标签页重新可见时校验会话是否已过期。
  useEffect(() => {
    const handleVisibility = () => {
      if (document.visibilityState !== 'visible') return;
      const stored = readStoredSession();
      if (session && !stored) signOut();
    };
    document.addEventListener('visibilitychange', handleVisibility);
    return () => document.removeEventListener('visibilitychange', handleVisibility);
  }, [session, signOut]);

  const value = useMemo(() => ({ session, signIn, signOut }), [session, signIn, signOut]);

  return <SessionContext.Provider value={value}>{children}</SessionContext.Provider>;
}

export function useSession(): SessionContextValue {
  const context = useContext(SessionContext);
  if (!context) throw new Error('useSession 必须在 SessionProvider 内使用');
  return context;
}
