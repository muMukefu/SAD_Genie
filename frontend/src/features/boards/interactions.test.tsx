// @vitest-environment jsdom
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { createElement as h, createRef } from 'react';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useMatch, useNavigate } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { boardsApi } from '../../api/boards';
import { api, authApi, SESSION_STORAGE_KEY } from '../../api/client';
import { coursesApi } from '../../api/courses';
import { PostDetailPage } from './PostDetailPage';
import { AiReplySettingsPage } from '../profile/AiReplySettingsPage';
import { aiPreferenceApi } from '../../api/aiPreference';
import { remindersApi } from '../../api/reminders';
import type { CommentResponse, PostResponse } from '../../api/types';
import { BoardListPage } from './BoardListPage';
import { PostCreatePage } from './PostCreatePage';
import { BoardPage } from './BoardPage';
import { LikeButton } from './LikeButton';
import { FavoriteButton } from './FavoriteButton';
import { FavoritesPage } from './FavoritesPage';
import { CommentActions, PostDeleteButton } from './PostActions';
import { SettingsTab } from '../reminders/SettingsTab';

vi.mock('../../app/session/SessionContext', () => ({ useSession: () => ({ session: { userId: 'u1' } }) }));
const post: PostResponse = { id: 'p1', boardId: 'b1', authorId: 'u1', title: '数据库讨论', content: '正文', zone: 'QnA', teachingWeek: 1, replyCount: 2, authorNickname: '同学', createdAt: '2026-12-13T10:00:00Z', likeCount: 2, likedByMe: false, favoritedByMe: false, favoriteCount: 0 };
const comment: CommentResponse = { id: 'c1', authorId: 'u1', authorNickname: '同学', isAIAnswer: false, confidence: null, reviewStatus: 'None', content: '回复', createdAt: post.createdAt, feedbackSubmitted: false };
const settings = { quietHoursEnabled: true, quietHoursStartHour: 23, quietHoursStartMinute: 15, quietHoursEndHour: 7, quietHoursEndMinute: 30 };
function mount(element: React.ReactElement, path = '/boards/b1') {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: false } } });
  client.setQueryData(['post', post.id], { post, comments: [comment] });
  render(h(QueryClientProvider, { client }, h(MemoryRouter, { initialEntries: [path] }, h(Routes, null,
    h(Route, { path: '/boards', element }),
    h(Route, { path: '/boards/:boardId', element }),
    h(Route, { path: '/posts/:postId', element }),
  ))));
  return client;
}
beforeEach(() => {
  HTMLElement.prototype.scrollIntoView = vi.fn();
  HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', ''); };
  HTMLDialogElement.prototype.close = function () { this.removeAttribute('open'); };
});
afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

