import { useEffect } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Link, useLocation } from 'react-router-dom';
import { boardsApi } from '../../api/boards';
import { Button } from '../../shared/components/Button';
import { EmptyState, ErrorState, InlineError, LoadingState } from '../../shared/components/States';
import { formatDateTime } from '../../shared/lib/datetime';
import styles from './boards.module.css';

interface Props {
  view: 'comments' | 'messages';
  page: number;
  onPage: (page: number) => void;
  unread: number;
}

export function CommunityActivity({ view, page, onPage, unread }: Props) {
  const client = useQueryClient();
  const location = useLocation();
  const messages = view === 'messages';
  const query = useQuery({
    queryKey: ['community', view, page],
    queryFn: ({ signal }) => boardsApi.activity(view, page, signal),
    refetchInterval: messages ? 60000 : false,
  });
  const read = useMutation({
    mutationFn: boardsApi.read,
    onSuccess: () => client.invalidateQueries({ queryKey: ['community'] }),
  });
  const pages = Math.max(1, Math.ceil((query.data?.total ?? 0) / 10));
  useEffect(() => {
    if (query.data && page > pages) onPage(pages);
  }, [page, pages, query.data, onPage]);
  if (query.isPending) return <LoadingState label="正在加载…" />;
  if (query.isError) return <ErrorState error={query.error} onRetry={() => void query.refetch()} />;
  if (!query.data.total) return <EmptyState title={messages ? '暂无互动消息' : '还没有评论'}
    description={messages ? '其他同学回复或点赞你的公开帖后，消息会显示在这里。' : '在公开帖下参与讨论后，可以在这里找到你的评论。'} />;

  return <>
    <div className="row-between">
      <span className="small muted">{messages ? '收到的回复和点赞' : '打开原帖可查看讨论或删除自己的评论'}</span>
      {messages && unread > 0 && <Button size="sm" variant="secondary" disabled={read.isPending}
        onClick={() => read.mutate(undefined)}>全部已读</Button>}
    </div>
    {read.isError && <InlineError error={read.error} />}
    {query.data.items.map(item => <article className={styles.postCard} key={item.id}>
      <div className="row-between">
        <span className={styles.postMeta}>
          {messages && <>{item.nickname} {item.content === null ? '赞了你的帖子' : '回复了你的帖子'} · </>}
          {formatDateTime(item.createdAt)}
        </span>
        {messages && !item.readAt && <Button variant="ghost" size="sm" disabled={read.isPending}
          onClick={() => read.mutate(item.id)}>标为已读</Button>}
      </div>
      {item.content && <p className={styles.preview}>{item.content}</p>}
      <Link to={`/posts/${item.postId}`} state={{ from: location.pathname + location.search }}
        onClick={() => { if (messages && !item.readAt) read.mutate(item.id); }}>{item.title}</Link>
    </article>)}
    {pages > 1 && <nav className="row" aria-label="动态分页">
      <Button size="sm" variant="secondary" disabled={page === 1} onClick={() => onPage(page - 1)}>上一页</Button>
      <span>{page} / {pages}</span>
      <Button size="sm" variant="secondary" disabled={page >= pages} onClick={() => onPage(page + 1)}>下一页</Button>
    </nav>}
  </>;
}
