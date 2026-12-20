import { useRef, useState, type RefObject } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { useSession } from '../../app/session/SessionContext';
import { boardsApi } from '../../api/boards';
import { genieApi } from '../../api/genie';
import type { CommentResponse, PostDetailResponse, PostResponse } from '../../api/types';
import { Button } from '../../shared/components/Button';
import { ConfirmDialog } from '../../shared/components/ConfirmDialog';
import { InlineError } from '../../shared/components/States';
import { ReasonDialog } from '../../shared/components/ReasonDialog';
import { moderationApi } from '../../api/moderation';

export function ReportButton({ postId, commentId = null }: { postId: string; commentId?: string | null }) {
  const [open, setOpen] = useState(false);
  const [sent, setSent] = useState(false);
  const subject = commentId ? '评论' : '帖子';
  return <>
    <Button size="sm" variant="secondary" disabled={sent} onClick={() => setOpen(true)}>
      {sent ? '已举报' : '举报' + subject}
    </Button>
    {open && <ReasonDialog prompt="举报原因" decision={{
      title: '举报' + subject, label: '提交举报',
      description: '请描述具体问题。管理员会查看被举报的内容和原因，其他同学不会看到你的举报。',
      submit: reason => moderationApi.report(postId, commentId, reason),
    }} onCancel={() => setOpen(false)} onDone={() => { setSent(true); setOpen(false); }} />}
  </>;
}

export function PostDeleteButton({ post, backTo, cardRef }: { post: PostResponse; backTo: string; cardRef?: RefObject<HTMLElement> }) {
  const { session } = useSession();
  const client = useQueryClient();
  const navigate = useNavigate();
  const [open, setOpen] = useState(false);
  const busy = useRef(false);
  const mutation = useMutation({
    mutationFn: () => boardsApi.removePost(post.id),
    onSuccess: async () => {
      setOpen(false);
      await client.cancelQueries({ queryKey: ['post', post.id] });
      const card = cardRef?.current;
      if (card?.animate && !window.matchMedia?.('(prefers-reduced-motion: reduce)').matches) {
        const animation = card.animate(
          [{ opacity: 1, transform: 'scale(1)' }, { opacity: 0, transform: 'scale(0.98)' }],
          { duration: 160, easing: 'ease-out', fill: 'forwards' },
        );
        await animation.finished.catch(() => undefined);
      }
      navigate(backTo, { replace: true, state: { notice: '帖子已删除' } });
      client.removeQueries({ queryKey: ['post', post.id], exact: true });
      void client.invalidateQueries({ queryKey: ['boardPosts', post.boardId] });
      void client.invalidateQueries({ queryKey: ['favoritePosts'] });
      void client.invalidateQueries({ queryKey: ['community'] });
    },
    onError: () => setOpen(false),
    onSettled: () => { busy.current = false; },
  });
  if (!session || post.authorId !== session.userId) return null;
  return <div>
    <Button variant="dangerGhost" size="sm" disabled={mutation.isPending} onClick={() => { mutation.reset(); setOpen(true); }}>删除帖子</Button>
    <InlineError error={mutation.error} />
    <ConfirmDialog open={open} title="删除帖子？" description="帖子及其评论将一并删除，删除后无法恢复。"
      danger confirmLabel="删除帖子" busy={mutation.isPending}
      onCancel={() => { if (!busy.current) setOpen(false); }}
      onConfirm={() => { if (!busy.current) { busy.current = true; mutation.mutate(); } }} />
  </div>;
}

export function CommentActions({ comment, post, onNotice }: { comment: CommentResponse; post: PostResponse; onNotice: (message: string) => void }) {
  const { session } = useSession();
  const client = useQueryClient();
  const [action, setAction] = useState<'delete' | 'Dislike' | 'Report' | null>(null);
  const busy = useRef(false);
  const mutation = useMutation({
    mutationFn: (kind: 'delete' | 'Dislike' | 'Report') => kind === 'delete'
      ? boardsApi.deleteComment(comment.id)
      : genieApi.commentFeedback(comment.id, kind),
    onSuccess: (_data, kind) => {
      setAction(null);
      const message = kind === 'delete' ? '评论已删除' : '反馈已提交，感谢你的帮助。';
      onNotice(message);
      client.setQueryData<PostDetailResponse>(['post', post.id], (data) => data && ({
        ...data,
        post: kind === 'delete' ? { ...data.post, replyCount: Math.max(0, data.post.replyCount - 1) } : data.post,
        comments: kind === 'delete' ? data.comments.filter((item) => item.id !== comment.id)
          : data.comments.map((item) => item.id === comment.id ? { ...item, feedbackSubmitted: true } : item),
      }));
      // Refetch after feedback so the server decides whether this answer should disappear.
      void client.invalidateQueries({ queryKey: ['post', post.id] });
      void client.invalidateQueries({ queryKey: ['boardPosts', post.boardId] });
      void client.invalidateQueries({ queryKey: ['favoritePosts'] });
      void client.invalidateQueries({ queryKey: ['community'] });
    },
    onError: () => setAction(null),
    onSettled: () => { busy.current = false; },
  });
  const canDelete = Boolean(session && !comment.isAIAnswer && !comment.isGenieGuidance && comment.authorId === session.userId);
  const canFeedback = comment.isAIAnswer && !comment.isGenieGuidance;
  if (!canDelete && !canFeedback) return session && comment.authorId && !comment.isGenieGuidance && !comment.isAIAnswer
    ? <ReportButton postId={post.id} commentId={comment.id} /> : null;
  const choose = (next: 'delete' | 'Dislike' | 'Report') => { mutation.reset(); onNotice(''); setAction(next); };
  return <div className="stack">
    <div className="row">
      {canDelete ? <Button size="sm" variant="dangerGhost" onClick={() => choose('delete')}>删除评论</Button> : null}
      {canFeedback ? <>
        <Button size="sm" variant="secondary" disabled={comment.feedbackSubmitted || mutation.isPending}
          onClick={() => choose('Dislike')}>{comment.feedbackSubmitted ? '已反馈' : '点踩'}</Button>
        <Button size="sm" variant="dangerGhost" disabled={comment.feedbackSubmitted || mutation.isPending}
          onClick={() => choose('Report')}>举报</Button>
      </> : null}
    </div>
    <InlineError error={mutation.error} />
    <ConfirmDialog open={action !== null} title={action === 'delete' ? '删除评论？' : action === 'Report' ? '举报这条 AI 回答？' : '对这条 AI 回答点踩？'}
      description={action === 'delete' ? '评论删除后无法恢复。' : '提交后这条回答将进入复核流程，同一用户对同一回答只计一次反馈。'}
      confirmLabel={action === 'delete' ? '删除评论' : '提交反馈'} danger={action === 'delete' || action === 'Report'}
      busy={mutation.isPending} onCancel={() => { if (!busy.current) setAction(null); }}
      onConfirm={() => { if (action && !busy.current) { busy.current = true; mutation.mutate(action); } }} />
  </div>;
}
