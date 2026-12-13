import { useMemo, useState } from 'react';
import { useInfiniteQuery, useQuery } from '@tanstack/react-query';
import { Link, useLocation, useParams, useSearchParams } from 'react-router-dom';
import { boardsApi } from '../../api/boards';
import { coursesApi } from '../../api/courses';
import { ApiError } from '../../api/client';
import type { PostResponse, PostZone } from '../../api/types';
import { Button, buttonClass } from '../../shared/components/Button';
import { PageHeader } from '../../shared/components/PageHeader';
import { EmptyState, ErrorState, LoadingState } from '../../shared/components/States';
import { ZoneBadge } from '../../shared/components/Badges';
import { formatDateTime } from '../../shared/lib/datetime';
import { TextInput } from '../../shared/components/FormField';
import { LikeButton } from './LikeButton';
import { ZONE_LABELS } from '../../shared/lib/labels';
import styles from './boards.module.css';

export function BoardPage() {
  const { boardId = '' } = useParams();
  const location = useLocation();
  const notice = (location.state as { notice?: string } | null)?.notice;
  const [searchParams, setSearchParams] = useSearchParams();
  const keyword = searchParams.get('search')?.trim() ?? '';
  const [draft, setDraft] = useState(keyword);
  const zone: PostZone = searchParams.get('zone') === 'Casual' ? 'Casual' : 'QnA';

  const courses = useQuery({ queryKey: ['courses'], queryFn: ({ signal }) => coursesApi.list(signal) });
  const course = courses.data?.find((item) => item.boardId === boardId);

  const posts = useInfiniteQuery({
    queryKey: ['boardPosts', boardId, zone, keyword],
    queryFn: ({ pageParam, signal }) => keyword
      ? boardsApi.searchPosts(boardId, keyword, pageParam, 20, signal)
      : boardsApi.posts(boardId, zone, pageParam, 20, signal),
    initialPageParam: 1,
    getNextPageParam: (lastPage) =>
      lastPage.page * lastPage.pageSize < lastPage.total ? lastPage.page + 1 : undefined,
    enabled: Boolean(boardId),
  });

  // 追加分页时按帖子 ID 去重。
  const items = useMemo(() => {
    const seen = new Set<string>();
    const list: PostResponse[] = [];
    for (const page of posts.data?.pages ?? []) {
      for (const post of page.items) {
        if (seen.has(post.id)) continue;
        seen.add(post.id);
        list.push(post);
      }
    }
    return list;
  }, [posts.data]);

  const total = posts.data?.pages[0]?.total ?? 0;
  const forbidden = posts.error instanceof ApiError && posts.error.status === 401;

  function switchZone(next: PostZone) {
    setSearchParams((prev) => {
      const nextParams = new URLSearchParams(prev);
      nextParams.set('zone', next);
      return nextParams;
    });
  }

  return (
    <div className="page">
      <PageHeader
        title={course ? `${course.name} · 板块` : '课程板块'}
        subtitle={course ? `${course.academicYear} · ${course.semester}` : '帖子按最新发布排序'}
        backTo="/boards"
        backLabel="全部课程板块"
        actions={
          <Link className={buttonClass('primary', 'sm')} to={`/boards/${boardId}/new?zone=${zone}`}>
            发帖
          </Link>
        }
      />

      {notice ? <p role="status">{notice}</p> : null}
      <form className="card stack" role="search" onSubmit={(event) => {
        event.preventDefault();
        setSearchParams((prev) => {
          const next = new URLSearchParams(prev);
          if (draft.trim()) next.set('search', draft.trim());
          else next.delete('search');
          return next;
        });
      }}>
        <label htmlFor="post-search">搜索本课程帖子（问答与闲聊）</label>
        <div className="row">
          <TextInput id="post-search" type="search" value={draft} placeholder="输入标题或正文关键词"
            onChange={(event) => {
              setDraft(event.target.value);
              if (!event.target.value.trim()) setSearchParams((prev) => {
                const next = new URLSearchParams(prev); next.delete('search'); return next;
              });
            }} />
          <Button type="submit" size="sm">搜索</Button>
          {keyword ? <Button size="sm" variant="secondary" onClick={() => {
            setDraft(''); setSearchParams((prev) => {
              const next = new URLSearchParams(prev); next.delete('search'); return next;
            });
          }}>清空搜索</Button> : null}
        </div>
        {keyword ? <p className="small muted">“{keyword}”的搜索结果，包含问答与闲聊两个分区。</p> : null}
      </form>
      <div className="row-between">
        <div className="row" role="tablist" aria-label="板块分区">
          {(['QnA', 'Casual'] as PostZone[]).map((item) => (
            <button
              key={item}
              type="button"
              role="tab"
              aria-selected={zone === item}
              className={buttonClass(zone === item ? 'primary' : 'secondary', 'sm')}
              onClick={() => switchZone(item)}
            >
              {ZONE_LABELS[item]}
            </button>
          ))}
        </div>
        <span className="small muted">共 {total} 帖</span>
      </div>
      <p className={styles.zoneNote}>
        {keyword ? '搜索结果按最新发布排序。' : zone === 'QnA'
          ? '学习问答：这里的帖子会作为 Genie 概念问答的检索语料。'
          : '闲聊分享：课程相关的日常交流，不影响 Genie 检索。'}
      </p>

      {posts.isPending ? <LoadingState label="正在加载帖子…" /> : null}
      {posts.isError ? (
        <>
          <ErrorState error={posts.error} onRetry={() => void posts.refetch()} />
          {forbidden ? (
            <div className="card row-between">
              <span className="small">请先在课程列表加入该课程，再加入后重新进入板块。</span>
              <Link className={buttonClass('secondary', 'sm')} to="/courses">
                去课程列表
              </Link>
            </div>
          ) : null}
        </>
      ) : null}

      {posts.isSuccess && items.length === 0 ? (
        <EmptyState
          title={keyword ? '没有找到相关帖子' : `${ZONE_LABELS[zone]}还没有帖子`}
          description={keyword ? '换个关键词，或清空搜索查看帖子。' : '发一篇帖子，让同学和 Genie 都能看到。'}
          action={
            <Link className={buttonClass('primary', 'sm')} to={`/boards/${boardId}/new?zone=${zone}`}>
              发第一篇
            </Link>
          }
        />
      ) : null}

      {items.length > 0 ? (
        <div className="stack">
          {items.map((post) => (
            <article key={post.id} className={styles.postCard}>
              <div className="row-between">
                <Link className={styles.postTitle} to={`/posts/${post.id}`}>
                  {post.title}
                </Link>
                <ZoneBadge zone={post.zone} />
              </div>
              <div className={styles.postMeta}>
                <span>{post.authorNickname}</span>
                <span>{formatDateTime(post.createdAt)}</span>
                {post.teachingWeek ? <span>第 {post.teachingWeek} 教学周</span> : null}
                <span>{post.replyCount} 条回复</span>
                <LikeButton post={post} />
              </div>
            </article>
          ))}
          {posts.hasNextPage ? (
            <div className={styles.loadMore}>
              <Button
                variant="secondary"
                size="sm"
                loading={posts.isFetchingNextPage}
                onClick={() => void posts.fetchNextPage()}
              >
                加载更多
              </Button>
            </div>
          ) : null}
        </div>
      ) : null}
    </div>
  );
}