describe('学习交流区操作', () => {
  // 仅在隔离的本地 API 上显式运行，会创建合成账号、帖子并调用一次真实模型。
  it.runIf(import.meta.env.VITE_SEARCH_LIVE === '1')('search-live 真实摘要与缓存', async () => {
    expect(import.meta.env.VITE_API_BASE_URL).toMatch(/^http:\/\/127\.0\.0\.1:\d+\/api$/);
    const auth = await authApi.register(`search-${crypto.randomUUID()}@example.com`, crypto.randomUUID(), '搜索测试');
    sessionStorage.setItem(SESSION_STORAGE_KEY, JSON.stringify(auth));
    try {
      const quota = async () => (await api.get<{ DailyQuota: { Used: number } }>('/users/me/ai-preference')).DailyQuota.Used;
      expect(await quota()).toBe(0);
      const publish = (title: string, content: string) =>
        api.post<PostResponse>('/posts', { title, content, zone: 'QnA', aiReplyEnabled: false });
      const first = await publish('数据库实验 DDL', '数据库实验报告周五提交，需要附上查询截图。');
      const single = await boardsApi.searchCommunity({ q: 'ddl' });
      expect(single.summary).toBeNull();
      expect(await quota()).toBe(0);
      const second = await publish('数据库作业截止时间', '周五前在课程平台上传实验报告。');
      mount(h(BoardListPage), '/boards');
      fireEvent.change(screen.getByLabelText('搜索学习交流区'), { target: { value: 'DDL' } });
      const start = performance.now();
      fireEvent.click(screen.getByRole('button', { name: '搜索' }));
      await screen.findByText('相似匹配 · 1', {}, { timeout: 15000 });
      const elapsed = performance.now() - start;
      expect(screen.getByText('AI 总结 · 基于 2 条帖子')).toBeTruthy();
      expect(await quota()).toBe(1);
      const again = performance.now();
      const result = await boardsApi.searchCommunity({ q: 'ddl' });
      const cached = performance.now() - again;
      expect(result.items.map(i => i.postId)).toEqual([first.id, second.id]);
      expect(result.summaryPostCount).toBe(2);
      expect(result.summary).toBeTruthy();
      expect(Array.from(result.summary!).length).toBeLessThanOrEqual(120);
      expect(screen.getByText(result.summary!)).toBeTruthy();
      expect(await quota()).toBe(1);
      console.log('search-live', JSON.stringify({ summary: result.summary, elapsed, cached }));
    } finally {
      sessionStorage.removeItem(SESSION_STORAGE_KEY);
    }
  }, 30000);

  it('未选课用户可筛选全站、多标签帖只显示一次', async () => {
    vi.spyOn(boardsApi, 'community').mockResolvedValue({ followed: [], hot: [], unread: 0 });
    const tags = [{ id: 'a', name: '语音识别', code: '101' }, { id: 'b', name: '数据结构', code: '102' }];
    vi.spyOn(boardsApi, 'tags').mockResolvedValue(tags);
    const search = vi.spyOn(boardsApi, 'searchCommunity').mockResolvedValue({
      query: '复习', summary: null, summaryPostCount: 0, items: [],
    });
    const feed = vi.spyOn(boardsApi, 'feed').mockResolvedValue({
      items: [{ ...post, boardId: null, tags }], total: 1, page: 1, pageSize: 10,
    });
    mount(h(BoardListPage), '/boards');
    expect(await screen.findAllByText(post.title)).toHaveLength(1);
    expect(screen.getByRole('button', { name: '学习分享' }).getAttribute('aria-pressed')).toBe('true');
    expect(feed).toHaveBeenCalledWith(expect.objectContaining({ zone: 'Casual' }), expect.any(AbortSignal));
    fireEvent.click(screen.getByRole('button', { name: '全部' }));
    await waitFor(() => expect(feed).toHaveBeenLastCalledWith(expect.objectContaining({ zone: undefined }), expect.any(AbortSignal)));
    fireEvent.click(await screen.findByText('#语音识别'));
    fireEvent.change(screen.getByLabelText('排序'), { target: { value: 'latest' } });
    fireEvent.click(screen.getByRole('button', { name: '问题讨论' }));
    fireEvent.change(screen.getByLabelText('搜索学习交流区'), { target: { value: '复习' } });
    expect(search).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: '搜索' }));
    await waitFor(() => expect(search).toHaveBeenLastCalledWith({
      courseTag: '101', q: '复习', zone: 'QnA',
    }, expect.any(AbortSignal)));
    await screen.findByText('没有符合条件的帖子');
    expect(screen.queryByText(/AI 总结/)).toBeNull();
  });

  it('搜索按接口顺序展示两组帖子，摘要为空时仍能打开详情', async () => {
    vi.spyOn(boardsApi, 'community').mockResolvedValue({ followed: [], hot: [], unread: 0 });
    vi.spyOn(boardsApi, 'tags').mockResolvedValue([]);
    const item = { postId: 'p1', title: 'DDL 时间', excerpt: '周五提交', authorNickname: '同学',
      boardName: null, courseTags: ['软件工程'], createdAt: post.createdAt, url: '/posts/p1' };
    vi.spyOn(boardsApi, 'searchCommunity').mockResolvedValue({
      query: 'DDL', summary: null, summaryPostCount: 0, items: [
        { ...item, matchType: 'Exact', similarity: null },
        { ...item, postId: 'p2', url: '/posts/p2', title: '作业截止', matchType: 'Similar', similarity: 0.95 },
      ],
    });
    mount(h(BoardListPage), '/boards?search=DDL');
    await screen.findByText('相似匹配 · 1');
    expect(screen.getByText('完全匹配 · 1')).toBeTruthy();
    expect(screen.queryByText(/AI 总结/)).toBeNull();
    expect(screen.getAllByRole('article').map(a => a.querySelector('a')?.getAttribute('href')))
      .toEqual(['/posts/p1', '/posts/p2']);
  });

  it('从搜索结果删除帖子并返回后，不再显示旧链接或旧摘要', async () => {
    vi.spyOn(boardsApi, 'community').mockResolvedValue({ followed: [], hot: [], unread: 0 });
    vi.spyOn(boardsApi, 'tags').mockResolvedValue([]);
    const publicPost = { ...post, boardId: null };
    const search = vi.spyOn(boardsApi, 'searchCommunity').mockResolvedValueOnce({
      query: 'DDL', summary: '包含将被删除的帖子', summaryPostCount: 2, items: [{
        postId: post.id, title: post.title, excerpt: post.content, authorNickname: post.authorNickname,
        boardName: null, courseTags: [], createdAt: post.createdAt, url: '/posts/p1',
        matchType: 'Exact', similarity: null,
      }],
    }).mockResolvedValue({ query: 'DDL', summary: null, summaryPostCount: 0, items: [] });
    vi.spyOn(boardsApi, 'post').mockResolvedValue({ post: publicPost, comments: [] });
    const remove = vi.spyOn(boardsApi, 'removePost').mockResolvedValue(undefined);
    function SearchAndDetail() {
      return useMatch('/posts/:postId') ? h(PostDetailPage) : h(BoardListPage);
    }
    mount(h(SearchAndDetail), '/boards?search=DDL');
    fireEvent.click(await screen.findByRole('link', { name: post.title }));
    fireEvent.click(await screen.findByRole('button', { name: '删除帖子' }));
    fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: '删除帖子' }));
    await screen.findByText('没有符合条件的帖子');
    expect(remove).toHaveBeenCalledWith(post.id);
    expect(search).toHaveBeenCalledTimes(2);
    expect(screen.queryByRole('link', { name: post.title })).toBeNull();
    expect(screen.queryByText('包含将被删除的帖子')).toBeNull();
  });

  it('返回搜索时复用近期结果，缓存过期后刷新其他用户的发帖和删除', async () => {
    vi.spyOn(boardsApi, 'community').mockResolvedValue({ followed: [], hot: [], unread: 0 });
    vi.spyOn(boardsApi, 'tags').mockResolvedValue([]);
    vi.spyOn(boardsApi, 'post').mockResolvedValue({ post, comments: [] });
    const oldItem = { postId: post.id, title: post.title, excerpt: post.content, authorNickname: post.authorNickname,
      boardName: null, courseTags: [], createdAt: post.createdAt, url: '/posts/p1',
      matchType: 'Exact' as const, similarity: null };
    const initial = { query: 'DDL', summary: null, summaryPostCount: 0, items: [oldItem] };
    const search = vi.spyOn(boardsApi, 'searchCommunity').mockResolvedValueOnce(initial)
      .mockResolvedValue({ ...initial, items: [{ ...oldItem, postId: 'p2', title: '其他用户刚发布的帖子' }] });
    function SearchAndDetail() {
      return useMatch('/posts/:postId') ? h(PostDetailPage) : h(BoardListPage);
    }
    const client = mount(h(SearchAndDetail), '/boards?search=DDL');
    fireEvent.click(await screen.findByRole('link', { name: post.title }));
    fireEvent.click(await screen.findByRole('link', { name: '返回学习交流区' }));
    expect(await screen.findByRole('link', { name: post.title })).toBeTruthy();
    expect(search).toHaveBeenCalledTimes(1);

    fireEvent.click(screen.getByRole('link', { name: post.title }));
    const [cachedSearch] = client.getQueriesData({ queryKey: ['boardPosts', 'search'] });
    client.setQueryData(cachedSearch[0], initial, { updatedAt: Date.now() - 31_000 });
    fireEvent.click(await screen.findByRole('link', { name: '返回学习交流区' }));
    expect(await screen.findByRole('link', { name: '其他用户刚发布的帖子' })).toBeTruthy();
    expect(screen.queryByRole('link', { name: post.title })).toBeNull();
    expect(search).toHaveBeenCalledTimes(2);
  });

  it('搜索失败可重试，重新提交相同关键词也会更新结果', async () => {
    vi.spyOn(boardsApi, 'community').mockResolvedValue({ followed: [], hot: [], unread: 0 });
    vi.spyOn(boardsApi, 'tags').mockResolvedValue([]);
    const search = vi.spyOn(boardsApi, 'searchCommunity')
      .mockRejectedValueOnce(new Error('暂时无法搜索'))
      .mockResolvedValue({ query: 'DDL', summary: null, summaryPostCount: 0, items: [] });
    mount(h(BoardListPage), '/boards?search=DDL');
    expect(await screen.findByText('暂时无法搜索')).toBeTruthy();
    expect(search).toHaveBeenCalledTimes(1);
    fireEvent.click(screen.getByRole('button', { name: '重试' }));
    await screen.findByText('没有符合条件的帖子');
    expect(search).toHaveBeenCalledTimes(2);
    fireEvent.click(screen.getByRole('button', { name: '搜索' }));
    await waitFor(() => expect(search).toHaveBeenCalledTimes(3));
  });

  it('热门课程可以主动关注，互动消息支持标为已读', async () => {
    vi.spyOn(boardsApi, 'tags').mockResolvedValue([{ id: 'a', name: '网络', code: '101' }]);
    const summary = vi.spyOn(boardsApi, 'community').mockResolvedValue({
      followed: [], hot: [{ id: 'a', count: 3 }], unread: 1,
    });
    const follow = vi.spyOn(boardsApi, 'follow').mockResolvedValue(undefined);
    vi.spyOn(boardsApi, 'feed').mockResolvedValue({ items: [post], total: 1, page: 1, pageSize: 10 });
    vi.spyOn(boardsApi, 'activity').mockResolvedValue({ total: 1, items: [{
      id: 'm', postId: post.id, title: post.title, content: '好问题', nickname: '同学', createdAt: post.createdAt,
    }] });
    const read = vi.spyOn(boardsApi, 'read').mockResolvedValue(undefined);
    mount(h(BoardListPage), '/boards');
    fireEvent.click(await screen.findByText('热门榜'));
    await screen.findByText('第 1 名');
    fireEvent.click(screen.getByText('#网络 · 3 篇'));
    summary.mockResolvedValue({ followed: ['a'], hot: [], unread: 1 });
    fireEvent.click(await screen.findByText('关注此标签'));
    await screen.findByText('取消关注');
    expect(follow).toHaveBeenCalledWith('a', true);
    fireEvent.click(screen.getByText('互动消息'));
    await screen.findByText('好问题');
    fireEvent.click(screen.getByText('标为已读'));
    await waitFor(() => expect(read.mock.calls[0]?.[0]).toBe('m'));
  });

  it('发帖支持从公共目录搜索、添加和移除课程标签', async () => {
    vi.spyOn(boardsApi, 'tags').mockResolvedValue([{ id: 'a', name: '语音识别', code: '101' }]);
    const publish = vi.spyOn(boardsApi, 'publish').mockRejectedValue(new Error('测试停止提交'));
    mount(h(PostCreatePage), '/boards/new');
    fireEvent.click(await screen.findByText('语音识别 · 101'));
    fireEvent.click(screen.getByText('#语音识别 ×'));
    fireEvent.change(screen.getByPlaceholderText('搜索课程名或课程号'), { target: { value: '101' } });
    fireEvent.click(screen.getByText('语音识别 · 101'));
    fireEvent.change(screen.getByPlaceholderText(/我用一张图/), { target: { value: '问题' } });
    fireEvent.change(screen.getByPlaceholderText(/学到了什么/), { target: { value: '正文' } });
    fireEvent.click(screen.getByRole('button', { name: '发布分享' }));
    await waitFor(() => expect(publish).toHaveBeenCalledWith(expect.objectContaining({ courseIds: ['a'], zone: 'Casual' })));
  });

  it('浏览器后退恢复搜索框和结果，未提交草稿不覆盖历史关键词', async () => {
    vi.spyOn(coursesApi, 'list').mockResolvedValue([]);
    vi.spyOn(boardsApi, 'searchPosts').mockImplementation(async (_id, keyword, page) => ({ items: [{ ...post, title: `结果：${keyword}` }], total: 1, page, pageSize: 10 }));
    function WithBack() {
      const navigate = useNavigate();
      return h('div', null, h('button', { onClick: () => navigate(-1) }, '浏览器后退'), h(BoardPage));
    }
    mount(h(WithBack), '/boards/b1?search=事务');
    await screen.findByText('结果：事务');
    fireEvent.change(screen.getByLabelText('搜索当前分区帖子'), { target: { value: '索引' } });
    fireEvent.click(screen.getByRole('button', { name: '搜索' }));
    await screen.findByText('结果：索引');
    fireEvent.change(screen.getByLabelText('搜索当前分区帖子'), { target: { value: '未提交' } });
    fireEvent.click(screen.getByRole('button', { name: '浏览器后退' }));
    await screen.findByText('结果：事务');
    await waitFor(() => expect((screen.getByLabelText('搜索当前分区帖子') as HTMLInputElement).value).toBe('事务'));
  });
  it('搜索当前分区，翻页沿用关键词，切换分区重置页码', async () => {
    vi.spyOn(coursesApi, 'list').mockResolvedValue([]);
    const normal = vi.spyOn(boardsApi, 'posts').mockResolvedValue({ items: [post], total: 1, page: 1, pageSize: 10 });
    const search = vi.spyOn(boardsApi, 'searchPosts').mockImplementation(async (_id, _keyword, page) => ({ items: [{ ...post, id: `s${page}`, title: `搜索结果${page}` }], total: 11, page, pageSize: 10 }));
    mount(h(BoardPage));
    await screen.findByText(post.title);
    fireEvent.change(screen.getByLabelText('搜索当前分区帖子'), { target: { value: '事务' } });
    fireEvent.click(screen.getByRole('button', { name: '搜索' }));
    await screen.findByText('搜索结果1');
    expect(search).toHaveBeenCalledWith('b1', '事务', 1, 10, expect.any(AbortSignal), 'Casual');
    expect(HTMLElement.prototype.scrollIntoView).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: '下一页' }));
    await screen.findByText('搜索结果2');
    expect(screen.queryByText('搜索结果1')).toBeNull();
    expect(HTMLElement.prototype.scrollIntoView).toHaveBeenCalledTimes(1);
    const target = vi.mocked(HTMLElement.prototype.scrollIntoView).mock.contexts[0] as HTMLElement;
    expect(target.contains(screen.getByRole('tab', { name: '问题讨论' }))).toBe(true);
    expect(HTMLElement.prototype.scrollIntoView).toHaveBeenCalledWith({ behavior: 'instant', block: 'start' });
    expect(screen.getByRole('button', { name: '下一页' }).hasAttribute('disabled')).toBe(true);
    fireEvent.click(screen.getByRole('button', { name: '上一页' }));
    await screen.findByText('搜索结果1');
    expect(screen.getByRole('button', { name: '上一页' }).hasAttribute('disabled')).toBe(true);
    fireEvent.click(screen.getByRole('button', { name: '第 2 页' }));
    await screen.findByText('搜索结果2');
    expect(HTMLElement.prototype.scrollIntoView).toHaveBeenCalledTimes(2);
    expect(search).toHaveBeenCalledWith('b1', '事务', 2, 10, expect.any(AbortSignal), 'Casual');
    fireEvent.click(screen.getByRole('tab', { name: '问题讨论' }));
    await waitFor(() => expect(search).toHaveBeenCalledWith('b1', '事务', 1, 10, expect.any(AbortSignal), 'QnA'));
    fireEvent.click(screen.getByRole('button', { name: '清空搜索' }));
    await screen.findByText(post.title);
    expect(normal).toHaveBeenCalled();
  });
  it('点赞失败恢复原点赞数与状态，不重复发送请求', async () => {
    let reject!: (error: Error) => void;
    const like = vi.spyOn(boardsApi, 'likePost').mockImplementation(() => new Promise((_resolve, fail) => { reject = fail; }));
    const client = mount(h(LikeButton, { post }));
    fireEvent.click(screen.getByRole('button', { name: '点赞 · 2' }));
    await waitFor(() => expect(like).toHaveBeenCalledTimes(1));
    const pendingButton = screen.getByRole('button');
    expect(pendingButton.getAttribute('aria-busy')).toBe('true');
    expect(pendingButton.getAttribute('aria-disabled')).toBe('true');
    expect(pendingButton.querySelector('[aria-hidden]')).toBeNull();
    expect(client.getQueryData<{ post: PostResponse }>(['post', 'p1'])?.post.likeCount).toBe(3);
    fireEvent.click(screen.getByRole('button'));
    expect(like).toHaveBeenCalledTimes(1);
    reject(new Error('网络失败'));
    await screen.findByText('网络失败');
    expect(client.getQueryData<{ post: PostResponse }>(['post', 'p1'])?.post).toMatchObject({ likeCount: 2, likedByMe: false });
  });
  it('点赞后直接显示新状态，无需等待动画结束即可再次操作', async () => {
    vi.spyOn(coursesApi, 'list').mockResolvedValue([]);
    vi.spyOn(boardsApi, 'posts').mockResolvedValue({ items: [post], total: 1, page: 1, pageSize: 10 });
    const like = vi.spyOn(boardsApi, 'likePost').mockResolvedValue({ liked: true, likeCount: 3 });
    mount(h(BoardPage));
    const button = await screen.findByRole('button', { name: '点赞 · 2' });
    fireEvent.click(button);
    await waitFor(() => expect(button.getAttribute('aria-pressed')).toBe('true'));
    expect(button.textContent).toContain('已赞 · 3');
    expect(like).toHaveBeenCalledTimes(1);
    await waitFor(() => expect(button.getAttribute('aria-disabled')).toBe('false'));
  });
  it('删除成功后等待卡片淡出再移除帖子缓存，动画期间不重复删除', async () => {
    const remove = vi.spyOn(boardsApi, 'removePost').mockResolvedValue(undefined);
    let finish!: () => void;
    const animate = vi.fn(() => ({ finished: new Promise<void>((resolve) => { finish = resolve; }) }));
    vi.stubGlobal('matchMedia', () => ({ matches: false }));
    HTMLElement.prototype.animate = animate as unknown as typeof HTMLElement.prototype.animate;
    const cardRef = createRef<HTMLElement>();
    const client = mount(h('article', { ref: cardRef }, h(PostDeleteButton, { post, backTo: '/boards/b1', cardRef })), '/posts/p1');
    fireEvent.click(screen.getByRole('button', { name: '删除帖子' }));
    fireEvent.click(screen.getByRole('dialog').querySelector('button:last-child')!);
    await waitFor(() => expect(animate).toHaveBeenCalledWith([{ opacity: 1, transform: 'scale(1)' }, { opacity: 0, transform: 'scale(0.98)' }], { duration: 160, easing: 'ease-out', fill: 'forwards' }));
    expect(client.getQueryData(['post', 'p1'])).toBeDefined();
    expect(remove).toHaveBeenCalledTimes(1);
    finish();
    await waitFor(() => expect(client.getQueryData(['post', 'p1'])).toBeUndefined());
  });
  it('收藏失败时回滚状态，等待期间防止重复提交', async () => {
    let reject!: (error: Error) => void;
    const add = vi.spyOn(boardsApi, 'addFavorite').mockImplementation(() => new Promise((_resolve, fail) => { reject = fail; }));
    const client = mount(h(FavoriteButton, { post }));
    const button = screen.getByRole('button', { name: /^收藏 ·/ });
    fireEvent.click(button);
    await waitFor(() => expect(add).toHaveBeenCalledTimes(1));
    expect(client.getQueryData<{ post: PostResponse }>(['post', 'p1'])?.post.favoritedByMe).toBe(true);
    expect(client.getQueryData<{ post: PostResponse }>(['post', 'p1'])?.post.favoriteCount).toBe(1);
    fireEvent.click(button);
    expect(add).toHaveBeenCalledTimes(1);
    reject(new Error('收藏失败'));
    await screen.findByText('收藏失败');
    expect(client.getQueryData<{ post: PostResponse }>(['post', 'p1'])?.post.favoriteCount).toBe(0);
    expect(client.getQueryData<{ post: PostResponse }>(['post', 'p1'])?.post.favoritedByMe).toBe(false);
  });
  it('已收藏可取消，收藏操作不会改变点赞状态', async () => {
    const remove = vi.spyOn(boardsApi, 'removeFavorite').mockResolvedValue({ favorited: false, favoriteCount: 0 });
    const client = mount(h(FavoriteButton, { post: { ...post, favoritedByMe: true } }));
    client.setQueryData(['post', 'p1'], { post: { ...post, favoritedByMe: true, likedByMe: true }, comments: [] });
    fireEvent.click(screen.getByRole('button', { name: /^已收藏 ·/ }));
    await waitFor(() => expect(remove).toHaveBeenCalledWith('p1'));
    await waitFor(() => expect(client.getQueryData<{ post: PostResponse }>(['post', 'p1'])?.post.favoritedByMe).toBe(false));
    expect(client.getQueryData<{ post: PostResponse }>(['post', 'p1'])?.post.likedByMe).toBe(true);
  });
  it('我的收藏分页，取消末页最后一条后返回有效页码', async () => {
    let removed = false;
    const list = vi.spyOn(boardsApi, 'favorites').mockImplementation(async (page) => ({
      items: page === 2 && removed ? [] : [{ ...post, id: page === 2 ? 'p2' : 'p1', title: `收藏页${page}`, favoritedByMe: true }],
      total: removed ? 10 : 11, page, pageSize: 10,
    }));
    vi.spyOn(boardsApi, 'removeFavorite').mockImplementation(async () => { removed = true; return { favorited: false, favoriteCount: 0 }; });
    mount(h(FavoritesPage));
    await screen.findByText('收藏页1');
    fireEvent.click(screen.getByRole('button', { name: '下一页' }));
    await screen.findByText('收藏页2');
    expect(screen.queryByText('收藏页1')).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: /^已收藏 ·/ }));
    await screen.findByText('收藏页1');
    expect(list).toHaveBeenCalledWith(1, expect.any(AbortSignal));
    await waitFor(() => expect(screen.getByRole('button', { name: '下一页' }).hasAttribute('disabled')).toBe(true));
  });
  it('他人的帖子和评论不显示删除按钮，即使昵称相同', () => {
    mount(h('div', null, h(PostDeleteButton, { post: { ...post, authorId: 'u2' }, backTo: '/boards/b1' }), h(CommentActions, { comment: { ...comment, authorId: 'u2' }, post, onNotice: vi.fn() })));
    expect(screen.queryByRole('button', { name: '删除帖子' })).toBeNull();
    expect(screen.queryByRole('button', { name: '删除评论' })).toBeNull();
  });
  it('取消删除不发请求，确认删除评论后更新列表与回复数', async () => {
    const remove = vi.spyOn(boardsApi, 'deleteComment').mockResolvedValue(undefined);
    const client = mount(h(CommentActions, { comment, post, onNotice: vi.fn() }));
    fireEvent.click(screen.getByRole('button', { name: '删除评论' }));
    fireEvent.click(screen.getByRole('button', { name: '取消' }));
    expect(remove).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: '删除评论' }));
    fireEvent.click(screen.getByRole('dialog').querySelector('button:last-child')!);
    await waitFor(() => expect(remove).toHaveBeenCalledWith('c1'));
    await waitFor(() => expect(client.getQueryData<{ comments: unknown[] }>(['post', 'p1'])?.comments).toEqual([{ ...comment, isDeleted: true, content: '该评论已删除' }]));
    expect(client.getQueryData<{ post: PostResponse }>(['post', 'p1'])?.post.replyCount).toBe(post.replyCount);
  });
  it('展开楼中楼、回复子评论，并在删除根评论后保留回复', async () => {
    const replies = Array.from({ length: 4 }, (_, index) => ({
      ...comment, id: `r${index}`, parentCommentId: 'c1',
      authorNickname: '小林', authorId: 'u2', content: `子评论 ${index}`,
    }));
    let comments = [comment, ...replies];
    vi.spyOn(boardsApi, 'post').mockImplementation(async () => ({ post, comments }));
    const send = vi.spyOn(boardsApi, 'comment').mockImplementation(async () => {
      const added = { ...comment, id: 'new', parentCommentId: 'c1', replyToCommentId: 'r3',
        replyToNickname: '小林', content: '补充说明' };
      comments = [...comments, added];
      return added;
    });
    vi.spyOn(boardsApi, 'deleteComment').mockImplementation(async () => {
      comments = [{ ...comment, isDeleted: true }, ...comments.slice(1)];
    });
    mount(h(PostDetailPage), '/posts/p1');
    expect(screen.queryByText('子评论 3')).toBeNull();
    fireEvent.click(await screen.findByRole('button', { name: /展开更多/ }));
    const child = screen.getByText('子评论 3').closest('article')!;
    fireEvent.click(within(child).getByRole('button', { name: '回复' }));
    fireEvent.click(screen.getByRole('button', { name: '发送回复' }));
    expect(screen.getByText('请先填写评论内容')).toBeTruthy();
    const input = screen.getByLabelText(/回复 @小林/);
    fireEvent.change(input, { target: { value: '字'.repeat(2001) } });
    fireEvent.click(screen.getByRole('button', { name: '发送回复' }));
    expect(screen.getByText('评论最多 2000 个字符')).toBeTruthy();
    fireEvent.change(input, { target: { value: '补充说明' } });
    fireEvent.click(screen.getByRole('button', { name: '发送回复' }));
    const added = (await screen.findByText('补充说明', { selector: 'p' })).closest('article')!;
    expect(send).toHaveBeenCalledWith('p1', '补充说明', 'r3');
    expect(added.parentElement).toBe(child.parentElement);
    expect(within(added).getByText('回复 @小林')).toBeTruthy();

    fireEvent.click(within(screen.getByText('回复', { selector: 'p' }).closest('article')!)
      .getByRole('button', { name: '删除评论' }));
    fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: '删除评论' }));
    expect(await screen.findByText('该评论已删除')).toBeTruthy();
    expect(screen.getByText('补充说明')).toBeTruthy();
    expect(screen.getByText('6 条回复')).toBeTruthy();
  });
  it('帖子详情仅显示同学的回复和账号昵称，隐藏历史 AI 回答和引导', async () => {
    vi.spyOn(boardsApi, 'post').mockResolvedValue({
      post: { ...post, replyCount: 3 },
      comments: [
        { ...comment, authorId: 'u2', authorNickname: '小林' },
        { ...comment, id: 'ai', authorId: null, content: '旧模型回答', isAIAnswer: true },
        { ...comment, id: 'hint', authorId: null, content: '旧系统引导', isGenieGuidance: true },
      ],
    });
    mount(h(PostDetailPage), '/posts/p1');
    expect(await screen.findByText('小林')).toBeTruthy();
    expect(screen.getByText('1 条回复')).toBeTruthy();
    expect(screen.getByText('举报评论')).toBeTruthy();
    expect(screen.queryByText(/旧模型回答|旧系统引导|AI 回复|点踩/)).toBeNull();
  });
  it('模型偏好只保存 Genie 的模型来源', async () => {
    vi.spyOn(aiPreferenceApi, 'get').mockResolvedValue({
      AgentEnabled: false, AiReplyDefaultEnabled: true, AiReplyDelayMinutes: 30,
      AiProvider: 'School', HasCustomCredential: false, AiModel: null, AiBaseUrl: null,
      DailyQuota: { Used: 1, Limit: 50, Date: '2026-12-21' },
    });
    const save = vi.spyOn(aiPreferenceApi, 'save').mockResolvedValue(undefined);
    mount(h(AiReplySettingsPage));
    fireEvent.click(await screen.findByText('保存设置'));
    await waitFor(() => expect(save).toHaveBeenCalledWith({ AiProvider: 'School' }));
    expect(screen.queryByText(/允许 AI 回复|默认等待时间/)).toBeNull();
  });
  it('问题讨论入口预选提问分区', async () => {
    vi.spyOn(boardsApi, 'tags').mockResolvedValue([]);
    mount(h(PostCreatePage), '/boards/new?zone=QnA');
    expect((screen.getByRole('combobox') as HTMLSelectElement).value).toBe('QnA');
    expect(screen.getByRole('button', { name: '发布问题' })).toBeTruthy();
  });
});
describe('免打扰设置', () => {
  it('从接口加载并保存跨午夜时段，保留分钟', async () => {
    vi.spyOn(remindersApi, 'getSettings').mockResolvedValue(settings);
    const save = vi.spyOn(remindersApi, 'updateSettings').mockImplementation(async (payload) => payload);
    mount(h(SettingsTab));
    const start = await screen.findByLabelText('开始时间');
    fireEvent.change(start, { target: { value: '22:45' } });
    fireEvent.click(screen.getByRole('button', { name: '保存设置' }));
    await screen.findByText('提醒设置已保存');
    expect(save).toHaveBeenCalledWith({ ...settings, quietHoursStartHour: 22, quietHoursStartMinute: 45 });
  });
  it('拒绝相同时段，保存失败恢复已保存值', async () => {
    vi.spyOn(remindersApi, 'getSettings').mockResolvedValue(settings);
    const save = vi.spyOn(remindersApi, 'updateSettings').mockRejectedValue(new Error('保存失败'));
    mount(h(SettingsTab));
    const start = await screen.findByLabelText('开始时间');
    fireEvent.change(start, { target: { value: '07:30' } });
    fireEvent.click(screen.getByRole('button', { name: '保存设置' }));
    await screen.findByText('免打扰开始与结束时间不能相同');
    expect(save).not.toHaveBeenCalled();
    fireEvent.change(start, { target: { value: '22:45' } });
    fireEvent.click(screen.getByRole('button', { name: '保存设置' }));
    await screen.findByText('保存失败');
    expect((start as HTMLInputElement).value).toBe('23:15');
  });
});
