import { useState, type FormEvent } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { authApi } from '../../api/client';
import { useSession } from '../../app/session/SessionContext';
import { Button } from '../../shared/components/Button';
import { FormField, TextInput } from '../../shared/components/FormField';
import { errorMessage, fieldError } from '../../shared/lib/errors';
import layout from '../../layouts/layout.module.css';
import styles from './auth.module.css';

const EMAIL_PATTERN = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

export function RegisterPage() {
  const { signIn } = useSession();
  const navigate = useNavigate();
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [nickname, setNickname] = useState('');
  const [error, setError] = useState<unknown>(null);
  const [submitting, setSubmitting] = useState(false);
  const [localErrors, setLocalErrors] = useState<Record<string, string>>({});

  function validate(): boolean {
    const next: Record<string, string> = {};
    if (!EMAIL_PATTERN.test(email.trim())) next.email = '请输入有效的邮箱地址';
    if (password.length < 6) next.password = '密码至少 6 位';
    if (!nickname.trim()) next.nickname = '请输入昵称';
    if (nickname.trim().length > 50) next.nickname = '昵称最多 50 个字符';
    setLocalErrors(next);
    return Object.keys(next).length === 0;
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (submitting) return;
    setError(null);
    if (!validate()) return;
    setSubmitting(true);
    try {
      const session = await authApi.register(email.trim(), password, nickname.trim());
      signIn(session);
      navigate('/home', { replace: true });
    } catch (err) {
      setError(err);
    } finally {
      setSubmitting(false);
    }
  }

  const emailError = localErrors.email ?? fieldError(error, 'email');
  const passwordError = localErrors.password ?? fieldError(error, 'password');
  const nicknameError = localErrors.nickname ?? fieldError(error, 'nickname');

  return (
    <div className={layout.authCard}>
      <div className={layout.authBrand}>
        <span className={layout.brandMark} aria-hidden="true" style={{ width: 44, height: 44, fontSize: 20 }}>
          G
        </span>
        <h1 className={layout.authTitle}>创建账号</h1>
        <p className={layout.authSub}>使用普通邮箱注册。注册后会直接进入首页，可立即建课和记待办。</p>
      </div>

      <form className={styles.form} onSubmit={handleSubmit} noValidate>
        {error ? (
          <p className={styles.error} role="alert">
            {errorMessage(error)}
          </p>
        ) : null}
        <FormField label="昵称" htmlFor="register-nickname" required error={nicknameError}>
          <TextInput
            id="register-nickname"
            autoComplete="nickname"
            maxLength={50}
            required
            value={nickname}
            invalid={Boolean(nicknameError)}
            onChange={(event) => setNickname(event.target.value)}
            placeholder="同学怎么称呼你"
          />
        </FormField>
        <FormField label="邮箱" htmlFor="register-email" required error={emailError}>
          <TextInput
            id="register-email"
            type="email"
            autoComplete="email"
            required
            value={email}
            invalid={Boolean(emailError)}
            onChange={(event) => setEmail(event.target.value)}
            placeholder="you@example.com"
          />
        </FormField>
        <FormField label="密码" htmlFor="register-password" required hint="至少 6 位" error={passwordError}>
          <TextInput
            id="register-password"
            type="password"
            autoComplete="new-password"
            required
            minLength={6}
            value={password}
            invalid={Boolean(passwordError)}
            onChange={(event) => setPassword(event.target.value)}
            placeholder="至少 6 位"
          />
        </FormField>
        <div className={styles.actions}>
          <Button type="submit" full loading={submitting}>
            {submitting ? '注册中…' : '注册并登录'}
          </Button>
        </div>
      </form>

      <p className={styles.footer}>
        已有账号？<Link to="/login">去登录</Link>
      </p>
    </div>
  );
}
