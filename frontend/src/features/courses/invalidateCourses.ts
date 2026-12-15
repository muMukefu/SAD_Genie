import type { QueryClient } from '@tanstack/react-query';

/** 课程创建/确认/编辑/退课/导入后刷新课程、板块、首页、待办与提醒相关缓存。 */
export async function invalidateCourseData(queryClient: QueryClient, courseId?: string): Promise<void> {
  await Promise.all([
    queryClient.invalidateQueries({ queryKey: ['todo'] }),
    queryClient.invalidateQueries({ queryKey: ['courses'] }),
    queryClient.invalidateQueries({ queryKey: ['home'] }),
    queryClient.invalidateQueries({ queryKey: ['todos'] }),
    queryClient.invalidateQueries({ queryKey: ['reminders'] }),
    queryClient.invalidateQueries({ queryKey: ['importHistory'] }),
    queryClient.invalidateQueries({ queryKey: courseId ? ['courseSchedule', courseId] : ['courseSchedule'] }),
    queryClient.invalidateQueries({ queryKey: courseId ? ['courseEvents', courseId] : ['courseEvents'] }),
    queryClient.invalidateQueries({ queryKey: ['courseTags'] }),
    queryClient.invalidateQueries({ queryKey: ['boardPosts'] }),
    queryClient.invalidateQueries({ queryKey: ['favoritePosts'] }),
    queryClient.invalidateQueries({ queryKey: ['post'] }),
  ]);
}
