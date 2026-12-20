import { useEffect, useState, type FormEvent } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { aiPreferenceApi, type AiPreference } from '../../api/aiPreference';
import { Button } from '../../shared/components/Button';
import { FormField, TextInput } from '../../shared/components/FormField';
import { PageHeader } from '../../shared/components/PageHeader';
import { errorMessage } from '../../shared/lib/errors';

const key = ['ai-preference'];
export function AiReplySettingsPage() {
  const client = useQueryClient();
  const preference = useQuery({ queryKey: key, queryFn: ({ signal }) => aiPreferenceApi.get(signal), retry: false });
  const [enabled, setEnabled] = useState(true);
  const [delay, setDelay] = useState('30');
  const [provider, setProvider] = useState<AiPreference['AiProvider']>('School');
  const [baseUrl, setBaseUrl] = useState('');
  const [model, setModel] = useState('');
  const [apiKey, setApiKey] = useState('');
  const [privacyConfirmed, setPrivacyConfirmed] = useState(false);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState('');
  const [failure, setFailure] = useState('');
  useEffect(() => {
    if (!preference.data) return;
    setEnabled(preference.data.AiReplyDefaultEnabled);
    setDelay(String(preference.data.AiReplyDelayMinutes));
    setProvider(preference.data.AiProvider);
    setBaseUrl(preference.data.AiBaseUrl ?? '');
    setModel(preference.data.AiModel ?? '');
  }, [preference.data]);
  const validDelay = /^(?:\d|[1-9]\d|1[01]\d|120)$/.test(delay);
  const data = preference.data ?? (preference.isError ? {
    AiReplyDefaultEnabled: true, AiReplyDelayMinutes: 30, AiProvider: 'School' as const,
    AiBaseUrl: null, AiModel: null, HasCustomCredential: false,
    DailyQuota: { Limit: 0, Used: 0, Date: '' },
  } : undefined);
  const available = Boolean(preference.data);

  async function save(event: FormEvent) {
    event.preventDefault();
    if (!validDelay || !available) return;
    setBusy(true); setFailure(''); setMessage('');
    try {
      await aiPreferenceApi.save({ AiReplyDefaultEnabled: enabled, AiReplyDelayMinutes: Number(delay), AiProvider: provider });
      await client.invalidateQueries({ queryKey: key });
      setMessage('AI 回复设置已保存');
    } catch (error) { setFailure(errorMessage(error) ?? '请求失败'); } finally { setBusy(false); }
  }

  async function saveCredential() {
    if (!privacyConfirmed || !baseUrl.trim() || !model.trim() || !apiKey.trim()) return;
    setBusy(true); setFailure(''); setMessage('');
    try {
      await aiPreferenceApi.saveCredential({ BaseUrl: baseUrl.trim(), Model: model.trim(), ApiKey: apiKey.trim() });
      setApiKey('');
      await client.invalidateQueries({ queryKey: key });
      setMessage('凭据已验证并保存');
    } catch (error) { setFailure(errorMessage(error) ?? '请求失败'); } finally { setBusy(false); }
  }

  async function clearCredential() {
    setBusy(true); setFailure(''); setMessage('');
    try {
      await aiPreferenceApi.clearCredential();
      setProvider('School'); setApiKey('');
      await aiPreferenceApi.save({ AiReplyDefaultEnabled: enabled, AiReplyDelayMinutes: Number(delay), AiProvider: 'School' });
      await client.invalidateQueries({ queryKey: key });
      setMessage('已清除自备 API，恢复学校 API');
    } catch (error) { setFailure(errorMessage(error) ?? '请求失败'); } finally { setBusy(false); }
  }

  return <div className="page">
    <PageHeader title="AI 回复" subtitle="设置论坛 AI 回复和 Genie 问答共用的模型来源，以及帖子默认是否接受 AI 回复。" backTo="/me" backLabel="返回我的" />
    {preference.isPending && <p>正在读取设置…</p>}
    {preference.isError && <p className="form-error" role="alert">设置页预览：后端 AI 偏好接口尚未接入，当前值仅用于展示，暂时不能保存。{errorMessage(preference.error)}</p>}
    {data && <>
      <form className="card stack-lg" onSubmit={save}>
        <h2 className="section-title">默认回复方式</h2>
        <label><input type="checkbox" checked={enabled} onChange={event => setEnabled(event.target.checked)} /> 默认允许 AI 回复我的帖子</label>
        <FormField label="默认等待时间（分钟）" htmlFor="ai-delay" error={!validDelay ? '请输入 0～120 之间的整数' : undefined} hint="0 表示立即；每篇帖子仍可单独调整。">
          <TextInput id="ai-delay" type="number" min="0" max="120" step="1" value={delay} onChange={event => setDelay(event.target.value)} invalid={!validDelay} />
        </FormField>
        <div className="row">{[0, 30, 120].map(value => <Button key={value} type="button" variant="secondary" onClick={() => setDelay(String(value))}>{value === 0 ? '立即' : `${value} 分钟`}</Button>)}</div>
        <fieldset className="stack"><legend>模型来源</legend>
          <p className="small muted">此模型来源同时用于论坛 AI 回复和 Genie 问答，两者提示词不同，共用每日额度。</p>
          <label><input type="radio" name="ai-provider" checked={provider === 'School'} onChange={() => setProvider('School')} /> 学校免费 API</label>
          <label><input type="radio" name="ai-provider" checked={provider === 'Custom'} onChange={() => setProvider('Custom')} /> 使用自己的 API</label>
        </fieldset>
        <Button type="submit" disabled={!validDelay || busy || !available}>保存设置</Button>
      </form>
      {provider === 'Custom' && <section className="card stack-lg">
        <h2 className="section-title">自备 API</h2>
        {data.HasCustomCredential && <p>已配置：{data.AiModel || '自备模型'}。密钥不会显示在页面上。</p>}
        <FormField label="Base URL" htmlFor="ai-base"><TextInput id="ai-base" type="url" value={baseUrl} onChange={event => setBaseUrl(event.target.value)} /></FormField>
        <FormField label="Model" htmlFor="ai-model"><TextInput id="ai-model" value={model} onChange={event => setModel(event.target.value)} /></FormField>
        <FormField label="API Key" htmlFor="ai-key"><TextInput id="ai-key" type="password" autoComplete="off" value={apiKey} onChange={event => setApiKey(event.target.value)} /></FormField>
        <label><input type="checkbox" checked={privacyConfirmed} onChange={event => setPrivacyConfirmed(event.target.checked)} /> 我了解：使用自备 API 时，问题内容将发送给我选择的模型服务商。</label>
        <div className="row"><Button onClick={() => void saveCredential()} disabled={!available || !privacyConfirmed || !baseUrl.trim() || !model.trim() || !apiKey.trim() || busy}>验证并保存</Button>{data.HasCustomCredential && <Button variant="secondary" onClick={() => void clearCredential()} disabled={busy}>清除凭据</Button>}</div>
      </section>}
      {available && data.DailyQuota?.Date && data.DailyQuota.Limit > 0 && <p className="small muted">今日用量：{data.DailyQuota.Used} / {data.DailyQuota.Limit}（{data.DailyQuota.Date}）</p>}
      {message && <p role="status">{message}</p>}{failure && <p className="form-error" role="alert">{failure}</p>}
    </>}
  </div>;
}

