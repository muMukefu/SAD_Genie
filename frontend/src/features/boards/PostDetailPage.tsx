import { useSession } from '../../app/session/SessionContext';
import { useRef, useState, type FormEvent } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Link, useLocation, useParams } from 'react-router-dom';
import type { CommentResponse } from '../../api/types';
import { boardsApi } from '../../api/boards';
import { Badge, ZoneBadge } from '../../shared/components/Badges';
import { Button } from '../../shared/components/Button';
import { FormField, TextArea } from '../../shared/components/FormField';
import { PageHeader } from '../../shared/components/PageHeader';
import { EmptyState, ErrorState, InlineError, LoadingState } from '../../shared/components/States';
import { formatDateTime } from '../../shared/lib/datetime';
import { ZONE_LABELS } from '../../shared/lib/labels';
import { LikeButton } from './LikeButton';
import { FavoriteButton } from './FavoriteButton';
import { CommentActions, PostDeleteButton, ReportButton } from './PostActions';
import styles from './boards.module.css';

export function PostDetailPage() {
  const { postId = '' } = useParams();
  return <PostDetail key={postId} postId={postId} />;
}

function PostDetail({ postId }: { postId: string }) {
  const { session } = useSession();
  const from = useLocation().state?.from;
  const postCard = useRef<HTMLElement>(null);
  const queryClient = useQueryClient();
  const [content, setContent] = useState('');
  const [replyTo, setReplyTo] = useState<string>();
  const [reply, setReply] = useState('');
  const [expanded, setExpanded] = useState<Record<string, boolean>>({});
  const [notice, setNotice] = useState('');
  const [commentError, setCommentError] = useState<unknown>(null);

  const query = useQuery({
    queryKey: ['post', postId],
    queryFn: ({ signal }) => boardsApi.post(postId, signal),
    enabled: Boolean(postId),
  });

  const mutation = useMutation({
    mutationFn: ({ text, target }: { text: string; target?: string }) =>
      boardsApi.comment(postId, text, target),
    onSuccess: async (comment, { target }) => {
      if (target) {
        if (comment.parentCommentId) {
          const rootId = comment.parentCommentId;
          setExpanded(previous => ({ ...previous, [rootId]: true }));
        }
        setReplyTo(undefined);
        setReply('');
      } else {
        setContent('');
      }
      setCommentError(null);
      if (query.data) {
        await Promise.all([
          queryClient.invalidateQueries({ queryKey: ['community'] }),
          queryClient.invalidateQueries({ queryKey: ['post', postId] }),
          queryClient.invalidateQueries({ queryKey: ['boardPosts', query.data.post.boardId] }),
        ]);
      }
    },
    onError: (error) => setCommentError(error),
  });

  if (query.isPending) {
    return (
      <div className="page">
        <PageHeader title="帖子详情" backTo="/boards" backLabel="返回学习交流区" />
        <LoadingState label="正在加载帖子…" />
      </div>
    );
  }

  if (query.isError) {
    return (
      <div className="page">
        <PageHeader title="帖子详情" backTo="/boards" backLabel="返回学习交流区" />
        <ErrorState error={query.error} onRetry={() => void query.refetch()} />
      </div>
    );
  }

  const { post } = query.data;
  const comments = query.data.comments.filter(c =>
    !c.isAIAnswer && !c.isGenieGuidance && c.authorType !== 'Ai' && c.authorType !== 'Guidance');
  const activeReply = comments.some(comment => comment.id === replyTo && !comment.isDeleted);
  const visibleIds = new Set(comments.map(comment => comment.id));
  const threads = new Map<string, CommentResponse[]>();
  const roots = comments.filter(comment => {
    if (!comment.parentCommentId || !visibleIds.has(comment.parentCommentId)) return true;
    const replies = threads.get(comment.parentCommentId) ?? [];
    replies.push(comment);
    threads.set(comment.parentCommentId, replies);
    return false;
  });
  const backTo = typeof from === 'string' && /^\/(boards|me\/favorites)(\?|$)/.test(from)
    ? from : post.boardId ? `/boards/${post.boardId}?zone=${post.zone}` : '/boards';

  function handleSubmit(event: FormEvent<HTMLFormElement>, target?: string) {
    event.preventDefault();
    if (mutation.isPending) return;
    const trimmed = (target ? reply : content).trim();
    if (!trimmed) {
      setCommentError(new Error('请先填写评论内容'));
      return;
    }
    if (trimmed.length > 2000) {
      setCommentError(new Error('评论最多 2000 个字符'));
      return;
    }
    setCommentError(null);
    mutation.mutate({ text: trimmed, target });
  }

  function renderComment(comment: CommentResponse) {
    const nickname = comment.authorNickname ?? (comment.authorType === 'System' ? '系统' : '同学');
    const editing = replyTo === comment.id && !comment.isDeleted;
    const inputId = `reply-${comment.id}`;
    return (
      <article key={comment.id} className={styles.comment}>
        {comment.isDeleted ? <p className="muted">该评论已删除</p> : <>
          <div className={styles.commentMeta}>
            <span className="strong">{nickname}</span>
            <span>{formatDateTime(comment.createdAt)}</span>
          </div>
          {comment.replyToNickname && <p className="small muted">回复 @{comment.replyToNickname}</p>}
          <p className={styles.commentBody}>{comment.content}</p>
          <div className="row">
            {session && <Button size="sm" disabled={mutation.isPending} aria-expanded={editing}
              onClick={() => {
                setReplyTo(comment.id);
                if (!editing) setReply('');
                setCommentError(null);
              }}>回复</Button>}
            {!editing && <CommentActions comment={comment} post={post} onNotice={setNotice} />}
          </div>
          {editing && <form className="stack" onSubmit={event => handleSubmit(event, comment.id)} noValidate>
            <FormField label={`回复 @${nickname}`} htmlFor={inputId} required hint="纯文本，最多 2000 字符">
              <TextArea id={inputId} value={reply} disabled={mutation.isPending}
                onChange={event => setReply(event.target.value)} />
            </FormField>
            <InlineError error={commentError} />
            <div className="row">
              <Button type="submit" loading={mutation.isPending}>发送回复</Button>
              <Button type="button" variant="secondary" disabled={mutation.isPending}
                onClick={() => { setReplyTo(undefined); setReply(''); setCommentError(null); }}>取消回复</Button>
            </div>
          </form>}
        </>}
      </article>
    );
  }

  return (
    <div className="page">
      <PageHeader
        title={post.title}
        subtitle={`${ZONE_LABELS[post.zone]} · ${post.authorNickname}`}
        backTo={backTo}
        backLabel={backTo.startsWith('/me/') ? '返回收藏' : '返回学习交流区'}
      />

      {notice ? <p role="status">{notice}</p> : null}
      <article ref={postCard} className="card stack">
        <div className="row">
          {post.isPinned && <Badge tone="primary">置顶</Badge>}
          {post.isFeatured && <Badge tone="primary">精华</Badge>}
          <ZoneBadge zone={post.zone} />
          {post.teachingWeek ? <Badge tone="neutral">第 {post.teachingWeek} 教学周</Badge> : null}
          <span className="small muted">{formatDateTime(post.createdAt)}</span>
          <span className="small muted">{comments.length} 条回复</span>
        </div>
        {post.boardId ? <span className="small muted">历史讨论 · 仅原课程成员可见</span> :
          <div className="row">{post.tags?.map(tag => <Link key={tag.id} to={`/boards?courseId=${tag.id}`}>#{tag.name}</Link>)}</div>}
        <p className={styles.postContent}>{post.content}</p>
        <div className="row">
          <LikeButton post={post} /><FavoriteButton post={post} />
          {session && session.userId !== post.authorId && <ReportButton key={post.id} postId={post.id} />}
          <PostDeleteButton post={post} backTo={backTo} cardRef={postCard} />
        </div>
      </article>

      <section className="stack">
        <h2 className="section-title">评论（{comments.length}）</h2>
        {comments.length === 0 ? (
          <EmptyState title="还没有评论" description="成为第一个回复的同学。" />
        ) : (
          roots.map(root => {
            const replies = threads.get(root.id) ?? [];
            const showAll = expanded[root.id];
            return <div key={root.id} className="stack">
              {renderComment(root)}
              {replies.length > 0 && <div className={`stack ${styles.threadReplies}`}>
                {(showAll ? replies : replies.slice(0, 3)).map(renderComment)}
                {!showAll && replies.length > 3 &&
                  <Button size="sm" onClick={() => setExpanded(previous => ({ ...previous, [root.id]: true }))}>
                    展开更多（{replies.length - 3}）
                  </Button>}
              </div>}
            </div>;
          })
        )}
      </section>

      <form className="card stack" onSubmit={event => handleSubmit(event)} noValidate>
        <FormField label="添加评论" htmlFor="post-comment" required hint="纯文本，最多 2000 字符">
          <TextArea
            id="post-comment"
            disabled={mutation.isPending || activeReply}
            value={content}
            onChange={(event) => setContent(event.target.value)}
            placeholder="分享你的思路或补充信息"
          />
        </FormField>
        <InlineError error={activeReply ? null : commentError} />
        <div className="row">
          <Button type="submit" loading={mutation.isPending} disabled={activeReply}>
            {mutation.isPending ? '提交中…' : '发表评论'}
          </Button>
        </div>
      </form>
    </div>
  );
}
