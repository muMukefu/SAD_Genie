import { useEffect, useState, type FormEvent } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { aiPreferenceApi, type AiPreference } from '../../api/aiPreference';
import { Button } from '../../shared/components/Button';
import { FormField, TextInput } from '../../shared/components/FormField';
import { PageHeader } from '../../shared/components/PageHeader';
import { errorMessage } from '../../shared/lib/errors';

const key = ['ai-preference'];
export function AiModelSettingsPage() {
  const client = useQueryClient();
  const preference = useQuery({ queryKey: key, queryFn: ({ signal }) => aiPreferenceApi.get(signal), retry: false });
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
    setProvider(preference.data.AiProvider);
    setBaseUrl(preference.data.AiBaseUrl ?? '');
    setModel(preference.data.AiModel ?? '');
  }, [preference.data]);
  const data = preference.data;

  async function save(event: FormEvent) {
    event.preventDefault();
    if (!data) return;
    setBusy(true); setFailure(''); setMessage('');
    try {
      await aiPreferenceApi.save({ AiProvider: provider });
      if (provider !== data.AiProvider) void client.resetQueries({ queryKey: ['boardPosts', 'search'] });
      await client.invalidateQueries({ queryKey: key });
      setMessage('AI 模型设置已保存');
    } catch (error) { setFailure(errorMessage(error) ?? '请求失败'); } finally { setBusy(false); }
  }

  async function saveCredential() {
    if (!privacyConfirmed || !baseUrl.trim() || !model.trim() || !apiKey.trim()) return;
    setBusy(true); setFailure(''); setMessage('');
    try {
      await aiPreferenceApi.saveCredential({ BaseUrl: baseUrl.trim(), Model: model.trim(), ApiKey: apiKey.trim() });
      setApiKey('');
      if (data?.AiProvider === 'Custom') void client.resetQueries({ queryKey: ['boardPosts', 'search'] });
      await client.invalidateQueries({ queryKey: key });
      setMessage('凭据已验证并保存');
    } catch (error) { setFailure(errorMessage(error) ?? '请求失败'); } finally { setBusy(false); }
  }

  async function clearCredential() {
    setBusy(true); setFailure(''); setMessage('');
    try {
      await aiPreferenceApi.clearCredential();
      if (data?.AiProvider === 'Custom') void client.resetQueries({ queryKey: ['boardPosts', 'search'] });
      setProvider('School'); setApiKey('');
      await aiPreferenceApi.save({ AiProvider: 'School' });
      await client.invalidateQueries({ queryKey: key });
      setMessage('已清除自备 API，恢复学校 API');
    } catch (error) { setFailure(errorMessage(error) ?? '请求失败'); } finally { setBusy(false); }
  }

  return <div className="page">
    <PageHeader title="AI 模型设置" subtitle="问答小助手和搜索摘要共用模型及每日额度。" backTo="/me" backLabel="返回我的" />
    {preference.isPending && <p>正在读取设置…</p>}
    {preference.isError && <p className="form-error" role="alert">读取模型设置失败。{errorMessage(preference.error)}</p>}
    {data && <>
      <form className="card stack-lg" onSubmit={save}>
        <fieldset className="stack"><legend>模型来源</legend>
          <label><input type="radio" name="ai-provider" checked={provider === 'School'} onChange={() => setProvider('School')} /> 学校免费 API</label>
          <label><input type="radio" name="ai-provider" checked={provider === 'Custom'} onChange={() => setProvider('Custom')} /> 使用自己的 API</label>
        </fieldset>
        <Button type="submit" disabled={busy}>保存设置</Button>
      </form>
      {provider === 'Custom' && <section className="card stack-lg">
        <h2 className="section-title">自备 API</h2>
        {data.HasCustomCredential && <p>已配置：{data.AiModel || '自备模型'}。密钥不会显示在页面上。</p>}
        <FormField label="Base URL" htmlFor="ai-base"><TextInput id="ai-base" type="url" value={baseUrl} onChange={event => setBaseUrl(event.target.value)} /></FormField>
        <FormField label="Model" htmlFor="ai-model"><TextInput id="ai-model" value={model} onChange={event => setModel(event.target.value)} /></FormField>
        <FormField label="API Key" htmlFor="ai-key"><TextInput id="ai-key" type="password" autoComplete="off" value={apiKey} onChange={event => setApiKey(event.target.value)} /></FormField>
        <label><input type="checkbox" checked={privacyConfirmed} onChange={event => setPrivacyConfirmed(event.target.checked)} /> 我了解使用自备 API 时，服务商会收到问题和相关资料，生成搜索摘要时还会收到公开帖标题和摘录。</label>
        <div className="row"><Button onClick={() => void saveCredential()} disabled={!privacyConfirmed || !baseUrl.trim() || !model.trim() || !apiKey.trim() || busy}>验证并保存</Button>{data.HasCustomCredential && <Button variant="secondary" onClick={() => void clearCredential()} disabled={busy}>清除凭据</Button>}</div>
      </section>}
      {data.DailyQuota?.Date && data.DailyQuota.Limit > 0 && <p className="small muted">今日用量：{data.DailyQuota.Used} / {data.DailyQuota.Limit}（{data.DailyQuota.Date}）</p>}
      {message && <p role="status">{message}</p>}{failure && <p className="form-error" role="alert">{failure}</p>}
    </>}
  </div>;
}
