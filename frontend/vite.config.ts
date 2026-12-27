import { loadEnv } from 'vite';
import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

// 代理目标由 Vite 配置进程读取 API_PROXY_TARGET，默认指向本地后端。
export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), '');
  const proxyTarget = process.env.API_PROXY_TARGET || env.API_PROXY_TARGET || 'http://localhost:5220';

  return {
    plugins: [react()],
    build: { manifest: 'shell-assets.json' },
    server: {
      port: 5173,
      proxy: {
        // 浏览器请求同源 /api，保留 /api 前缀转发到后端。
        '/api': {
          target: proxyTarget,
          changeOrigin: true,
        },
      },
    },
    preview: {
      port: 4173,
    },
    test: {
      environment: 'node',
      include: ['src/**/*.test.ts', 'src/**/*.test.tsx'],
    },
  };
});
