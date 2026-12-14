import type { ReactNode } from 'react';
import { ApiError } from '../../api/client';
import styles from './ui.module.css';
import { Button } from './Button';

export function LoadingState({ label = '加载中…' }: { label?: string }) {
  return (
    <div className={styles.state} role="status" aria-live="polite">
      <span className={styles.spinner} aria-hidden="true" />
      <span>{label}</span>
    </div>
  );
}

export function EmptyState({
  title,
  description,
  action,
}: {
  title: string;
  description?: string;
  action?: ReactNode;
}) {
  return (
    <div className={styles.state}>
      <p className={styles.stateTitle}>{title}</p>
      {description ? <p className="small">{description}</p> : null}
      {action}
    </div>
  );
}

export function ErrorState({ error, onRetry }: { error: unknown; onRetry?: () => void }) {
  const message =
    error instanceof ApiError
      ? error.message
      : error instanceof Error
        ? error.message
        : '请求失败了，请稍后重试';

  return (
    <div className={styles.state} role="alert">
      <p className={styles.stateTitle}>加载失败</p>
      <p className="small">{message}</p>
      {onRetry ? (
        <Button variant="secondary" size="sm" onClick={onRetry}>
          重试
        </Button>
      ) : null}
    </div>
  );
}

export function InlineError({ error }: { error: unknown }) {
  if (!error) return null;
  const message = typeof error === 'string' ? error : error instanceof Error ? error.message : '操作失败，请稍后重试';
  return (
    <p className={styles.alert + ' ' + styles.alertError} role="alert">
      {message}
    </p>
  );
}
