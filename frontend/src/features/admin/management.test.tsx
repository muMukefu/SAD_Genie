// @vitest-environment jsdom
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { AppRoutes } from '../../app/App';
import { ContentPage, ReportsPage } from './ManagementPages';
import { moderationApi } from '../../api/moderation';
import { ReportButton } from '../boards/PostActions';

vi.mock('../../app/session/SessionContext', () => ({
  useSession: () => ({ session: { userId: 'a1', nickname: '管理员', role: 'Admin' } }),
}));

function mount(path: string, element = <AppRoutes />) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={client}><MemoryRouter initialEntries={[path]}>{element}</MemoryRouter></QueryClientProvider>);
  return client;
}

beforeEach(() => {
  HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', ''); };
  HTMLDialogElement.prototype.close = function () { this.removeAttribute('open'); };
  vi.spyOn(moderationApi, 'overview').mockResolvedValue({
    users: 5, posts: 20, comments: 4, muted: 0, pending: 2, reviews: 1, trend: [],
  });
});
afterEach(() => { cleanup(); vi.restoreAllMocks(); });

it('管理员从课表链接进入独立后台，显示真实待处理总数', async () => {
  vi.spyOn(moderationApi, 'page').mockResolvedValue({ page: 1, pageSize: 12, total: 0, items: [] });
  mount('/courses/timetable');
  expect(await screen.findByText('共 2 条')).toBeTruthy();
  const nav = screen.getByRole('navigation', { name: '后台导航' });
  expect(within(nav).getAllByRole('link')).toHaveLength(5);
  expect(screen.queryByText(/AI 复核|AI 回答复核/)).toBeNull();
  const bottom = screen.getByRole('navigation', { name: '后台底部导航' });
  const destinations = (menu: HTMLElement) => within(menu).getAllByRole('link').map(link => link.getAttribute('href'));
  expect(destinations(bottom)).toEqual(destinations(nav));
  expect(screen.queryByText(/课表|待办|我的课程/)).toBeNull();
  fireEvent.click(within(nav).getByText('举报处理'));
  expect(await screen.findByText('暂无举报记录')).toBeTruthy();
  fireEvent.click(screen.getByText('已处理'));
  await waitFor(() => expect(moderationApi.page).toHaveBeenCalledWith('reports', 1, '', true, expect.any(AbortSignal)));
});

it('当前管理员不可操作自己，禁言需填写原因', async () => {
  const user = { nickname: '测试', email: 'student@example.test', isMuted: false, postCount: 1, muteReason: null };
  vi.spyOn(moderationApi, 'page').mockResolvedValue({ page: 1, pageSize: 12, total: 2, items: [
    { ...user, id: 'a1', role: 'Admin' }, { ...user, id: 'u2', role: 'Student' },
  ] });
  const change = vi.spyOn(moderationApi, 'changeUser').mockResolvedValue();
  mount('/admin/users');
  fireEvent.click(await screen.findByRole('button', { name: '禁言' }));
  expect(screen.queryByText('设为学生')).toBeNull();
  const submit = within(screen.getByRole('dialog')).getByRole('button', { name: '禁言' });
  expect(submit.hasAttribute('disabled')).toBe(true);
  fireEvent.change(screen.getByLabelText('处理原因'), { target: { value: ' 重复广告 ' } });
  fireEvent.click(submit);
  await waitFor(() => expect(change).toHaveBeenCalledWith('u2', 'mute', '重复广告'));
});

it.each([null, 'c1'])('举报入口提交正确对象及原因，评论 ID 为 %s', async commentId => {
  const report = vi.spyOn(moderationApi, 'report').mockResolvedValue();
  mount('/posts/p1', <ReportButton postId="p1" commentId={commentId} />);
  fireEvent.click(screen.getByText(commentId ? '举报评论' : '举报帖子'));
  fireEvent.change(screen.getByLabelText('举报原因'), { target: { value: '垃圾信息' } });
  fireEvent.click(screen.getByText('提交举报'));
  expect((await screen.findByText('已举报')).hasAttribute('disabled')).toBe(true);
  expect(report).toHaveBeenCalledWith('p1', commentId, '垃圾信息');
});

it.each(['content', 'reports'] as const)('管理员从 %s 删除帖子后清除搜索缓存', async section => {
  const remove = vi.spyOn(moderationApi, 'remove').mockResolvedValue();
  const decide = vi.spyOn(moderationApi, 'decide').mockResolvedValue();
  const common = { id: 'row1', postId: 'p1', content: '帖子正文', author: '同学' };
  const publication = { ...common, title: '待删除帖子', createdAt: '2026-12-24T12:00:00Z' };
  const report = { ...common, postTitle: '待删除帖子', createdUtc: publication.createdAt,
    reason: '垃圾信息', reporter: '举报人', state: 'Pending' as const };
  vi.spyOn(moderationApi, 'page').mockResolvedValue({
    page: 1, pageSize: 12, total: 1, items: [section === 'content' ? publication : report],
  });
  const client = mount('/admin/' + section, section === 'content' ? <ContentPage /> : <ReportsPage />);
  const searchKey = ['boardPosts', 'search', { q: '帖子' }];
  client.setQueryData(searchKey, { items: [{ postId: 'p1' }], summary: '旧摘要' });
  fireEvent.click(await screen.findByRole('button', { name: /删除(违规)?帖子/ }));
  fireEvent.change(screen.getByLabelText('处理原因'), { target: { value: '垃圾信息' } });
  fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: '确认删除' }));
  await waitFor(() => expect(client.getQueryData(searchKey)).toBeUndefined());
  if (section === 'content') expect(remove).toHaveBeenCalledWith('p1', null, '垃圾信息');
  else expect(decide).toHaveBeenCalledWith('row1', 'remove', '垃圾信息');
});

it('管理员删除评论后刷新帖子详情、我的评论和互动消息', async () => {
  const remove = vi.spyOn(moderationApi, 'remove').mockResolvedValue();
  vi.spyOn(moderationApi, 'page').mockResolvedValue({ page: 1, pageSize: 12, total: 1, items: [
    { id: 'c1', postId: 'p1', title: '测试帖子', content: '待删除正文', author: '同学', createdAt: '2026-12-24T12:00:00Z' },
  ] });
  const client = mount('/admin/content?comments=1', <ContentPage />);
  const detail = ['post', 'p1'];
  const comments = ['community', 'comments', 1];
  const messages = ['community', 'messages', 1];
  const search = ['boardPosts', 'search', { q: '帖子' }];
  for (const key of [detail, comments, messages, search]) client.setQueryData(key, {});
  fireEvent.click(await screen.findByRole('button', { name: '删除评论' }));
  fireEvent.change(screen.getByLabelText('处理原因'), { target: { value: '垃圾信息' } });
  fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: '确认删除' }));
  await screen.findByText('已完成操作，详情可在操作日志中查看。');
  expect(remove).toHaveBeenCalledWith('p1', 'c1', '垃圾信息');
  for (const key of [detail, comments, messages]) expect(client.getQueryState(key)?.isInvalidated).toBe(true);
  expect(client.getQueryState(search)?.isInvalidated).toBe(false);
});
