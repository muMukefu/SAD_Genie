import { useRef } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { boardsApi } from '../../api/boards';
import type { PostDetailResponse, PostResponse, PostsPageResponse } from '../../api/types';
import { Button } from '../../shared/components/Button';
import { InlineError } from '../../shared/components/States';
import styles from './boards.module.css';

export function FavoriteButton({ post }: { post: PostResponse }) {
  const client = useQueryClient();
  const busy = useRef(false);
  const patch = (favoritedByMe: boolean, favoriteCount: number) => {
    for (const key of [['boardPosts', post.boardId], ['favoritePosts']]) {
      client.setQueriesData<PostsPageResponse>({ queryKey: key }, (data) => data && ({
        ...data, items: data.items.map((item) => item.id === post.id ? { ...item, favoritedByMe, favoriteCount } : item),
      }));
    }
    client.setQueryData<PostDetailResponse>(['post', post.id], (data) => data && ({
      ...data, post: { ...data.post, favoritedByMe, favoriteCount },
    }));
  };
  const mutation = useMutation({
    mutationFn: (favorited: boolean) => favorited ? boardsApi.addFavorite(post.id) : boardsApi.removeFavorite(post.id),
    onMutate: async (favorited) => {
      await Promise.all([
        client.cancelQueries({ queryKey: ['boardPosts', post.boardId] }),
        client.cancelQueries({ queryKey: ['favoritePosts'] }),
        client.cancelQueries({ queryKey: ['post', post.id] }),
      ]);
      const previous = { favorited: post.favoritedByMe, count: post.favoriteCount };
      patch(favorited, Math.max(0, post.favoriteCount + (favorited === post.favoritedByMe ? 0 : favorited ? 1 : -1)));
      return previous;
    },
    onSuccess: (result) => {
      patch(result.favorited, result.favoriteCount);
      if (!post.boardId) {
        for (const sort of ['hot', 'recommended']) {
          void client.invalidateQueries({ queryKey: ['boardPosts', null, { sort }], refetchType: 'inactive' });
        }
      }
    },
    onError: (_error, _variables, previous) => { if (previous) patch(previous.favorited, previous.count); },
    onSettled: () => {
      busy.current = false;
      void client.invalidateQueries({ queryKey: ['favoritePosts'] });
      void client.invalidateQueries({ queryKey: ['profilePosts'] });
    },
  });
  return <span>
    <Button size="sm" variant={post.favoritedByMe ? 'primary' : 'secondary'} className={styles.likeButton}
      aria-pressed={post.favoritedByMe} aria-disabled={mutation.isPending} aria-busy={mutation.isPending || undefined}
      onClick={() => { if (!busy.current) { busy.current = true; mutation.mutate(!post.favoritedByMe); } }}>
      {post.favoritedByMe ? '已收藏' : '收藏'} · {post.favoriteCount}
    </Button>
    <InlineError error={mutation.error} />
  </span>;
}
