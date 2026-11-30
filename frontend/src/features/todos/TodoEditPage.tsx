import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { eventsApi } from '../../api/events';
import type { TodoPayload } from '../../api/types';
import { buttonClass } from '../../shared/components/Button';
import { PageHeader } from '../../shared/components/PageHeader';
import { ErrorState, LoadingState } from '../../shared/components/States';
import { TodoForm } from './TodoForm';
import { invalidateTodoData } from './invalidate';

export function TodoEditPage() {
  const { id } = useParams();
  const todoId = id ?? '';
  const navigate = useNavigate();
  const queryClient = useQueryClient();

  const query = useQuery({
    queryKey: ['todo', todoId],
    queryFn: ({ signal }) => eventsApi.get(todoId, signal),
    enabled: Boolean(todoId),
  });

  const mutation = useMutation({
    mutationFn: (payload: TodoPayload) => eventsApi.update(todoId, payload),
    onSuccess: async () => {
      await invalidateTodoData(queryClient, todoId);
      navigate(`/todos/${todoId}`, { replace: true });
    },
  });

  if (query.isPending) {
    return (
      <div className="page">
        <PageHeader title="编辑待办" backTo={`/todos/${todoId}`} backLabel="返回详情" />
        <LoadingState label="正在加载待办…" />
      </div>
    );
  }

  if (query.isError) {
    return (
      <div className="page">
        <PageHeader title="编辑待办" backTo={`/todos/${todoId}`} backLabel="返回详情" />
        <ErrorState error={query.error} onRetry={() => void query.refetch()} />
      </div>
    );
  }

  if (query.data.scope !== 'Personal') {
    return (
      <div className="page">
        <PageHeader title="编辑待办" backTo={`/todos/${todoId}`} backLabel="返回详情" />
        <div className="card stack">
          <p>共享事项在首版不可编辑。</p>
          <p className="small muted">当前接口未返回创建者标识，无法可靠判断编辑权限。</p>
          <Link className={buttonClass('secondary', 'sm')} to={`/todos/${todoId}`}>
            返回详情
          </Link>
        </div>
      </div>
    );
  }

  return (
    <div className="page">
      <PageHeader
        title="编辑待办"
        subtitle="保存时会整对象更新，并保留未修改的状态字段。"
        backTo={`/todos/${todoId}`}
        backLabel="返回详情"
      />
      <TodoForm
        initial={query.data}
        submitLabel="保存修改"
        submitting={mutation.isPending}
        error={mutation.error}
        onSubmit={(payload) => mutation.mutate(payload)}
        onCancel={() => navigate(`/todos/${todoId}`)}
      />
    </div>
  );
}
