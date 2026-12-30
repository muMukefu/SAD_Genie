import { useState, type FormEvent } from 'react';
import { Link, useLocation, useNavigate } from 'react-router-dom';
import { authApi } from '../../api/client';
import { useSession } from '../../app/session/SessionContext';
import { Button } from '../../shared/components/Button';
import { FormField, TextInput } from '../../shared/components/FormField';
import { errorMessage, fieldError } from '../../shared/lib/errors';
import layout from '../../layouts/layout.module.css';
import styles from './auth.module.css';

function safeRedirect(value: unknown): string {
  if (typeof value !== 'string') return '/home';
  if (!value.startsWith('/') || value.startsWith('//')) return '/home';
  return value;
}

export function LoginPage() {
  const { signIn } = useSession();
  const navigate = useNavigate();
  const location = useLocation();
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState<unknown>(null);
  const [submitting, setSubmitting] = useState(false);

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (submitting) return;
    setError(null);
    setSubmitting(true);
    try {
      const session = await authApi.login(email.trim(), password);
      signIn(session);
      const from = (location.state as { from?: unknown } | null)?.from;
      navigate(session.role === 'Admin' ? '/admin' : safeRedirect(from), { replace: true });
    } catch (err) {
      setError(err);
    } finally {
      setSubmitting(false);
    }
  }

  if (import.meta.env.VITE_CLASSROOM === 'true') {
    return <div className={layout.authCard}>
      <div className={layout.authBrand}>
        <span className={layout.brandMark} aria-hidden="true">济</span>
        <h1 className={layout.authTitle}>一济通 · 课程体验</h1>
        <p className={layout.authSub}>无需注册。进入后可创建待办、浏览学习分享，试试搜索「DDL」。</p>
        <p className={layout.authSub}>本次使用临时账号，退出后无法找回。交流区内容公开可见，请勿输入真实个人信息、密码或密钥。演示环境关闭教务抓取和外部模型。</p>
      </div>
      {error ? <p role="alert">{errorMessage(error)}</p> : null}
      <Button full loading={submitting} onClick={async () => {
        setSubmitting(true);
        try {
          signIn(await authApi.guest());
          navigate('/home', { replace: true });
        } catch (err) { setError(err); } finally { setSubmitting(false); }
      }}>免注册体验</Button>
    </div>;
  }

  return (
    <div className={layout.authCard}>
      <div className={layout.authBrand}>
        <span className={layout.brandMark} aria-hidden="true" style={{ width: 44, height: 44, fontSize: 20 }}>
          济
        </span>
        <h1 className={layout.authTitle}>欢迎回来</h1>
        <p className={layout.authSub}>登录一济通，查看今天的课表、待办和学习交流区。</p>
      </div>

      <form className={styles.form} onSubmit={handleSubmit} noValidate>
        {error ? (
          <p className={styles.error} role="alert">
            {errorMessage(error)}
          </p>
        ) : null}
        <FormField label="邮箱" htmlFor="login-email" required error={fieldError(error, 'email')}>
          <TextInput
            id="login-email"
            type="email"
            autoComplete="email"
            required
            value={email}
            invalid={Boolean(fieldError(error, 'email'))}
            onChange={(event) => setEmail(event.target.value)}
            placeholder="you@example.com"
          />
        </FormField>
        <FormField label="密码" htmlFor="login-password" required error={fieldError(error, 'password')}>
          <TextInput
            id="login-password"
            type="password"
            autoComplete="current-password"
            required
            value={password}
            invalid={Boolean(fieldError(error, 'password'))}
            onChange={(event) => setPassword(event.target.value)}
            placeholder="至少 6 位"
          />
        </FormField>
        <div className={styles.actions}>
          <Button type="submit" full loading={submitting} disabled={!email.trim() || !password}>
            {submitting ? '登录中…' : '登录'}
          </Button>
        </div>
      </form>

      <p className={styles.footer}>
        还没有账号？<Link to="/register">注册</Link>
      </p>
    </div>
  );
}
