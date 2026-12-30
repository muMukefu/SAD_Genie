// @vitest-environment jsdom
import { afterEach, describe, expect, it, vi } from 'vitest';
import { createElement as h } from 'react';
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { remindersApi } from '../../api/reminders';
import { ApiError } from '../../api/client';
import { coursesApi } from '../../api/courses';
import { SettingsTab } from './SettingsTab';
import { ReminderHost } from './ReminderHost';
import { RemindersPage } from './RemindersPage';
import type { ReminderDeliveryResponse } from '../../api/types';
vi.mock('../../app/session/SessionContext', () => ({ useSession: () => ({ session: { userId: 'reminder-user' } }) }));
const initial = { quietHoursEnabled: false, quietHoursStartHour: 22, quietHoursStartMinute: 0, quietHoursEndHour: 6, quietHoursEndMinute: 0,
  inAppRemindersEnabled: true, localNotificationsEnabled: true, classRemindersEnabled: false };
function mount(element: React.ReactElement) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: false } } });
  render(h(QueryClientProvider, { client }, h(MemoryRouter, null, element)));
}
afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); localStorage.clear(); });
describe('提醒设置与投递', () => {
  it('缺少导入校历时不使用旧日期，也不提交课前设置', async () => {
    vi.spyOn(remindersApi, 'getSettings').mockResolvedValue({ ...initial, classRemindersEnabled: true, reminderAcademicYear: '2026-2027', reminderSemester: '第一学期', firstWeekMonday: '2026-09-14' });
    vi.spyOn(coursesApi, 'list').mockResolvedValue([]);
    const calendar = vi.spyOn(coursesApi, 'termCalendar').mockRejectedValue(new ApiError('http', 'Not found', 404));
    const save = vi.spyOn(remindersApi, 'updateSettings');
    mount(h(SettingsTab));
    await screen.findByText('尚未获取该学期教学周日期，请先导入该学期课表。');
    expect(calendar).toHaveBeenCalledWith('2026-2027', '1', expect.any(AbortSignal));
    fireEvent.submit(screen.getByRole('button', { name: '保存设置' }).closest('form')!);
    await screen.findByText('请选择学期，并先导入该学期课表以获取教学周日期');
    expect(save).not.toHaveBeenCalled();
  });
  it('未添加提前量时给出明确提示，添加后能保存浏览器通知规则', async () => {
    vi.spyOn(remindersApi, 'rules').mockResolvedValue([]);
    vi.spyOn(remindersApi, 'pending').mockResolvedValue([]);
    const save = vi.spyOn(remindersApi, 'replaceRules').mockResolvedValue([]);
    mount(h(RemindersPage));
    fireEvent.click(screen.getByRole('tab', { name: '规则' }));
    const input = await screen.findByLabelText('新增提前量（分钟）', { selector: '#rule-offset-Assignment' });
    fireEvent.change(input, { target: { value: '1' } });
    fireEvent.change(screen.getByLabelText('提醒渠道', { selector: '#rule-channel-Assignment' }), { target: { value: 'LocalNotification' } });
    fireEvent.click(screen.getByRole('button', { name: '保存作业规则' }));
    expect(await screen.findByRole('alert')).toHaveProperty('textContent', '请先点击“添加”将提前量加入规则列表，再保存');
    expect(save).not.toHaveBeenCalled();
    fireEvent.click(screen.getAllByRole('button', { name: '添加' })[0]);
    fireEvent.click(screen.getByRole('button', { name: '保存作业规则' }));
    await waitFor(() => expect(save).toHaveBeenCalledWith('Assignment', [{ offsetMinutes: 1, channel: 'LocalNotification' }]));
    await screen.findByText('作业规则已保存');
    fireEvent.change(screen.getByLabelText('提醒渠道', { selector: '#rule-channel-Assignment' }), { target: { value: 'InApp' } });
    expect(screen.queryByText('作业规则已保存')).toBeNull();
  });
  it('渠道开关保存并能配置课前规则', async () => {
    vi.spyOn(coursesApi, 'termCalendar').mockResolvedValue({ academicYear: '2029-2030', semester: '1', firstWeekMonday: '2030-01-07' });
    vi.spyOn(remindersApi, 'getSettings').mockResolvedValue(initial);
    vi.spyOn(coursesApi, 'list').mockResolvedValue([{ id:'course',name:'测试课程',code:null,teacher:null,academicYear:'2029-2030',semester:'1',status:'Confirmed',boardId:'board' }]);
    const save = vi.spyOn(remindersApi, 'updateSettings').mockImplementation(async (payload) => payload);
    mount(h(SettingsTab));
    fireEvent.click(await screen.findByLabelText('浏览器通知'));
    fireEvent.click(screen.getByLabelText('启用课前提醒'));
    await screen.findByRole('option', { name: '2029-2030 · 第一学期' });
    fireEvent.change(screen.getByLabelText('提醒学期'), { target: { value: JSON.stringify(['2029-2030','1']) } });
    await screen.findByText('第一教学周周一：2030-01-07（从导入课表自动获取）');
    expect(screen.queryByLabelText('第一教学周的周一')).toBeNull();
    fireEvent.change(screen.getByLabelText('课前提前量（分钟）'), { target: { value: '20' } });
    fireEvent.click(screen.getByRole('button', { name: '保存设置' }));
    await screen.findByText('提醒设置已保存');
    expect(save).toHaveBeenCalledWith(expect.objectContaining({ localNotificationsEnabled:false,classRemindersEnabled:true,firstWeekMonday:'2030-01-07',classReminderOffsetMinutes:20 }));
  });
  const item = (channel: 'InApp' | 'LocalNotification'): ReminderDeliveryResponse => ({
    id:'delivery',eventId:'schedule',eventTitle:'系统设计 · 第1–2节',type:'Custom',channel,
    scheduledTime:new Date(Date.now()-1000).toISOString(),status:'Pending',kind:'Class',courseOfferingId:'course',classStartTime:new Date(Date.now()+600000).toISOString(),
  });
  it('页面内课前提醒显示并回传，刷新不重复触发', async () => {
    vi.spyOn(remindersApi, 'pending').mockResolvedValue([item('InApp')]);
    const triggered = vi.spyOn(remindersApi, 'triggered').mockResolvedValue(undefined);
    mount(h(ReminderHost));
    await screen.findByText('课前提醒');
    expect(triggered).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: '知道了' }));
    await waitFor(() => expect(screen.queryByText('课前提醒')).toBeNull());
    expect(triggered).toHaveBeenCalledTimes(1);
  });
  it('浏览器通知获授权后调用通知接口并回传', async () => {
    const notification = vi.fn(function () {});
    Object.assign(notification, { permission: 'granted' });
    vi.stubGlobal('Notification', notification);
    vi.spyOn(remindersApi, 'pending').mockResolvedValue([item('LocalNotification')]);
    const triggered = vi.spyOn(remindersApi, 'triggered').mockResolvedValue(undefined);
    mount(h(ReminderHost));
    await waitFor(() => expect(notification).toHaveBeenCalledWith('课前提醒', expect.objectContaining({ tag:'genie:reminder-user:delivery' })));
    await waitFor(() => expect(triggered).toHaveBeenCalledTimes(1));
    expect(screen.queryByRole('button', { name:'知道了' })).toBeNull();
  });
  it('未授权浏览器通知时回退到弹窗，确认后回传', async () => {
    vi.stubGlobal('Notification', Object.assign(vi.fn(), { permission:'denied' }));
    vi.spyOn(remindersApi, 'pending').mockResolvedValue([item('LocalNotification')]);
    const triggered = vi.spyOn(remindersApi, 'triggered').mockResolvedValue(undefined);
    mount(h(ReminderHost));
    await screen.findByRole('dialog');
    expect(triggered).not.toHaveBeenCalled();
    fireEvent.click(screen.getByText('知道了'));
    await waitFor(() => expect(triggered).toHaveBeenCalledTimes(1));
  });
});
