import { Capacitor } from '@capacitor/core';
import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { BrowserRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { ApiError } from './api/client';
import { listenForInstall } from './app/pwa/installPrompt';
import { AppRoutes } from './app/App';
import { ErrorBoundary } from './app/ErrorBoundary';
import { SessionProvider } from './app/session/SessionContext';
import './shared/styles/global.css';

const enablePwa = import.meta.env.PROD && !Capacitor.isNativePlatform();
if (enablePwa && window.isSecureContext) listenForInstall();

const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 30_000,
      refetchOnWindowFocus: true,
      retry: (failureCount, error) => {
        if (error instanceof ApiError) {
          if (error.kind === 'network') return failureCount < 1;
          if (error.status >= 400 && error.status < 500) return false;
        }
        return failureCount < 2;
      },
    },
    mutations: {
      retry: false,
    },
  },
});

const rootElement = document.getElementById('root');
if (!rootElement) throw new Error('缺少 #root 挂载节点');

createRoot(rootElement).render(
  <StrictMode>
    <ErrorBoundary>
      <QueryClientProvider client={queryClient}>
        <SessionProvider>
          <BrowserRouter>
            <AppRoutes />
          </BrowserRouter>
        </SessionProvider>
      </QueryClientProvider>
    </ErrorBoundary>
  </StrictMode>,
);

if (enablePwa && 'serviceWorker' in navigator) {
  window.addEventListener('load', async () => {
    try {
      const registration = await navigator.serviceWorker.register('/sw.js');
      const notifyUpdate = () => {
        if (registration.waiting) {
          window.dispatchEvent(new Event('pwa:update-ready'));
        }
      };

      notifyUpdate();
      registration.addEventListener('updatefound', () => {
        const worker = registration.installing;
        worker?.addEventListener('statechange', () => {
          if (worker.state === 'installed' && navigator.serviceWorker.controller) {
            notifyUpdate();
          }
        });
      });

      document.addEventListener('visibilitychange', () => {
        if (document.visibilityState === 'visible') {
          void registration.update().catch(() => {
            // 更新检查失败时保持当前版本，等下一次可见或启动再试。
          });
        }
      });
    } catch (error: unknown) {
      console.warn('Service Worker 注册失败', error);
    }
  });
}
