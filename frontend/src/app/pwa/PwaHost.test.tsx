// @vitest-environment jsdom
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { act, cleanup, fireEvent, render, screen } from '@testing-library/react';
import { PwaHost } from './PwaHost';
import { getPrompt, listenForInstall } from './installPrompt';

let stop: () => void;
beforeEach(() => { stop = listenForInstall(); });
afterEach(() => {
  cleanup();
  stop();
  window.localStorage.clear();
  vi.restoreAllMocks();
});

function offer(outcome: 'accepted' | 'dismissed' = 'accepted') {
  const prompt = vi.fn().mockResolvedValue(undefined);
  const event = Object.assign(new Event('beforeinstallprompt', { cancelable: true }), {
    prompt, userChoice: Promise.resolve({ outcome }),
  });
  fireEvent(window, event);
  expect(event.defaultPrevented).toBe(true);
  return prompt;
}

it('登录页收到的安装事件可以在进入应用后使用，且只使用一次', async () => {
  const prompt = offer();
  render(<PwaHost />);
  await act(async () => { fireEvent.click(screen.getByText('安装')); });
  expect(prompt).toHaveBeenCalledTimes(1);
  expect(getPrompt()).toBeNull();
  expect(screen.queryByText('安装')).toBeNull();
});

it('取消系统安装后清除按钮，并在 14 天内免打扰', async () => {
  const now = Date.now();
  const clock = vi.spyOn(Date, 'now').mockReturnValue(now);
  render(<PwaHost />);
  offer('dismissed');
  await act(async () => { fireEvent.click(screen.getByText('安装')); });
  expect(getPrompt()).toBeNull();
  expect(screen.queryByText('安装')).toBeNull();
  offer();
  expect(screen.queryByText('安装')).toBeNull();
  clock.mockReturnValue(now + 14 * 86400000);
  offer();
  expect(screen.getByText('安装')).toBeTruthy();
});

it('登录前已安装时不再展示旧提示', () => {
  offer();
  fireEvent(window, new Event('appinstalled'));
  render(<PwaHost />);
  expect(screen.queryByText('安装')).toBeNull();
});

it('安装失败后仅响应新的浏览器事件', async () => {
  render(<PwaHost />);
  offer().mockRejectedValueOnce(new Error('unavailable'));
  await act(async () => { fireEvent.click(screen.getByText('安装')); });
  expect(screen.queryByText('安装')).toBeNull();
  offer();
  expect(screen.getByText('安装')).toBeTruthy();
});
