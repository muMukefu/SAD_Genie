import { useEffect, useRef, useState } from 'react';
import { useMutation } from '@tanstack/react-query';
import { Button } from './Button';
import { InlineError } from './States';
import { TextArea } from './FormField';
import styles from './ui.module.css';

export interface Decision {
  title: string;
  description: string;
  label: string;
  danger?: boolean;
  submit: (reason: string) => Promise<void>;
}

export function ReasonDialog({ decision, onCancel, onDone, prompt = '处理原因' }: {
  decision: Decision; onCancel: () => void; onDone: () => void; prompt?: string;
}) {
  const ref = useRef<HTMLDialogElement>(null);
  const [reason, setReason] = useState('');
  const mutation = useMutation({ mutationFn: decision.submit, onSuccess: onDone });
  useEffect(() => {
    const dialog = ref.current!;
    dialog.showModal();
    return () => dialog.close();
  }, []);
  return <dialog className={styles.dialog} aria-label={decision.title} ref={ref}
    onCancel={e => { e.preventDefault(); if (!mutation.isPending) onCancel(); }}>
    <form className={styles.dialogBody} onSubmit={e => {
      e.preventDefault();
      if (reason.trim() && !mutation.isPending) mutation.mutate(reason.trim());
    }}>
      <h2 className="section-title">{decision.title}</h2>
      <p className="muted" style={{ overflowWrap: 'anywhere' }}>{decision.description}</p>
      <label>{prompt}
        <TextArea value={reason} rows={3} maxLength={300} required placeholder="请填写原因，最多 300 字" onChange={e => setReason(e.target.value)} />
      </label>
      <InlineError error={mutation.error} />
      <div className={styles.dialogActions}>
        <Button size="sm" variant="secondary" disabled={mutation.isPending} onClick={onCancel}>取消</Button>
        <Button size="sm" variant={decision.danger ? 'danger' : 'primary'} type="submit" disabled={!reason.trim()} loading={mutation.isPending}>{decision.label}</Button>
      </div>
    </form>
  </dialog>;
}
