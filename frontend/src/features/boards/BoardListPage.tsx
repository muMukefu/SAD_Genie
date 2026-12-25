import { useEffect } from 'react';
import { CommunityActivity } from './CommunityActivity';
import { CommunitySearchResults } from './CommunitySearchResults';
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query';
import { Link, useLocation, useSearchParams } from 'react-router-dom';
import { boardsApi } from '../../api/boards';
import type { PostZone } from '../../api/types';
import { ZONE_LABELS } from '../../shared/lib/labels';
import { ZoneBadge } from '../../shared/components/Badges';
import { Button, buttonClass } from '../../shared/components/Button';
import { Select, TextInput } from '../../shared/components/FormField';
import { PageHeader } from '../../shared/components/PageHeader';
import { EmptyState, ErrorState, InlineError, LoadingState } from '../../shared/components/States';
import { formatDateTime } from '../../shared/lib/datetime';
import { FavoriteButton } from './FavoriteButton';
import { LikeButton } from './LikeButton';
import styles from './boards.module.css';

const descriptions = {
  recommended: '综合选课、关注、发布时间和互动推荐',
  latest: '置顶后按发布时间排序',
  hot: '近 7 天发布的帖子，按互动热度和新鲜度排名',
  featured: '管理员精选的公开讨论',
  mine: '打开帖子可查看回复或删除自己的帖子',
};

