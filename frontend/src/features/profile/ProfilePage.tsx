import { Link, useNavigate } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import { boardsApi } from '../../api/boards';
import { ErrorState, LoadingState } from '../../shared/components/States';
import { ZoneBadge } from '../../shared/components/Badges';
import { LikeButton } from '../boards/LikeButton';
import { FavoriteButton } from '../boards/FavoriteButton';
import { useSession } from '../../app/session/SessionContext';
import { Button } from '../../shared/components/Button';
import styles from './profile.module.css';

export function ProfilePage() {
  const { session, signOut } = useSession();
  const navigate = useNavigate();
  const [params, setParams] = useSearchParams();
  const tab = params.get('tab') === 'favorites' ? 'favorites' : 'likes';
  const requestedPage = Number(params.get('page') ?? 1);
  const page = Number.isSafeInteger(requestedPage) && requestedPage > 0 ? Math.min(requestedPage, 10000) : 1;
  const posts = useQuery({ queryKey: ['profilePosts', tab, page], queryFn: ({ signal }) =>
    tab === 'likes' ? boardsApi.liked(page, signal) : boardsApi.favorites(page, signal) });
  const pageCount = Math.max(1, Math.ceil((posts.data?.total ?? 0) / 10));

  function handleLogout() {
    signOut();
    navigate('/login', { replace: true });
  }

  return (
    <div className={`page ${styles.profilePage}`}>
      <div className={styles.profileHeader}><h1 className="page-title">我的</h1><Link className={styles.settingsButton} to="/me/settings">⚙ 设置</Link></div>

      <section className={`card ${styles.profileCard}`}>
        <div className={styles.identity}>
          <span className={styles.avatar} aria-hidden="true">
            {session?.nickname?.trim().slice(0, 1) || 'G'}
          </span>
          <div className="stack" style={{ gap: 2 }}>
            <span className={styles.name}>{session?.nickname ?? '未登录'}</span>
            <span className="small muted">{session?.email}</span>
          </div>
        </div>
      </section>

      <section className={styles.activity} aria-label="我的帖子互动">
        <div className={styles.tabs} role="tablist" aria-label="帖子互动类型">
          <button type="button" role="tab" aria-selected={tab === 'likes'} className={tab === 'likes' ? styles.tabActive : ''} onClick={() => setParams({ tab: 'likes' })}>点赞</button>
          <button type="button" role="tab" aria-selected={tab === 'favorites'} className={tab === 'favorites' ? styles.tabActive : ''} onClick={() => setParams({ tab: 'favorites' })}>收藏</button>
        </div>
        <div role="tabpanel" className={styles.activityBody}>
          {posts.isPending && <LoadingState label={`正在加载${tab === 'likes' ? '点赞' : '收藏'}…`} />}
          {posts.isError && <ErrorState error={posts.error} onRetry={() => void posts.refetch()} />}
          {posts.isSuccess && posts.data.total === 0 && <div className={styles.emptyActivity}>
            <div className={styles.emptyArtwork}><img src="/illustrations/empty-star-soft.png" alt="" width="160" height="160" /></div>
            <h2>{tab === 'likes' ? '还没有点赞的帖子' : '还没有收藏的帖子'}</h2>
            <p>去校园论坛看看，遇到喜欢的内容就能在这里找到。</p>
          </div>}
          {posts.data && posts.data.items.length > 0 && <div className={styles.postGrid}>{posts.data.items.map(post =>
            <article key={post.id} className={styles.postCard}>
              <div className="row-between"><ZoneBadge zone={post.zone} /></div>
              <Link className={styles.postTitle} to={`/posts/${post.id}`} state={{ from: `/me?tab=${tab}&page=${page}` }}>{post.title}</Link>
              <p className="small muted">{post.authorNickname} · {post.replyCount} 条回复</p>
              <div className="row"><LikeButton post={post} /><FavoriteButton post={post} /></div>
            </article>)}</div>}
          {posts.isSuccess && posts.data.total > 0 && <div className={styles.pagination}>
            <button type="button" disabled={page === 1} onClick={() => setParams({ tab, page: String(page - 1) })}>上一页</button>
            <span>第 {page} / {pageCount} 页 · 共 {posts.data.total} 条</span>
            <button type="button" disabled={page >= pageCount} onClick={() => setParams({ tab, page: String(page + 1) })}>下一页</button>
          </div>}
        </div>
      </section>

      {session?.role === 'Admin' && <section className={styles.adminSection}><h2 className="section-title">管理功能</h2><Link className={styles.settingRow} to="/admin/reviews"><span><strong>AI 回答复核</strong><small>查看并处理待复核回答</small></span><span aria-hidden="true">→</span></Link></section>}
      <Button className={styles.logoutButton} variant="dangerGhost" size="sm" onClick={handleLogout}>退出登录</Button>
    </div>
  );
}
