import { useEffect, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { adminApi, type ReviewItem } from '../../api/admin';
import { ApiError } from '../../api/client';
import { Button } from '../../shared/components/Button';
import { ConfirmDialog } from '../../shared/components/ConfirmDialog';
import { PageHeader } from '../../shared/components/PageHeader';
import { EmptyState, ErrorState, LoadingState } from '../../shared/components/States';
import { formatDateTime } from '../../shared/lib/datetime';
import styles from './reviews.module.css';

export function ReviewQueuePage() {
  const client = useQueryClient();
  const [page, setPage] = useState(1);
  const [rejecting, setRejecting] = useState<ReviewItem | null>(null);
  const [notice, setNotice] = useState('');
  const queue = useQuery({
    queryKey: ['reviewQueue', page],
    queryFn: ({ signal }) => adminApi.queue(page, signal),
    staleTime: 0,
    gcTime: 0,
  });
  const data = queue.isSuccess ? queue.data : undefined;
  const lastPage = data ? Math.max(1, Math.ceil(data.total / data.pageSize)) : 1;

  // 处理末页最后一条记录后，服务端返回的总页数可能减少。
  useEffect(() => {
    if (data && page > lastPage) setPage(lastPage);
  }, [data, page, lastPage]);

  const review = useMutation({
    mutationFn: adminApi.review,
    onMutate: () => setNotice(''),
    onSettled: async (_, error, { item, decision }) => {
      setRejecting(null);
      if (error instanceof ApiError && error.status === 404) {
        setNotice('这条回答已被处理或已不存在。');
      } else if (error) {
        setNotice(`复核失败：${error.message}`);
        if (!(error instanceof ApiError && [401, 403].includes(error.status))) return;
      } else {
        setNotice(decision === 'pass' ? '已通过，回答已恢复显示。' : '已驳回，回答将保持隐藏。');
      }
      void client.invalidateQueries({ queryKey: ['post', item.postId] });
      await client.invalidateQueries({ queryKey: ['reviewQueue'] });
    },
  });

  const busy = review.isPending || queue.isFetching;
  const pending = page <= lastPage ? data : undefined;

  return (
    <div className="page">
      <PageHeader
        title="AI 回答复核"
        backTo="/me"
        backLabel="我的"
        subtitle={pending ? `待复核 ${pending.total} 条` : undefined}
        actions={
          <Button variant="secondary" size="sm" disabled={busy} onClick={() => void queue.refetch()}>
            刷新
          </Button>
        }
      />
      {notice && <p className={`card card-tight ${styles.notice}`} role="status">{notice}</p>}
      {queue.isError ? (
        <ErrorState error={queue.error} onRetry={() => void queue.refetch()} />
      ) : !pending ? (
        <LoadingState label="正在加载待复核回答…" />
      ) : pending.items.length === 0 ? (
        <EmptyState title="暂无待复核的 AI 回答" />
      ) : (
        pending.items.map((item) => (
          <article key={item.commentId} className={`card stack ${styles.review}`}>
            <div className="row-between small">
              <span className="muted">{item.courseName}</span>
              <span className={styles.feedback}>负反馈 {item.negativeCount} 次</span>
            </div>
            <h2 className="section-title">{item.postTitle}</h2>
            <div className={styles.answer}>
              <strong className="small">AI 回答</strong>
              <p>{item.content}</p>
            </div>
            <div className="row small muted">
              <span>回答于 {formatDateTime(item.answerCreatedAt)}</span>
              {item.firstFeedbackAt && <span>首次反馈于 {formatDateTime(item.firstFeedbackAt)}</span>}
            </div>
            <div className={styles.actions}>
              <Button variant="dangerGhost" disabled={busy} onClick={() => setRejecting(item)}>
                驳回
              </Button>
              <Button
                disabled={busy}
                loading={review.isPending && review.variables.item === item && review.variables.decision === 'pass'}
                onClick={() => review.mutate({ item, decision: 'pass' })}
              >
                通过
              </Button>
            </div>
          </article>
        ))
      )}
      {lastPage > 1 && pending && (
        <nav className="row-between" aria-label="复核队列分页">
          <Button size="sm" variant="secondary" disabled={busy || page === 1} onClick={() => setPage(page - 1)}>
            上一页
          </Button>
          <span className="small">第 {page} / {lastPage} 页</span>
          <Button size="sm" variant="secondary" disabled={busy || page >= lastPage} onClick={() => setPage(page + 1)}>
            下一页
          </Button>
        </nav>
      )}
      <ConfirmDialog
        open={!!rejecting}
        title="确认驳回这条 AI 回答？"
        description={`驳回后，「${rejecting?.postTitle ?? ''}」下的这条回答将被隐藏，并移出复核队列。`}
        danger
        confirmLabel="确认驳回"
        busy={review.isPending}
        onCancel={() => setRejecting(null)}
        onConfirm={() => rejecting && review.mutate({ item: rejecting, decision: 'reject' })}
      />
    </div>
  );
}
