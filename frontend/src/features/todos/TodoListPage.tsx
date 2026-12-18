import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Link, useSearchParams } from 'react-router-dom';
import { eventsApi } from '../../api/events';
import type { TodoStatus, TodoType } from '../../api/types';
import { Button, buttonClass } from '../../shared/components/Button';
import { PageHeader } from '../../shared/components/PageHeader';
import { EmptyState, ErrorState, InlineError, LoadingState } from '../../shared/components/States';
import { Select } from '../../shared/components/FormField';
import { TODO_STATUS_LABELS, TODO_TYPE_LABELS, TODO_TYPE_OPTIONS } from '../../shared/lib/labels';
import { TodoCard } from './TodoCard';
import { invalidateTodoData } from './invalidate';
import styles from './todos.module.css';

const TYPE_VALUES = TODO_TYPE_OPTIONS.map(([value]) => value);
const STATUS_VALUES: TodoStatus[] = ['Draft', 'Published', 'Completed', 'Cancelled'];

export function TodoListPage() {
  const queryClient = useQueryClient();
  const [searchParams, setSearchParams] = useSearchParams();
  const typeParam = searchParams.get('type');
  const statusParam = searchParams.get('status');
  const type: TodoType | '' = TYPE_VALUES.includes(typeParam as TodoType) ? (typeParam as TodoType) : '';
  const status: TodoStatus | '' = STATUS_VALUES.includes(statusParam as TodoStatus)
    ? (statusParam as TodoStatus)
    : '';
  const [actionError, setActionError] = useState<unknown>(null);

  function updateFilters(nextType: TodoType | '', nextStatus: TodoStatus | '') {
    const params = new URLSearchParams();
    if (nextType) params.set('type', nextType);
    if (nextStatus) params.set('status', nextStatus);
    setSearchParams(params, { replace: true });
  }

  const query = useQuery({
    queryKey: ['todos', { type, status }],
    queryFn: ({ signal }) =>
      eventsApi.list({ type: type || undefined, status: status || undefined }, signal),
  });

  const complete = useMutation({
    mutationFn: (id: string) => eventsApi.complete(id),
    onSuccess: async () => {
      setActionError(null);
      await invalidateTodoData(queryClient);
    },
    onError: (error) => setActionError(error),
  });

  return (
    <div className="page">
      <PageHeader
        title="待办事项"
        subtitle="作业、考试、答辩、讲座与自定义事项统一管理。"
        actions={
          <Link className={buttonClass('primary', 'sm')} to="/todos/new">
            新建待办
          </Link>
        }
      />

      <div className={styles.filterRow}>
        <div className="stack" style={{ gap: 4 }}>
          <label className="small muted" htmlFor="todo-filter-type">
            类型
          </label>
          <Select
            id="todo-filter-type"
            value={type}
            onChange={(event) => updateFilters(event.target.value as TodoType | '', status)}
          >
            <option value="">全部类型</option>
            {TODO_TYPE_OPTIONS.map(([value, label]) => (
              <option key={value} value={value}>
                {label}
              </option>
            ))}
          </Select>
        </div>
        <div className="stack" style={{ gap: 4 }}>
          <label className="small muted" htmlFor="todo-filter-status">
            状态
          </label>
          <Select
            id="todo-filter-status"
            value={status}
            onChange={(event) => updateFilters(type, event.target.value as TodoStatus | '')}
          >
            <option value="">全部状态</option>
            {STATUS_VALUES.map((value) => (
              <option key={value} value={value}>
                {TODO_STATUS_LABELS[value]}
              </option>
            ))}
          </Select>
        </div>
      </div>

      {type || status ? (
        <div className="row">
          <span className="small muted">
            当前筛选：
            {type ? TODO_TYPE_LABELS[type] : '全部类型'} · {status ? TODO_STATUS_LABELS[status] : '全部状态'}
          </span>
          <Button variant="ghost" size="sm" onClick={() => updateFilters('', '')}>
            重置
          </Button>
        </div>
      ) : null}

      <InlineError error={actionError} />

      {query.isPending ? <LoadingState label="正在加载待办…" /> : null}
      {query.isError ? <ErrorState error={query.error} onRetry={() => void query.refetch()} /> : null}

      {query.isSuccess && query.data.length === 0 ? (
        <EmptyState
          title="没有符合条件的待办"
          description="调整筛选条件，或新建一条个人待办。"
          action={
            <Link className={buttonClass('primary', 'sm')} to="/todos/new">
              新建待办
            </Link>
          }
        />
      ) : null}

      {query.isSuccess && query.data.length > 0 ? (
        <div className="stack">
          {query.data.map((todo) => (
            <TodoCard
              key={todo.id}
              todo={todo}
              actions={
                <>
                  <Link className={buttonClass('secondary', 'sm')} to={`/todos/${todo.id}`}>
                    查看详情
                  </Link>
                  {todo.scope === 'Personal' && todo.status === 'Published' ? (
                    <Button
                      size="sm"
                      variant="ghost"
                      loading={complete.isPending && complete.variables === todo.id}
                      onClick={() => complete.mutate(todo.id)}
                    >
                      标记完成
                    </Button>
                  ) : null}
                </>
              }
            />
          ))}
        </div>
      ) : null}
    </div>
  );
}