export function BoardListPage() {
  const [params, setParams] = useSearchParams();
  const location = useLocation();
  const from = location.pathname + location.search;
  const search = params.get('search')?.trim() || undefined;
  const courseId = params.get('courseId') || undefined;
  const rawZone = params.get('zone');
  const raw = params.get('sort');
  const sort = raw === 'latest' || raw === 'hot' || raw === 'featured' || raw === 'mine' ? raw : 'recommended';
  // 首页优先展示心得，搜索、按课程浏览和个人记录默认覆盖两个分区。
  const zone: PostZone | undefined = rawZone === 'QnA' || rawZone === 'Casual' ? rawZone
    : !rawZone && !search && !courseId && sort === 'recommended' ? 'Casual' : undefined;
  const view = params.get('view');
  const activity = view === 'comments' || view === 'messages' ? view : null;
  const client = useQueryClient();
  const community = useQuery({
    queryKey: ['community', 'summary'],
    queryFn: ({ signal }) => boardsApi.community(signal),
    refetchInterval: 60000,
  });
  const follow = useMutation({
    mutationFn: ({ id, active }: { id: string; active: boolean }) => boardsApi.follow(id, active),
    onSuccess: () => Promise.all(['community', 'boardPosts'].map(key => client.invalidateQueries({ queryKey: [key] }))),
  });
  const unread = community.data?.unread ?? 0;
  const followed = community.data?.followed ?? [];
  const page = Math.max(1, Math.min(10000, parseInt(params.get('page') ?? '1', 10) || 1));
  const filters = { sort, courseId, zone, page };
  const feed = useQuery({
    enabled: !activity && !search,
    queryKey: ['boardPosts', null, filters],
    queryFn: ({ signal }) => boardsApi.feed(filters, signal),
  });
  const tags = useQuery({ queryKey: ['courseTags'], queryFn: ({ signal }) => boardsApi.tags(signal) });
  const pages = Math.max(1, Math.ceil((feed.data?.total ?? 0) / 10));
  useEffect(() => {
    if (!activity && !search && feed.data && page > pages) {
      const next = new URLSearchParams(params);
      next.set('page', String(pages));
      setParams(next, { replace: true });
    }
  }, [activity, search, feed.data, page, pages, params, setParams]);
  const course = tags.data?.find(t => t.id === courseId);

  function change(key: string, value?: string) {
    const next = new URLSearchParams(params);
    next.delete('page');
    if (value) next.set(key, value);
    else next.delete(key);
    setParams(next);
  }

  const draft = new URLSearchParams();
  if (courseId) draft.set('courseId', courseId);
  if (zone) draft.set('zone', zone);
  const publishLabel = zone === 'QnA' ? '提出问题' : '写学习分享';
  const publish = '/boards/new' + (draft.size ? '?' + draft : '');
  return <div className="page">
    <PageHeader title="学习交流区" subtitle="记录课程心得、实验经验和复习方法，也可以和同学讨论学习中的疑问。"
      actions={<>
        <Link className={buttonClass('secondary', 'sm')} to="/me/favorites">我的收藏</Link>
        <Link className={buttonClass('primary', 'sm')} state={{ from }} to={publish}>＋ {publishLabel}</Link>
      </>} />
    <nav className={styles.channels} aria-label="学习交流区频道">
      {([['', '学习广场'], ['hot', '热门榜'], ['featured', '精华'], ['mine', '我的帖子'],
        ['comments', '我的评论'], ['messages', '互动消息']] as const).map(([key, label]) => {
        const personal = key === 'messages' || key === 'comments';
        const selected = activity ?? (sort === 'recommended' || sort === 'latest' ? '' : sort);
        return <button key={key} type="button" aria-pressed={selected === key}
          onClick={() => setParams(personal ? { view: key } : key ? { sort: key } : {})}>
          {label}{key === 'messages' && unread > 0 && <strong>{unread}</strong>}</button>;
      })}
    </nav>
    {community.isError && <ErrorState error={community.error} onRetry={() => void community.refetch()} />}
    {activity ? <CommunityActivity key={activity} view={activity} page={page} unread={unread}
      onPage={n => change('page', String(n))} /> : <>
    <section className={`card stack ${styles.filters}`} aria-label="筛选帖子">
      <form className={styles.searchRow} role="search" onSubmit={event => {
        event.preventDefault();
        const submitted = String(new FormData(event.currentTarget).get('search') ?? '').trim();
        if (submitted && submitted === search) {
          void client.refetchQueries({ queryKey: ['boardPosts', 'search'], type: 'active' });
        } else {
          change('search', submitted);
        }
      }}>
        <TextInput key={search ?? ''} name="search" type="search" aria-label="搜索学习交流区" defaultValue={search}
          placeholder="搜索标题、正文、课程名或课程号" maxLength={50} />
        <Button type="submit" variant="secondary">搜索</Button>
      </form>
      <div className={styles.toolbar}>
        <div className="row" role="group" aria-label="帖子类型">
          {([['Casual', ZONE_LABELS.Casual], ['QnA', ZONE_LABELS.QnA], ['all', '全部']] as const).map(([key, label]) =>
            <Button key={key} size="sm" aria-pressed={(zone ?? 'all') === key}
              variant={(zone ?? 'all') === key ? 'primary' : 'ghost'} onClick={() => change('zone', key)}>{label}</Button>)}
        </div>
        <div className={styles.dropdowns}>
          <Select aria-label="筛选课程标签" value={courseId ?? ''} onChange={e => change('courseId', e.target.value)}>
            <option value="">全部课程标签</option>
            {tags.data?.map(t => <option key={t.id} value={t.id}>{t.name} · {t.code}</option>)}
          </Select>
          {!search && <Select aria-label="排序" value={sort} onChange={e => change('sort', e.target.value)}>
            <option value="recommended">推荐</option><option value="latest">最新</option>
            <option value="hot">热门</option><option value="featured">精华帖</option><option value="mine">我发布的</option>
          </Select>}
        </div>
      </div>
      {courseId && community.data && tags.data?.some(t => t.id === courseId) && <div className="row">
        <Button size="sm" variant="secondary" disabled={follow.isPending}
          onClick={() => follow.mutate({ id: courseId, active: !followed.includes(courseId) })}>
          {followed.includes(courseId) ? '取消关注' : '关注此标签'}</Button>
        <span className="small muted">关注会影响推荐，不会加入课表</span>
      </div>}
      {follow.isError && <InlineError error={follow.error} />}
      {!!community.data?.hot.length && tags.data && <div className="row">
        <span className="small muted">热门标签 · 近 7 天</span>
        {community.data.hot.map(({ id, count }) => {
          const tag = tags.data.find(t => t.id === id);
          return tag && <button key={id} className={styles.tag} title={tag.code} type="button"
            onClick={() => change('courseId', id)}>#{tag.name} · {count} 篇</button>;
        })}
      </div>}
      {!!followed.length && tags.data && <div className={styles.tagPicker}>
        <span className="small muted">我的关注</span>
        {tags.data.filter(t => followed.includes(t.id)).map(t =>
          <button key={t.id} className={styles.tagOption} type="button" title={t.code}
            onClick={() => change('courseId', t.id)}>#{t.name}</button>)}
      </div>}
      {tags.isError && <ErrorState error={tags.error} onRetry={() => void tags.refetch()} />}
    </section>
    <div className="row-between">
      <span className="small muted" role="status">
        {search ? '全站搜索 · “' + search + '”' : descriptions[sort] + (feed.data ? ' · 共 ' + feed.data.total + ' 篇' : '')}
      </span>
      {(zone || courseId || search) && <Button size="sm" variant="ghost" onClick={() => setParams({ sort, zone: 'all' })}>清除筛选</Button>}
    </div>
    {search ? (courseId && !course
      ? (tags.isPending ? <LoadingState label="正在加载课程…" /> : !tags.isError && <EmptyState title="课程标签已失效，请清除筛选" />)
      : <CommunitySearchResults q={search} zone={zone} courseTag={course?.code || course?.name} from={from} />) : <>
    {feed.isPending && <LoadingState label="正在加载帖子…" />}
    {feed.isError && <ErrorState error={feed.error} onRetry={() => void feed.refetch()} />}
    {feed.data?.total === 0 && <EmptyState title={search || courseId ? '没有符合条件的帖子' : zone ? '还没有' + ZONE_LABELS[zone] : '还没有公开帖子'}
      description={zone === 'QnA' ? '说说你在哪里遇到了困难，邀请同学一起讨论。' : '分享一次实验的收获，或记录你学懂一个知识点的过程。'}
      action={<Link className={buttonClass('secondary', 'sm')} state={{ from }} to={publish}>{publishLabel}</Link>} />}
    {feed.data?.items.map((post, index) => <article key={post.id} className={styles.postCard}>
      <div className="row-between">
        <span className={styles.postMeta}>{post.authorNickname} · {formatDateTime(post.createdAt)}</span>
        <div className="row">
          {sort === 'hot' && <strong className={styles.rank}>第 {(page - 1) * 10 + index + 1} 名</strong>}
          {post.isPinned && <strong className={styles.rank}>置顶</strong>}
          {post.isFeatured && <strong className={styles.rank}>精华</strong>}
          <ZoneBadge zone={post.zone} />
        </div>
      </div>
      <Link className={styles.postTitle} to={`/posts/${post.id}`} state={{ from }}>{post.title}</Link>
      <p className={styles.preview}>{post.content}</p>
      {!!post.tags?.length && <div className="row">{post.tags.map(t =>
        <button type="button" key={t.id} className={styles.tag} onClick={() => change('courseId', t.id)}>#{t.name}</button>)}</div>}
      <div className={styles.toolbar}>
        <Link to={`/posts/${post.id}`} state={{ from }}>{post.replyCount} 条回复</Link>
        <div className="row"><LikeButton post={post} /><FavoriteButton post={post} /></div>
      </div>
    </article>)}
    {pages > 1 && <nav aria-label="帖子分页" className="row">
      <Button variant="secondary" size="sm" disabled={page <= 1} onClick={() => change('page', String(page - 1))}>上一页</Button>
      <span>第 {page} / {pages} 页</span>
      <Button variant="secondary" size="sm" disabled={page >= pages} onClick={() => change('page', String(page + 1))}>下一页</Button>
    </nav>}
    </>}
    </>}
  </div>;
}
