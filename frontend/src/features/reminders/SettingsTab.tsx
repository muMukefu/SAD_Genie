import { useState, type FormEvent } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { remindersApi } from '../../api/reminders';
import type { ReminderSettings } from '../../api/types';
import { Button } from '../../shared/components/Button';
import { FormField, TextInput } from '../../shared/components/FormField';
import { ErrorState, InlineError, LoadingState } from '../../shared/components/States';

const time = (hour: number, minute: number) => `${String(hour).padStart(2, '0')}:${String(minute).padStart(2, '0')}`;

function SettingsForm({ initial }: { initial: ReminderSettings }) {
  const client = useQueryClient();
  const [enabled, setEnabled] = useState(initial.quietHoursEnabled);
  const [start, setStart] = useState(time(initial.quietHoursStartHour, initial.quietHoursStartMinute));
  const [end, setEnd] = useState(time(initial.quietHoursEndHour, initial.quietHoursEndMinute));
  const [error, setError] = useState<Error | null>(null);
  const [saved, setSaved] = useState(false);
  const restore = (settings: ReminderSettings) => {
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
    if (start === end) {
      setError(new Error('免打扰开始与结束时间不能相同')); return;
    }
    const [quietHoursStartHour, quietHoursStartMinute] = start.split(':').map(Number);
    const [quietHoursEndHour, quietHoursEndMinute] = end.split(':').map(Number);
    mutation.mutate({ quietHoursEnabled: enabled, quietHoursStartHour, quietHoursStartMinute, quietHoursEndHour, quietHoursEndMinute });
  }
  return <form className="card stack" onSubmit={submit}>
    <h2 className="section-title">免打扰时段</h2>
    <p className="small muted">时间按北京时间设置，结束时间早于开始时间表示跨午夜。处于免打扰时段的提醒会顺延至时段结束。</p>
    <fieldset disabled={mutation.isPending} className="stack" style={{ border: 0, padding: 0, margin: 0 }} onChange={() => setSaved(false)}>
      <label className="row"><input type="checkbox" checked={enabled} onChange={(event) => setEnabled(event.target.checked)} />启用免打扰</label>
      <FormField label="开始时间" htmlFor="quiet-start"><TextInput id="quiet-start" type="time" required value={start} onChange={(event) => setStart(event.target.value)} /></FormField>
      <FormField label="结束时间" htmlFor="quiet-end"><TextInput id="quiet-end" type="time" required value={end} onChange={(event) => setEnd(event.target.value)} /></FormField>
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
