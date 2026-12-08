import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { eventsApi } from '../../api/events';
import type { TodoPayload } from '../../api/types';
import { PageHeader } from '../../shared/components/PageHeader';
import { TodoForm } from './TodoForm';
import { invalidateTodoData } from './invalidate';

export function TodoCreatePage() {
  const navigate = useNavigate();
  const queryClient = useQueryClient();

  const mutation = useMutation({
    mutationFn: (payload: TodoPayload) => eventsApi.create(payload),
    onSuccess: async (todo) => {
      await invalidateTodoData(queryClient, todo.id);
      navigate(`/todos/${todo.id}`, { replace: true });
    },
  });

  return (
    <div className="page">
      <PageHeader
        title="新建待办"
        subtitle="记录作业、考试、答辩或自定义事项，后端会按类型生成提醒计划。"
        backTo="/todos"
        backLabel="返回待办列表"
      />
      <TodoForm
        submitLabel="保存待办"
        submitting={mutation.isPending}
        error={mutation.error}
        onSubmit={(payload) => mutation.mutate(payload)}
        onCancel={() => navigate('/todos')}
      />
    </div>
  );
}
