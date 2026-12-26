import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { boardsApi } from '../../api/boards';
import type { PostZone } from '../../api/types';
import { EmptyState, ErrorState, LoadingState } from '../../shared/components/States';
import { formatDateTime } from '../../shared/lib/datetime';
import styles from './boards.module.css';

export function CommunitySearchResults({ from, ...filters }: {
  from: string; q: string; zone?: PostZone; courseTag?: string;
}) {
  const result = useQuery({
    queryKey: ['boardPosts', 'search', filters],
    queryFn: ({ signal }) => boardsApi.searchCommunity(filters, signal),
    retry: false,
    retryOnMount: false,
    refetchOnMount: false,
    refetchOnWindowFocus: false,
    refetchOnReconnect: false,
  });
  if (result.isPending) return <LoadingState label="正在搜索帖子…" />;
  if (result.isError) return <ErrorState error={result.error} onRetry={() => void result.refetch()} />;
  const { items, summary, summaryPostCount } = result.data;
  if (!items.length) return <EmptyState title="没有符合条件的帖子" description="试试更短的关键词，或清除筛选。" />;
  return <>
    {summary && <aside className={styles.postCard}>
      <strong>AI 总结 · 基于 {summaryPostCount} 条帖子</strong>
      <p>{summary}</p>
    </aside>}
    {(['Exact', 'Similar'] as const).map(type => {
      const group = items.filter(item => item.matchType === type);
      return group.length > 0 && <section key={type} className="stack">
        <h2>{type === 'Exact' ? '完全匹配' : '相似匹配'} · {group.length}</h2>
        {group.map(item => <article className={styles.postCard} key={item.postId}>
          <span className={styles.postMeta}>{item.authorNickname} · {formatDateTime(item.createdAt)}</span>
          <Link className={styles.postTitle} to={`/posts/${item.postId}`} state={{ from }}>{item.title}</Link>
          <p className={styles.preview}>{item.excerpt}</p>
          {!!item.courseTags.length && <div className="row">{item.courseTags.map(tag =>
            <span key={tag} className={styles.tag}>#{tag}</span>)}</div>}
        </article>)}
      </section>;
    })}
  </>;
}
