import { useRef, useState } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { boardsApi } from '../../api/boards';
import type { PostDetailResponse, PostResponse, PostsPageResponse } from '../../api/types';
import { Button } from '../../shared/components/Button';
import { InlineError } from '../../shared/components/States';
import styles from './boards.module.css';

export function LikeButton({ post }: { post: PostResponse }) {
  const client = useQueryClient();
  const busy = useRef(false);
  const [phase, setPhase] = useState<'idle' | 'white' | 'reveal'>('idle');
  const [previousVisual, setPreviousVisual] = useState(post);
  const visual = phase === 'white' ? previousVisual : post;
  const patch = (likedByMe: boolean, likeCount: number) => {
    client.setQueriesData<PostsPageResponse>({ queryKey: ['boardPosts', post.boardId] }, (data) => data && ({
      ...data,
      items: data.items.map((item) => item.id === post.id ? { ...item, likedByMe, likeCount } : item),
    }));
    client.setQueryData<PostDetailResponse>(['post', post.id], (data) => data && ({
      ...data, post: { ...data.post, likedByMe, likeCount },
    }));
  };
  const mutation = useMutation({
    mutationFn: () => boardsApi.likePost(post.id),
    onMutate: async () => {
      await Promise.all([
        client.cancelQueries({ queryKey: ['boardPosts', post.boardId] }),
        client.cancelQueries({ queryKey: ['post', post.id] }),
      ]);
      const previous = { liked: post.likedByMe, count: post.likeCount };
      patch(!post.likedByMe, Math.max(0, post.likeCount + (post.likedByMe ? -1 : 1)));
      return previous;
    },
    onSuccess: (result) => patch(result.liked, result.likeCount),
    onError: (_error, _variables, previous) => {
      if (previous) patch(previous.liked, previous.count);
    },
    onSettled: () => { busy.current = false; },
  });
  const pending = mutation.isPending || phase !== 'idle';
  return <span>
    <Button size="sm" variant={visual.likedByMe ? 'primary' : 'secondary'}
      className={`${styles.likeButton} ${phase === 'white' ? styles.likeToWhite : phase === 'reveal' ? styles.likeReveal : ''}`} aria-pressed={post.likedByMe}
      aria-disabled={pending} aria-busy={pending || undefined}
      onAnimationEnd={(event) => {
        if (event.target !== event.currentTarget) return;
        setPhase((current) => current === 'white' ? 'reveal' : 'idle');
      }}
      onClick={() => { if (!busy.current && phase === 'idle') {
        busy.current = true; setPreviousVisual(post); setPhase('white'); mutation.mutate();
      } }}>
      {visual.likedByMe ? '已赞' : '点赞'} · {visual.likeCount}
    </Button>
    <InlineError error={mutation.error} />
  </span>;
}
