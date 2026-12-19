import { useRef } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { boardsApi } from '../../api/boards';
import type { PostDetailResponse, PostResponse, PostsPageResponse } from '../../api/types';
import { Button } from '../../shared/components/Button';
import { InlineError } from '../../shared/components/States';
import styles from './boards.module.css';

export function LikeButton({ post }: { post: PostResponse }) {
  const client = useQueryClient();
  const busy = useRef(false);
  const patch = (likedByMe: boolean, likeCount: number) => {
    client.setQueriesData<PostsPageResponse>({ queryKey: ['boardPosts', post.boardId] }, (data) => data && ({
      ...data,
      items: data.items.map((item) => item.id === post.id ? { ...item, likedByMe, likeCount } : item),
    }));
    client.setQueriesData<PostsPageResponse>({ queryKey: ['favoritePosts'] }, (data) => data && ({
      ...data, items: data.items.map((item) => item.id === post.id ? { ...item, likedByMe, likeCount } : item),
    }));
    client.setQueriesData<PostsPageResponse>({ queryKey: ['profilePosts'] }, (data) => data && ({
      ...data, items: data.items.map((item) => item.id === post.id ? { ...item, likedByMe, likeCount } : item),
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
    onSuccess: (result) => {
      patch(result.liked, result.likeCount);
      if (!post.boardId) {
        for (const sort of ['hot', 'recommended']) {
          void client.invalidateQueries({ queryKey: ['boardPosts', null, { sort }], refetchType: 'inactive' });
        }
      }
    },
    onError: (_error, _variables, previous) => {
      if (previous) patch(previous.liked, previous.count);
    },
    onSettled: () => { busy.current = false; void client.invalidateQueries({ queryKey: ['profilePosts'], refetchType: 'inactive' }); },
  });
  return <span>
    <Button size="sm" variant={post.likedByMe ? 'primary' : 'secondary'}
      className={styles.likeButton} aria-pressed={post.likedByMe}
      aria-disabled={mutation.isPending} aria-busy={mutation.isPending || undefined}
      onClick={() => { if (!busy.current) { busy.current = true; mutation.mutate(); } }}>
      {post.likedByMe ? '已赞' : '点赞'} · {post.likeCount}
    </Button>
    <InlineError error={mutation.error} />
  </span>;
}
