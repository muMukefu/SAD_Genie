import { semesterLabel } from '../../shared/lib/weeks';
import { useEffect, useLayoutEffect, useRef, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Link, useLocation, useParams, useSearchParams } from 'react-router-dom';
import { boardsApi } from '../../api/boards';
import { coursesApi } from '../../api/courses';
import { ApiError } from '../../api/client';
import type { PostZone } from '../../api/types';
import { Button, buttonClass } from '../../shared/components/Button';
import { PageHeader } from '../../shared/components/PageHeader';
import { EmptyState, ErrorState, LoadingState } from '../../shared/components/States';
import { ZoneBadge } from '../../shared/components/Badges';
import { formatDateTime } from '../../shared/lib/datetime';
import { TextInput } from '../../shared/components/FormField';
import { LikeButton } from './LikeButton';
import { FavoriteButton } from './FavoriteButton';
import { ZONE_LABELS } from '../../shared/lib/labels';
import styles from './boards.module.css';

export function BoardPage() {
  const { boardId = '' } = useParams();
  const location = useLocation();
  const notice = (location.state as { notice?: string } | null)?.notice;
  const [searchParams, setSearchParams] = useSearchParams();
  const keyword = searchParams.get('search')?.trim() ?? '';
  const [draft, setDraft] = useState(keyword);
  useEffect(() => {
    setDraft(keyword);
  }, [keyword, boardId]);
  const requestedPage = Number(searchParams.get('page') ?? 1);
  const page = Number.isSafeInteger(requestedPage) && requestedPage > 0 ? Math.min(requestedPage, 10000) : 1;
  const zoneControls = useRef<HTMLDivElement>(null);
  const scrollTarget = useRef<string | null>(null);
  const zone: PostZone = searchParams.get('zone') === 'Casual' ? 'Casual' : 'QnA';

  const courses = useQuery({ queryKey: ['courses'], queryFn: ({ signal }) => coursesApi.list(signal) });
  const course = courses.data?.find((item) => item.boardId === boardId);

  const posts = useQuery({
    queryKey: ['boardPosts', boardId, zone, keyword, page],
    queryFn: ({ signal }) => keyword
      ? boardsApi.searchPosts(boardId, keyword, page, 10, signal, zone)
      : boardsApi.posts(boardId, zone, page, 10, signal),
    enabled: Boolean(boardId),
  });
  const items = posts.data?.items ?? [];
  const total = posts.data?.total ?? 0;
  const pageCount = Math.max(1, Math.ceil(total / 10));
  const pageNumbers = Array.from(new Set([
    1,
    ...Array.from({ length: 5 }, (_, index) => page - 2 + index).filter((value) => value >= 1 && value <= pageCount),
    pageCount,
  ])).sort((left, right) => left - right);

  // Deleting the last post on a page may reduce the page count.
  useEffect(() => {
    if (!posts.data || page <= pageCount) return;
    setSearchParams((prev) => {
      const next = new URLSearchParams(prev);
      if (pageCount === 1) next.delete('page');
      else next.set('page', String(pageCount));
      return next;
    }, { replace: true });
  }, [posts.data, page, pageCount, setSearchParams]);

  useLayoutEffect(() => {
    const key = JSON.stringify([boardId, zone, keyword, page]);
    if (!posts.isSuccess || scrollTarget.current !== key) return;
    zoneControls.current?.scrollIntoView({ behavior: 'instant', block: 'start' });
    scrollTarget.current = null;
  }, [boardId, zone, keyword, page, posts.isSuccess, posts.data]);

  function goToPage(nextPage: number, scrollToZone = false) {
    if (nextPage === page) {
      if (scrollToZone) zoneControls.current?.scrollIntoView({ behavior: 'instant', block: 'start' });
      return;
    }
    scrollTarget.current = scrollToZone ? JSON.stringify([boardId, zone, keyword, nextPage]) : null;
    setSearchParams((prev) => {
      const next = new URLSearchParams(prev);
      if (nextPage === 1) next.delete('page');
      else next.set('page', String(nextPage));
      return next;
    });
  }
  const forbidden = posts.error instanceof ApiError && posts.error.status === 401;

  function switchZone(next: PostZone) {
    setSearchParams((prev) => {
      const nextParams = new URLSearchParams(prev);
      nextParams.set('zone', next);
      nextParams.delete('page');
      return nextParams;
    });
  }

  return (
    <div className="page">
      <PageHeader
        title={course ? `${course.name} · 历史讨论` : '历史讨论'}
        subtitle={course ? `${course.academicYear} · ${semesterLabel(course.semester)}` : '帖子按最新发布排序'}
        backTo="/boards"
        backLabel="校园论坛"
        actions={
          <Link className={buttonClass('primary', 'sm')} to={`/boards/new?zone=${zone}${course ? `&courseId=${course.id}` : ""}`}>
            公开发帖
          </Link>
        }
      />

      {notice ? <p role="status">{notice}</p> : null}
      <form className="card stack" role="search" onSubmit={(event) => {
        event.preventDefault();
        setSearchParams((prev) => {
          const next = new URLSearchParams(prev);
          next.delete('page');
          if (draft.trim()) next.set('search', draft.trim());
          else next.delete('search');
          return next;
        });
      }}>
        <label htmlFor="post-search">搜索当前分区帖子</label>
        <div className="row">
          <TextInput id="post-search" type="search" value={draft} placeholder="输入标题或正文关键词"
            onChange={(event) => {
              setDraft(event.target.value);
              if (!event.target.value.trim()) setSearchParams((prev) => {
                const next = new URLSearchParams(prev); next.delete('search'); next.delete('page'); return next;
              });
            }} />
          <Button type="submit" size="sm">搜索</Button>
          {keyword ? <Button size="sm" variant="secondary" onClick={() => {
            setDraft(''); setSearchParams((prev) => {
              const next = new URLSearchParams(prev); next.delete('search'); next.delete('page'); return next;
            });
          }}>清空搜索</Button> : null}
        </div>
        {keyword ? <p className="small muted">“{keyword}”在{ZONE_LABELS[zone]}中的搜索结果。</p> : null}
      </form>
      <div ref={zoneControls} className={`row-between ${styles.zoneControls}`}>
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
          description={keyword ? '换个关键词，或清空搜索查看帖子。' : '新帖在校园论坛公开发布。'}
          action={
            <Link className={buttonClass('primary', 'sm')} to={`/boards/new?zone=${zone}${course ? `&courseId=${course.id}` : ""}`}>
              去论坛发帖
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
                <LikeButton post={post} /><FavoriteButton post={post} />
              </div>
            </article>
          ))}
        </div>
      ) : null}
      {posts.isSuccess && total > 0 ? (
        <nav className="stack" aria-label="帖子分页">
          <p className="small muted" role="status">第 {page} / {pageCount} 页 · 共 {total} 条 · 每页 10 条</p>
          <div className="row">
            <Button size="sm" variant="secondary" disabled={page <= 1} onClick={() => goToPage(page - 1)}>上一页</Button>
            {pageNumbers.map((number, index) => (
              <span key={number} className="row">
                {index > 0 && number - pageNumbers[index - 1] > 1 ? <span aria-hidden="true">…</span> : null}
                <Button size="sm" variant={number === page ? 'primary' : 'secondary'}
                  aria-label={`第 ${number} 页`} aria-current={number === page ? 'page' : undefined}
                  onClick={() => goToPage(number, true)}>{number}</Button>
              </span>
            ))}
            <Button size="sm" variant="secondary" disabled={page >= pageCount} onClick={() => goToPage(page + 1, true)}>下一页</Button>
          </div>
        </nav>
      ) : null}
    </div>
  );
}
