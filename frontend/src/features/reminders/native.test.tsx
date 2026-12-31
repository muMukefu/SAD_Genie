// @vitest-environment jsdom
import { afterEach, describe, expect, it, vi } from 'vitest';
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { remindersApi } from '../../api/reminders';
import type { ReminderDeliveryResponse as Delivery } from '../../api/types';
import { keyOf, nativeJobs } from './native';
import { ReminderHost } from './ReminderHost';
import { PhoneSettings } from './PhoneSettings';
import { TodoReminderStatus } from '../todos/TodoReminderStatus';

const phone = vi.hoisted(() => ({
  account: vi.fn().mockResolvedValue(undefined),
  addListener: vi.fn().mockResolvedValue({ remove: vi.fn() }),
  sync: vi.fn(), status: vi.fn(), allow: vi.fn(), test: vi.fn(),
}));
vi.mock('@capacitor/core', () => ({
  Capacitor: { getPlatform: () => 'android', isNativePlatform: () => true }, registerPlugin: () => phone,
}));
vi.mock('../../app/session/SessionContext', () => ({ useSession: () => ({ session: { userId: 'alice' } }) }));

const item = (delay: number): Delivery => ({
  id: 'one', eventId: 'todo1', type: 'Custom', eventTitle: '提交作业', status: 'Pending',
  channel: 'LocalNotification', scheduledTime: new Date(Date.now() + delay).toISOString(),
});

function mount() {
  phone.account.mockResolvedValue(undefined);
  phone.addListener.mockResolvedValue({ remove: vi.fn() });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={client}><MemoryRouter><ReminderHost /></MemoryRouter></QueryClientProvider>);
  return client;
}

afterEach(() => {
  cleanup();
  localStorage.clear();
  vi.clearAllMocks();
  vi.restoreAllMocks();
});

describe('Android 提醒同步', () => {
  it('待办详情区分已同步、未授权、未精确定时和无计划', async () => {
    const future = item(120000);
    phone.sync.mockResolvedValue({ enabled: true, exact: true, sent: [] });
    vi.spyOn(remindersApi, 'pending').mockResolvedValue([future]);
    const client = mount();
    render(<QueryClientProvider client={client}><MemoryRouter>
      <TodoReminderStatus todo={{ id: future.eventId, dueTime: future.scheduledTime }} />
    </MemoryRouter></QueryClientProvider>);
    await screen.findByText(/已同步到手机/);
    phone.sync.mockResolvedValue({ enabled: false, exact: false, sent: [] });
    await client.invalidateQueries({ queryKey: ['reminders'] });
    await screen.findByText(/未授权通知/);
    phone.sync.mockResolvedValue({ enabled: true, exact: false, sent: [] });
    await client.invalidateQueries({ queryKey: ['reminders'] });
    await screen.findByText(/未开启精确定时/);
    client.setQueryData(['reminders', 'pending'], []);
    await screen.findByText(/暂无后续提醒/);
  });

  it('仅同步有效的待办和课程系统通知，忽略站内、远端和已取消的任务', () => {
    const todo = item(60000);
    const lesson = { ...todo, id: 'two', kind: 'Class' as const };
    expect(nativeJobs([todo, lesson, { ...todo, channel: 'InApp' }, { ...todo, channel: 'Push' },
      { ...todo, status: 'Cancelled' }, { ...todo, scheduledTime: 'bad' }])).toEqual([
      expect.objectContaining({ path: '/todos/todo1', key: keyOf(todo) }),
      expect.objectContaining({ path: '/courses/timetable', key: keyOf(lesson) }),
    ]);
  });

  it('注册不回传，完成或删除后将空计划同步给手机', async () => {
    phone.sync.mockResolvedValue({ enabled: true, sent: [] });
    const future = item(60000);
    vi.spyOn(remindersApi, 'pending').mockResolvedValue([future]);
    const trigger = vi.spyOn(remindersApi, 'triggered').mockResolvedValue(undefined);
    const client = mount();
    await waitFor(() => expect(phone.sync).toHaveBeenCalledWith(expect.objectContaining({ user: 'alice', items: nativeJobs([future]) })));
    client.setQueryData(['reminders', 'pending'], []);
    await waitFor(() => expect(phone.sync).toHaveBeenLastCalledWith(expect.objectContaining({ items: [] })));
    expect(trigger).not.toHaveBeenCalled();
  });

  it('后台已发出的通知回传一次，前台不再弹窗', async () => {
    const due = item(-1000);
    phone.sync.mockResolvedValue({ enabled: true, sent: [keyOf(due)] });
    vi.spyOn(remindersApi, 'pending').mockResolvedValue([due]);
    const trigger = vi.spyOn(remindersApi, 'triggered').mockResolvedValue(undefined);
    mount();
    await waitFor(() => expect(trigger).toHaveBeenCalledTimes(1));
    expect(screen.queryByRole('dialog')).toBeNull();
  });

  it('未授权仍有弹窗，稍后提醒保留同一 ID 且到新时间可再次出现', async () => {
    phone.sync.mockResolvedValue({ enabled: false, sent: [] });
    const due = item(-1000);
    const later = item(600000);
    const pending = vi.spyOn(remindersApi, 'pending').mockResolvedValue([due]);
    const trigger = vi.spyOn(remindersApi, 'triggered').mockResolvedValue(undefined);
    const snooze = vi.spyOn(remindersApi, 'snooze').mockResolvedValue(undefined);
    const client = mount();
    await screen.findByRole('dialog');
    pending.mockResolvedValue([later]);
    fireEvent.click(screen.getByText('10 分钟后提醒'));
    await waitFor(() => expect(phone.sync).toHaveBeenCalledWith(expect.objectContaining({ items: nativeJobs([later]) })));
    expect(snooze).toHaveBeenCalledWith('one', 10);
    expect(trigger).not.toHaveBeenCalled();
    vi.spyOn(Date, 'now').mockReturnValue(Date.parse(later.scheduledTime) + 100);
    await client.invalidateQueries({ queryKey: ['reminders'] });
    await screen.findByRole('dialog');
    fireEvent.click(screen.getByText('知道了'));
    await waitFor(() => expect(trigger).toHaveBeenCalledTimes(1));
  });

  it('授权后可安排一分钟测试通知', async () => {
    phone.status.mockResolvedValue({ enabled: false, exact: false });
    phone.allow.mockResolvedValue({ enabled: true, exact: false });
    phone.test.mockResolvedValue(undefined);
    render(<PhoneSettings />);
    fireEvent.click(await screen.findByText('允许手机通知'));
    fireEvent.click(await screen.findByText('1 分钟后测试通知'));
    await screen.findByText(/已安排 1 分钟/);
    expect(phone.test).toHaveBeenCalledWith({ user: 'alice' });
  });
});
