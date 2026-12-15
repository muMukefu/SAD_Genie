import type { QueryClient } from '@tanstack/react-query';

/** 待办写入成功后，刷新列表、详情、首页、课程待办与待发送提醒。 */
export async function invalidateTodoData(queryClient: QueryClient, todoId?: string): Promise<void> {
  await Promise.all([
    queryClient.invalidateQueries({ queryKey: ['courses'] }),
    queryClient.invalidateQueries({ queryKey: ['todos'] }),
    queryClient.invalidateQueries({ queryKey: ['home'] }),
    queryClient.invalidateQueries({ queryKey: ['reminders'] }),
    queryClient.invalidateQueries({ queryKey: ['courseEvents'] }),
    todoId ? queryClient.invalidateQueries({ queryKey: ['todo', todoId] }) : Promise.resolve(),
  ]);
}
