import { useState, type ReactNode } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { eventsApi } from '../../api/events';
import { android } from '../reminders/native';
import { TodoReminderStatus } from './TodoReminderStatus';
import type { TodoResponse } from '../../api/types';
import { Button, buttonClass } from '../../shared/components/Button';
import { ConfirmDialog } from '../../shared/components/ConfirmDialog';
import { PageHeader } from '../../shared/components/PageHeader';
import { ErrorState, InlineError, LoadingState } from '../../shared/components/States';
import { PriorityBadge, ScopeBadge, TodoStatusBadge, TodoTypeBadge } from '../../shared/components/Badges';
import { formatDateTime } from '../../shared/lib/datetime';
import { TODO_SCOPE_LABELS, TODO_STATUS_LABELS, TODO_TYPE_LABELS } from '../../shared/lib/labels';
import { invalidateTodoData } from './invalidate';
import styles from './todos.module.css';

function DetailItem({ label, children, desktopOnly }: { label: string; children: ReactNode; desktopOnly?: boolean }) {
  if (desktopOnly && android) return null;
  return (
    <div className={desktopOnly ? `${styles.detailItem} ${styles.desktopOnly}` : styles.detailItem}>
      <span className={styles.detailLabel}>{label}</span>
      <span>{children}</span>
    </div>
  );
}

export function TodoDetailPage() {
  const { id } = useParams();
  const todoId = id ?? '';
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [confirmDelete, setConfirmDelete] = useState(false);
  const [actionError, setActionError] = useState<unknown>(null);

  const query = useQuery({
    queryKey: ['todo', todoId],
    queryFn: ({ signal }) => eventsApi.get(todoId, signal),
    enabled: Boolean(todoId),
  });

  const complete = useMutation({
    mutationFn: (todo: TodoResponse) => eventsApi.complete(todo.id),
    onSuccess: async () => {
      setActionError(null);
      await invalidateTodoData(queryClient, todoId);
    },
    onError: (error) => setActionError(error),
  });

  const remove = useMutation({
    mutationFn: (todo: TodoResponse) => eventsApi.remove(todo.id),
    onSuccess: async () => {
      await invalidateTodoData(queryClient, todoId);
      navigate('/todos', { replace: true });
    },
    onError: (error) => {
      setConfirmDelete(false);
      setActionError(error);
    },
  });

  const subscription = useMutation({
    mutationFn: (todo: TodoResponse) =>
      todo.isSubscribed ? eventsApi.unsubscribe(todo.id) : eventsApi.subscribe(todo.id),
    onSuccess: async () => {
      setActionError(null);
      await invalidateTodoData(queryClient, todoId);
    },
    onError: (error) => setActionError(error),
  });

  if (query.isPending) {
    return (
      <div className="page">
        <PageHeader title="待办详情" backTo="/todos" backLabel="返回待办列表" />
        <LoadingState label="正在加载待办详情…" />
      </div>
    );
  }

  if (query.isError) {
    return (
      <div className="page">
        <PageHeader title="待办详情" backTo="/todos" backLabel="返回待办列表" />
        <ErrorState error={query.error} onRetry={() => void query.refetch()} />
      </div>
    );
  }

  const todo = query.data;
  const isPersonal = todo.scope === 'Personal';
  const canSubscribe = todo.scope === 'Campus' && todo.type === 'Lecture';

  return (
    <div className="page">
      <PageHeader
        title={todo.title}
        subtitle={`${TODO_TYPE_LABELS[todo.type]} · ${TODO_SCOPE_LABELS[todo.scope]}`}
        backTo="/todos"
        backLabel="返回待办列表"
      />

      <div className="row">
        <TodoTypeBadge type={todo.type} />
        <TodoStatusBadge status={todo.status} />
        <PriorityBadge priority={todo.priority} />
        <ScopeBadge scope={todo.scope} />
      </div>

      <InlineError error={actionError} />

      <section className="card stack-lg">
        {todo.description ? <p className="pre-wrap">{todo.description}</p> : <p className="muted">没有填写描述。</p>}

        <div className={styles.detailGrid}>
          <DetailItem label="开始时间" desktopOnly>{formatDateTime(todo.startTime)}</DetailItem>
          <DetailItem label="截止时间">{formatDateTime(todo.dueTime)}</DetailItem>
          {android && todo.status === 'Published' && todo.dueTime && (
            <DetailItem label="提醒"><TodoReminderStatus todo={todo} /></DetailItem>
          )}
          <DetailItem label="结束时间" desktopOnly>{formatDateTime(todo.endTime)}</DetailItem>
          <DetailItem label="地点">{todo.location ?? '未填写'}</DetailItem>
          <DetailItem label="关联课程">{todo.courseName ?? '无'}</DetailItem>
          <DetailItem label="来源">{todo.sourceType}</DetailItem>
          <DetailItem label="来源链接">
            {todo.sourceUrl ? (
              /^https?:\/\//.test(todo.sourceUrl) ? (
                <a href={todo.sourceUrl} target="_blank" rel="noreferrer noopener">
                  查看来源
                </a>
              ) : (
                '链接不安全，已隐藏'
              )
            ) : (
              '无'
            )}
          </DetailItem>
          <DetailItem label="最近核验">{formatDateTime(todo.lastVerifiedAt)}</DetailItem>
          <DetailItem label="最后更新">{formatDateTime(todo.updatedAt)}</DetailItem>
          {canSubscribe ? <DetailItem label="订阅状态">{todo.isSubscribed ? '已订阅' : '未订阅'}</DetailItem> : null}
        </div>
      </section>

      <div className="row">
        {isPersonal && todo.status !== 'Completed' ? (
          <Button
            onClick={() => complete.mutate(todo)}
            loading={complete.isPending}
            disabled={todo.status === 'Cancelled'}
          >
            标记完成
          </Button>
        ) : null}
        {isPersonal ? (
          <>
            <Link className={buttonClass('secondary', 'sm')} to={`/todos/${todo.id}/edit`}>
              编辑
            </Link>
            <Button variant="dangerGhost" size="sm" onClick={() => setConfirmDelete(true)}>
              删除
            </Button>
          </>
        ) : null}
        {canSubscribe ? (
          <Button
            variant={todo.isSubscribed ? 'secondary' : 'primary'}
            onClick={() => subscription.mutate(todo)}
            loading={subscription.isPending}
          >
            {todo.isSubscribed ? '取消订阅' : '订阅讲座提醒'}
          </Button>
        ) : null}
      </div>

      {!isPersonal ? (
        <p className="small muted">
          当前接口不返回创建者信息，共享事项（{TODO_SCOPE_LABELS[todo.scope]} ·{' '}
          {TODO_STATUS_LABELS[todo.status]}）在首版保持只读
          {canSubscribe ? '，仅提供讲座订阅与退订。' : '。'}
        </p>
      ) : null}

      <ConfirmDialog
        open={confirmDelete}
        title="删除这条待办？"
        description="删除后无法恢复，对应的提醒计划也会一并清除。"
        confirmLabel="删除"
        danger
        busy={remove.isPending}
        onConfirm={() => remove.mutate(todo)}
        onCancel={() => setConfirmDelete(false)}
      />
    </div>
  );
}
