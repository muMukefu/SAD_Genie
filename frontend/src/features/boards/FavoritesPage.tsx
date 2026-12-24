import { useEffect } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Link, useSearchParams } from 'react-router-dom';
import { boardsApi } from '../../api/boards';
import { Button } from '../../shared/components/Button';
import { PageHeader } from '../../shared/components/PageHeader';
import { EmptyState, ErrorState, LoadingState } from '../../shared/components/States';
import { ZoneBadge } from '../../shared/components/Badges';
import { FavoriteButton } from './FavoriteButton';
import { LikeButton } from './LikeButton';
import styles from './boards.module.css';

export function FavoritesPage() {
  const [params, setParams] = useSearchParams();
  const value = Number(params.get('page') ?? 1);
  const page = Number.isSafeInteger(value) && value > 0 ? Math.min(value, 10000) : 1;
  const query = useQuery({ queryKey: ['favoritePosts', page], queryFn: ({ signal }) => boardsApi.favorites(page, signal) });
  const pageCount = Math.max(1, Math.ceil((query.data?.total ?? 0) / 10));
  useEffect(() => {
    if (query.data && page > pageCount) setParams({ page: String(pageCount) }, { replace: true });
  }, [query.data, page, pageCount, setParams]);
  return <div className="page">
    <PageHeader title="我的收藏" subtitle="按收藏时间排序，仅显示当前可访问的帖子。" backTo="/me" backLabel="返回我的" />
    {query.isPending ? <LoadingState label="正在加载收藏…" /> : null}
    {query.isError ? <ErrorState error={query.error} onRetry={() => void query.refetch()} /> : null}
    {query.isSuccess && query.data.total === 0 ? <EmptyState title="还没有收藏" description="在学习交流区或帖子详情点击“收藏”，就能在这里找到帖子。" /> : null}
    {query.data?.items.map((post) => <article key={post.id} className={`${styles.postCard} stack`}>
      <div className="row-between"><Link className={styles.postTitle} to={`/posts/${post.id}`} state={{ from: `/me/favorites?page=${page}` }}>{post.title}</Link><ZoneBadge zone={post.zone} /></div>
      <p className="small muted">{post.authorNickname} · {post.replyCount} 条回复</p>
      <div className="row"><LikeButton post={post} /><FavoriteButton post={post} /></div>
    </article>)}
    {query.isSuccess && query.data.total > 0 ? <nav aria-label="收藏分页" className="row">
      <Button size="sm" variant="secondary" disabled={page === 1} onClick={() => setParams({ page: String(page - 1) })}>上一页</Button>
      <span>第 {page} / {pageCount} 页 · 共 {query.data.total} 条</span>
      <Button size="sm" variant="secondary" disabled={page >= pageCount} onClick={() => setParams({ page: String(page + 1) })}>下一页</Button>
    </nav> : null}
  </div>;
}
