import { useRef } from 'react';
import { useMutation, useQueryClient, type InfiniteData } from '@tanstack/react-query';
import { boardsApi } from '../../api/boards';
import type { PostDetailResponse, PostResponse, PostsPageResponse } from '../../api/types';
import { Button } from '../../shared/components/Button';
import { InlineError } from '../../shared/components/States';

export function LikeButton({ post }: { post: PostResponse }) {
  const client = useQueryClient();
  const busy = useRef(false);
  const patch = (likedByMe: boolean, likeCount: number) => {
    client.setQueriesData<InfiniteData<PostsPageResponse>>({ queryKey: ['boardPosts', post.boardId] }, (data) => data && ({
      ...data,
      pages: data.pages.map((page) => ({ ...page, items: page.items.map((item) =>
        item.id === post.id ? { ...item, likedByMe, likeCount } : item) })),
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
  return <span>
    <Button size="sm" variant={post.likedByMe ? 'primary' : 'secondary'}
      aria-pressed={post.likedByMe} loading={mutation.isPending}
      onClick={() => { if (!busy.current) { busy.current = true; mutation.mutate(); } }}>
      {post.likedByMe ? '已赞' : '点赞'} · {post.likeCount}
    </Button>
    <InlineError error={mutation.error} />
  </span>;
}
