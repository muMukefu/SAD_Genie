import { useSession } from '../../app/session/SessionContext';
import { useRef, useState, type FormEvent } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Link, useLocation, useParams } from 'react-router-dom';
import { boardsApi } from '../../api/boards';
import { Badge, ZoneBadge } from '../../shared/components/Badges';
import { Button } from '../../shared/components/Button';
import { FormField, TextArea } from '../../shared/components/FormField';
import { PageHeader } from '../../shared/components/PageHeader';
import { EmptyState, ErrorState, InlineError, LoadingState } from '../../shared/components/States';
import { formatDateTime } from '../../shared/lib/datetime';
import { REVIEW_STATUS_LABELS, ZONE_LABELS } from '../../shared/lib/labels';
import type { AuthorType } from '../../api/types';
import { LikeButton } from './LikeButton';
import { FavoriteButton } from './FavoriteButton';
import { CommentActions, PostDeleteButton, ReportButton } from './PostActions';
import styles from './boards.module.css';

const AUTHOR_LABELS: Record<AuthorType, string> = {
  Human: '匿名同学',
  Ai: 'Genie',
  Guidance: 'Genie',
  System: '系统',
};

// 置信度只决定回答后的提示强度，不影响是否调用模型回答。
function confidenceHint(confidence: number | null) {
  if (confidence == null) return 'AI 回答仅供参考，来源为同学分享，请自行核实。';
  if (confidence < 0.4) return '未检索到相关课程资料，以上为通用建议，请务必核实。';
  if (confidence < 0.7) return '参考的课程讨论有限，请注意核实。';
  return '已参考课程讨论作为依据，请结合教材与老师讲解使用。';
}

export function PostDetailPage() {
  const { postId = '' } = useParams();
  const { session } = useSession();
  const from = useLocation().state?.from;
  const postCard = useRef<HTMLElement>(null);
  const queryClient = useQueryClient();
  const [content, setContent] = useState('');
  const [notice, setNotice] = useState('');
  const [commentError, setCommentError] = useState<unknown>(null);

  const query = useQuery({
    queryKey: ['post', postId],
    queryFn: ({ signal }) => boardsApi.post(postId, signal),
    enabled: Boolean(postId),
  });

  const mutation = useMutation({
    mutationFn: (text: string) => boardsApi.comment(postId, text),
    onSuccess: async () => {
      setContent('');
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
        <PageHeader title="帖子详情" backTo="/boards" backLabel="返回论坛" />
        <LoadingState label="正在加载帖子…" />
      </div>
    );
  }

  if (query.isError) {
    return (
      <div className="page">
        <PageHeader title="帖子详情" backTo="/boards" backLabel="返回论坛" />
        <ErrorState error={query.error} onRetry={() => void query.refetch()} />
      </div>
    );
  }

  const { post, comments } = query.data;
  const backTo = typeof from === 'string' && /^\/(boards|me\/favorites)(\?|$)/.test(from)
    ? from : post.boardId ? `/boards/${post.boardId}?zone=${post.zone}` : '/boards';

  function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (mutation.isPending) return;
    const trimmed = content.trim();
    if (!trimmed) {
      setCommentError(new Error('请先填写评论内容'));
      return;
    }
    if (trimmed.length > 2000) {
      setCommentError(new Error('评论最多 2000 个字符'));
      return;
    }
    setCommentError(null);
    mutation.mutate(trimmed);
  }

  return (
    <div className="page">
      <PageHeader
        title={post.title}
        subtitle={`${ZONE_LABELS[post.zone]} · ${post.authorNickname}`}
        backTo={backTo}
        backLabel={backTo.startsWith('/me/') ? '返回收藏' : '返回论坛'}
      />

      {notice ? <p role="status">{notice}</p> : null}
      <article ref={postCard} className="card stack">
        <div className="row">
          {post.isPinned && <Badge tone="primary">置顶</Badge>}
          {post.isFeatured && <Badge tone="primary">精华</Badge>}
          <ZoneBadge zone={post.zone} />
          {post.teachingWeek ? <Badge tone="neutral">第 {post.teachingWeek} 教学周</Badge> : null}
          <span className="small muted">{formatDateTime(post.createdAt)}</span>
          <span className="small muted">{post.replyCount} 条回复</span>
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
          comments.map((comment) => {
            const authorType = comment.authorType
              ?? (comment.isAIAnswer ? 'Ai' : comment.isGenieGuidance ? 'Guidance' : 'Human');
            const isAiAnswer = comment.isAIAnswer;
            return (
              <article key={comment.id} className={`${styles.comment} ${isAiAnswer ? styles.commentAi : ''}`}>
                <div className={styles.commentMeta}>
                  <span className="strong">{comment.authorNickname ?? AUTHOR_LABELS[authorType]}</span>
                  {isAiAnswer ? <Badge tone="primary">AI 回复</Badge> : null}
                  {authorType === 'Guidance' ? <Badge tone="neutral">系统提示</Badge> : null}
                  {isAiAnswer && comment.aiModelName === 'L1' ? <Badge tone="neutral">本地兜底</Badge> : null}
                  {isAiAnswer && comment.confidence != null ? (
                    <span>置信度 {(comment.confidence * 100).toFixed(0)}%</span>
                  ) : null}
                  {comment.reviewStatus !== 'None' ? (
                    <span>{REVIEW_STATUS_LABELS[comment.reviewStatus]}</span>
                  ) : null}
                  <span>{formatDateTime(comment.createdAt)}</span>
                </div>
                <p className={styles.commentBody}>{comment.content}</p>
                <CommentActions comment={comment} post={post} onNotice={setNotice} />
                {isAiAnswer ? <p className="small muted">{confidenceHint(comment.confidence)}</p> : null}
              </article>
            );
          })
        )}
      </section>

      <form className="card stack" onSubmit={handleSubmit} noValidate>
        <FormField label="添加评论" htmlFor="post-comment" required hint="纯文本，最多 2000 字符">
          <TextArea
            id="post-comment"
            maxLength={2000}
            value={content}
            onChange={(event) => setContent(event.target.value)}
            placeholder="分享你的思路或补充信息"
          />
        </FormField>
        <InlineError error={commentError} />
        <div className="row">
          <Button type="submit" loading={mutation.isPending} disabled={!content.trim()}>
            {mutation.isPending ? '提交中…' : '发表评论'}
          </Button>
        </div>
      </form>
    </div>
  );
}
