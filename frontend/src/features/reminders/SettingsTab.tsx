import { buildTermOptions, normalizeSemester } from '../../shared/lib/weeks';
import { ApiError } from '../../api/client';
import { useState, type FormEvent } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { remindersApi } from '../../api/reminders';
import { coursesApi } from '../../api/courses';
import type { ReminderSettings, ReminderChannel } from '../../api/types';
import { Button } from '../../shared/components/Button';
import { FormField, Select, TextInput } from '../../shared/components/FormField';
import { ErrorState, InlineError, LoadingState } from '../../shared/components/States';
import { browserNotificationPermission, requestBrowserNotifications } from './browserNotification';
import { android, localLabel } from './native';
import { PhoneSettings } from './PhoneSettings';

const time = (hour: number, minute: number) => `${String(hour).padStart(2, '0')}:${String(minute).padStart(2, '0')}`;

function SettingsForm({ initial }: { initial: ReminderSettings }) {
  const client = useQueryClient();
  const [extra, setExtra] = useState(initial);
  const [enabled, setEnabled] = useState(initial.quietHoursEnabled);
  const [start, setStart] = useState(time(initial.quietHoursStartHour, initial.quietHoursStartMinute));
  const [end, setEnd] = useState(time(initial.quietHoursEndHour, initial.quietHoursEndMinute));
  const [error, setError] = useState<Error | null>(null);
  const [saved, setSaved] = useState(false);
  const [permission, setPermission] = useState(browserNotificationPermission);
  const courses = useQuery({ queryKey: ['courses'], queryFn: ({ signal }) => coursesApi.list(signal), enabled: extra.classRemindersEnabled === true });
  const terms = buildTermOptions((courses.data ?? []).filter((course) => course.status === 'Confirmed'));
  const year = extra.reminderAcademicYear ?? '';
  const semester = normalizeSemester(extra.reminderSemester ?? '');
  const calendar = useQuery({
    queryKey: ['courses', 'term-calendar', year, semester],
    queryFn: ({ signal }) => coursesApi.termCalendar(year, semester, signal),
    enabled: extra.classRemindersEnabled === true && Boolean(year && semester),
    retry: false,
  });
  const restore = (settings: ReminderSettings) => {
    setExtra(settings);
    setEnabled(settings.quietHoursEnabled);
    setStart(time(settings.quietHoursStartHour, settings.quietHoursStartMinute));
    setEnd(time(settings.quietHoursEndHour, settings.quietHoursEndMinute));
  };
  const mutation = useMutation({
    mutationFn: (payload: ReminderSettings) => remindersApi.updateSettings(payload),
    onSuccess: (settings) => {
      restore(settings);
      client.setQueryData(['reminders', 'settings'], settings);
      void client.invalidateQueries({ queryKey: ['reminders', 'pending'] });
      setSaved(true);
    },
    onError: () => restore(initial),
  });
  function submit(event: FormEvent) {
    event.preventDefault();
    if (mutation.isPending) return;
    setSaved(false);
    setError(null);
    if (!/^\d{2}:\d{2}$/.test(start) || !/^\d{2}:\d{2}$/.test(end)) {
      setError(new Error('请填写完整的开始和结束时间')); return;
    }
    if (start === end) { setError(new Error('免打扰开始与结束时间不能相同')); return; }
    if (extra.classRemindersEnabled) {
      const date = calendar.data?.firstWeekMonday ? new Date(`${calendar.data.firstWeekMonday}T00:00:00Z`) : null;
      if (!extra.reminderAcademicYear || !extra.reminderSemester || !date || date.getUTCDay() !== 1) {
        setError(new Error('请选择学期，并先导入该学期课表以获取教学周日期')); return;
      }
      if ((extra.classReminderChannel ?? 'InApp') === 'InApp' && extra.inAppRemindersEnabled === false
        || extra.classReminderChannel === 'LocalNotification' && extra.localNotificationsEnabled === false) {
        setError(new Error('课前提醒所选渠道已关闭，请先启用该渠道')); return;
      }
    }
    const [quietHoursStartHour, quietHoursStartMinute] = start.split(':').map(Number);
    const [quietHoursEndHour, quietHoursEndMinute] = end.split(':').map(Number);
    mutation.mutate({ ...extra, ...(extra.classRemindersEnabled ? { reminderSemester: semester, firstWeekMonday: calendar.data?.firstWeekMonday } : {}), quietHoursEnabled: enabled, quietHoursStartHour, quietHoursStartMinute, quietHoursEndHour, quietHoursEndMinute });
  }
  return <form className="card stack" onSubmit={submit} onChange={() => setSaved(false)}>
    <fieldset disabled={mutation.isPending} className="stack" style={{ border: 0, padding: 0, margin: 0 }}>
      <h2 className="section-title">免打扰时段</h2>
      <p className="small muted">时间按北京时间设置，结束时间早于开始时间表示跨午夜。提醒顺延到免打扰结束；如果免打扰结束晚于上课时间，将不生成该节课的提醒。</p>
      <label className="row"><input type="checkbox" checked={enabled} onChange={(event) => setEnabled(event.target.checked)} />启用免打扰</label>
      <FormField label="开始时间" htmlFor="quiet-start"><TextInput id="quiet-start" type="time" required value={start} onChange={(event) => setStart(event.target.value)} /></FormField>
      <FormField label="结束时间" htmlFor="quiet-end"><TextInput id="quiet-end" type="time" required value={end} onChange={(event) => setEnd(event.target.value)} /></FormField>
      <h2 className="section-title">提醒渠道</h2>
      <label className="row"><input type="checkbox" checked={extra.inAppRemindersEnabled ?? true} onChange={(event) => setExtra({ ...extra, inAppRemindersEnabled: event.target.checked })} />页面内提醒</label>
      <label className="row"><input type="checkbox" checked={extra.localNotificationsEnabled ?? true} onChange={(event) => setExtra({ ...extra, localNotificationsEnabled: event.target.checked })} />{localLabel}</label>
      {android ? <PhoneSettings /> : <>
      <p className="small muted">网页端需保持页面打开。浏览器通知不可用时会在页面内弹窗。</p>
      <p className="small" role="status">{permission === 'granted' ? '浏览器通知已授权' : permission === 'denied' ? '浏览器通知已被阻止，请在浏览器网站设置中允许，或改用页面内提醒。' : permission === 'unsupported' ? '当前浏览器不支持通知，请使用页面内提醒。' : '浏览器通知需要先授权。'}</p>
      {permission === 'default' ? <div><Button size="sm" variant="secondary" onClick={async () => {
        try { setPermission(await requestBrowserNotifications()); } catch { setError(new Error('无法获得通知权限，请检查浏览器设置')); }
      }}>允许浏览器通知</Button></div> : null}
      </>}
      <h2 className="section-title">课前提醒规则</h2>
      <label className="row"><input type="checkbox" checked={extra.classRemindersEnabled ?? false} onChange={(event) => setExtra({
        ...extra, classRemindersEnabled: event.target.checked,
        ...(android && event.target.checked && !initial.classRemindersEnabled && extra.localNotificationsEnabled
          ? { classReminderChannel: 'LocalNotification' } : {}),
      })} />启用课前提醒</label>
      {extra.classRemindersEnabled ? <div className="stack">
        {courses.isPending ? <LoadingState label="正在加载课程学期…" /> : null}
        {courses.isError ? <ErrorState error={courses.error} onRetry={() => void courses.refetch()} /> : null}
        <FormField label="提醒学期" htmlFor="class-term"><Select id="class-term" required value={extra.reminderAcademicYear && extra.reminderSemester ? JSON.stringify([year, semester]) : ''} onChange={(event) => {
          const [reminderAcademicYear, reminderSemester] = event.target.value ? JSON.parse(event.target.value) as string[] : ['', ''];
          setExtra({ ...extra, reminderAcademicYear, reminderSemester });
        }}><option value="">选择已确认课程的学期</option>{terms.map((term) => <option key={term.key} value={term.key}>{term.label}</option>)}</Select></FormField>
        {calendar.isFetching ? <p role="status">正在读取导入课表的教学周日期…</p> : calendar.isError ? <>
          <InlineError error={calendar.error instanceof ApiError && calendar.error.status === 404 ? '尚未获取该学期教学周日期，请先导入该学期课表。' : calendar.error} />
          <Button size="sm" variant="secondary" onClick={() => void calendar.refetch()}>重新读取校历</Button>
        </> : calendar.data ? <p className="small">第一教学周周一：{calendar.data.firstWeekMonday}（从导入课表自动获取）</p> : null}

        <FormField label="课前提前量（分钟）" htmlFor="class-offset"><TextInput id="class-offset" type="number" min={0} max={1440} required value={extra.classReminderOffsetMinutes ?? 15} onChange={(event) => setExtra({ ...extra, classReminderOffsetMinutes: Number(event.target.value) })} /></FormField>
        <FormField label="课前提醒渠道" htmlFor="class-channel"><Select id="class-channel" value={extra.classReminderChannel ?? 'InApp'} onChange={(event) => setExtra({ ...extra, classReminderChannel: event.target.value as ReminderChannel })}><option value="InApp">页面内提醒</option><option value="LocalNotification">{localLabel}</option></Select></FormField>
        <p className="small muted">保存后按已确认课程的排课生成未来两周的提醒，支持单双周和指定周次。排课变化后会自动同步。</p>
      </div> : null}
    </fieldset>
    <InlineError error={error ?? mutation.error} />
    {saved ? <p role="status">提醒设置已保存</p> : null}
    <div><Button type="submit" loading={mutation.isPending}>保存设置</Button></div>
  </form>;
}

export function SettingsTab() {
  const query = useQuery({ queryKey: ['reminders', 'settings'], queryFn: ({ signal }) => remindersApi.getSettings(signal) });
  if (query.isPending) return <LoadingState label="正在加载提醒设置…" />;
  if (query.isError) return <ErrorState error={query.error} onRetry={() => void query.refetch()} />;
  return <SettingsForm initial={query.data} />;
}
