import { useState, type ReactNode } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import { boardsApi } from '../../api/boards';
import { moderationApi, type ActionLog, type Publication, type Sections } from '../../api/moderation';
import { useSession } from '../../app/session/SessionContext';
import { Badge } from '../../shared/components/Badges';
import { TextInput } from '../../shared/components/FormField';
import { Button } from '../../shared/components/Button';
import { ReasonDialog, type Decision } from '../../shared/components/ReasonDialog';
import { EmptyState, ErrorState, InlineError, LoadingState } from '../../shared/components/States';
import { formatDateTime } from '../../shared/lib/datetime';
import s from './admin.module.css';

const localTime = (utc: string) => formatDateTime(utc.endsWith('Z') ? utc : utc + 'Z');
type ModerationDecision = Decision & { removal?: { postId: string; comment: boolean } };
type Confirm = (decision: ModerationDecision) => void;

function Listing<K extends keyof Sections>({ section, tabs, placeholder, empty, render }: {
  section: K; tabs?: [string, string]; placeholder?: string; empty: string;
  render: (item: Sections[K], alternate: boolean, confirm: Confirm) => ReactNode;
}) {
  const client = useQueryClient();
  const [params, setParams] = useSearchParams();
  const flag = section === 'content' ? 'comments' : 'closed';
  const alternate = !!tabs && params.get(flag) === '1';
  const page = Number(params.get('page')) || 1;
  const search = placeholder ? params.get('q') ?? '' : '';
  const [dialog, setDialog] = useState<ModerationDecision | null>(null);
  const [notice, setNotice] = useState('');
  const query = useQuery({
    queryKey: ['management', section, page, search, alternate],
    queryFn: ({ signal }) => moderationApi.page(section, page, search, alternate, signal),
    staleTime: 0,
  });
  const data = query.data;
  const pages = data ? Math.max(1, Math.ceil(data.total / data.pageSize)) : 1;
  function update(nextPage: number, alt = alternate, q = search) {
    setNotice('');
    setParams({ ...(alt && { [flag]: '1' }), ...(q && { q }), ...(nextPage > 1 && { page: String(nextPage) }) });
  }
  function done() {
    setNotice('已完成操作，详情可在操作日志中查看。');
    setDialog(null);
    void client.invalidateQueries({ queryKey: ['management'] });
    void client.invalidateQueries({ queryKey: ['reviewQueue'] });
    if (dialog?.removal) {
      void client.invalidateQueries({ queryKey: ['post', dialog.removal.postId] });
      void client.invalidateQueries({ queryKey: ['community'] });
      if (!dialog.removal.comment) void client.resetQueries({ queryKey: ['boardPosts', 'search'] });
    }
  }
  return <div className="stack-lg">
    <div className="row-between">
      {tabs && <div className={s.tabs}>
        {tabs.map((t, i) => <button key={t} aria-pressed={alternate === !!i} onClick={() => update(1, !!i)}>{t}</button>)}
      </div>}
      {placeholder && <form className={s.search} role="search" onSubmit={e => {
        e.preventDefault();
        update(1, alternate, String(new FormData(e.currentTarget).get('search')).trim());
      }}>
        <TextInput key={search} type="search" defaultValue={search} name="search" placeholder={placeholder} aria-label={placeholder} maxLength={120} />
        <Button type="submit" size="sm">搜索</Button>
        {search && <Button size="sm" variant="secondary" onClick={() => update(1, alternate, '')}>清空</Button>}
      </form>}
      {data && <span className="small muted">共 {data.total} 条</span>}
    </div>
    {notice && <p role="status" className={s.success}>{notice}</p>}
    {query.isError ? <ErrorState error={query.error} onRetry={() => void query.refetch()} />
      : !data ? <LoadingState label="正在加载…" />
      : !data.items.length ? <EmptyState title={search ? '没有匹配的记录' : empty} />
      : <>
        <div className={'card ' + s.list}>
          {data.items.map(item => <article key={item.id}>{render(item, alternate, decision => {
            setNotice('');
            setDialog(decision);
          })}</article>)}
        </div>
        {pages > 1 && <nav className="row-between" aria-label="分页">
          <Button size="sm" variant="secondary" disabled={data.page <= 1} onClick={() => update(data.page - 1)}>上一页</Button>
          <span>第 {data.page} / {pages} 页</span>
          <Button size="sm" variant="secondary" disabled={data.page >= pages} onClick={() => update(data.page + 1)}>下一页</Button>
        </nav>}
      </>}
    {dialog && <ReasonDialog decision={dialog} onDone={done} onCancel={() => setDialog(null)} />}
  </div>;
}

export function MembersPage() {
  const { session } = useSession();
  return <Listing section="users" placeholder="搜索昵称或邮箱" empty="暂无用户" render={(user, _, confirm) => {
    const admin = user.role === 'Admin';
    const self = session?.userId === user.id;
    const mute = user.isMuted ? '解除禁言' : '禁言';
    const role = admin ? '设为学生' : '设为管理员';
    return <div className="row-between">
      <div className={s.member}>
        <div className="row">
          <strong>{user.nickname}</strong><Badge tone={admin ? 'primary' : 'neutral'}>{admin ? '管理员' : '学生'}</Badge>
          {self && <span className="small muted">当前账号</span>}
          {user.isMuted && <Badge tone="danger">已禁言</Badge>}
        </div>
        <p className="muted small">{user.email} · 公开发帖 {user.postCount} 条</p>
        {user.isMuted && <p>禁言原因：{user.muteReason}</p>}
      </div>
      {!self && <div className="row">
        {!user.isMuted && <Button variant="secondary" size="sm" onClick={() => confirm({
          title: role + '？', label: role, danger: true,
          description: user.email + (admin ? ' 将失去所有后台管理权限。' : ' 将获得全部管理权限，包括删除内容和更改用户角色。') + '请提醒对方重新登录。',
          submit: reason => moderationApi.changeUser(user.id, admin ? 'demote' : 'promote', reason),
        })}>{role}</Button>}
        {!admin && <Button variant={user.isMuted ? 'secondary' : 'dangerGhost'} size="sm" onClick={() => confirm({
          title: mute + '？', label: mute, danger: !user.isMuted,
          description: user.email + (user.isMuted ? ' 将恢复发帖和评论权限。' : ' 将无法发帖和评论，直到管理员解禁。'),
          submit: reason => moderationApi.changeUser(user.id, user.isMuted ? 'unmute' : 'mute', reason),
        })}>{mute}</Button>}
      </div>}
    </div>;
  }} />;
}

const reportState = { Pending: '待处理', Removed: '已删除', Withdrawn: '作者已删除', Dismissed: '已驳回' };
const removalWarning = (comment: boolean) => comment
  ? '该评论的正文将不再显示，相关待处理举报将一并关闭。'
  : '整篇帖子及全部评论将被永久删除，相关待处理举报将一并关闭。';

export function ReportsPage() {
  return <Listing section="reports" tabs={['待处理', '已处理']} empty="暂无举报记录" render={(report, closed, confirm) =>
    <div className="stack">
      <div className="row-between">
        <div className="row">
          <Badge tone="primary">{report.commentId ? '评论' : '帖子'}</Badge><h2 className="section-title">{report.postTitle}</h2>
        </div>
        <span className="small muted">{localTime(report.createdUtc)} · {reportState[report.state]}</span>
      </div>
      <p className={s.body}><b>{report.author}：</b>{report.content}</p>
      <p className={s.reason}>{report.reporter} 举报：{report.reason}</p>
      {closed ? <p>处理说明：{report.resolution}</p> : <div className={s.buttons}>
        <Button variant="secondary" size="sm" onClick={() => confirm({
          title: '驳回这条举报？', label: '驳回举报', description: '保留原内容，其他针对该内容的举报仍需单独处理。',
          submit: reason => moderationApi.decide(report.id, 'dismiss', reason),
        })}>驳回举报</Button>
        <Button variant="danger" size="sm" onClick={() => confirm({
          title: '采纳举报并删除内容？', label: '确认删除', danger: true,
          description: removalWarning(!!report.commentId),
          removal: { postId: report.postId, comment: !!report.commentId },
          submit: reason => moderationApi.decide(report.id, 'remove', reason),
        })}>删除违规{report.commentId ? '评论' : '帖子'}</Button>
      </div>}
    </div>} />;
}

function Highlights({ post }: { post: Publication }) {
  const client = useQueryClient();
  const mutation = useMutation({
    mutationFn: (pin: boolean) => boardsApi.highlight(post.id,
      pin ? !post.isPinned : !!post.isPinned, pin ? !!post.isFeatured : !post.isFeatured),
    onSuccess: () => client.invalidateQueries({ queryKey: ['management'] }),
  });
  return <>
    <Button variant="secondary" size="sm" disabled={mutation.isPending} onClick={() => mutation.mutate(true)}>
      {post.isPinned ? '取消置顶' : '置顶'}</Button>
    <Button variant="secondary" size="sm" disabled={mutation.isPending} onClick={() => mutation.mutate(false)}>
      {post.isFeatured ? '取消精华' : '设为精华'}</Button>
    <InlineError error={mutation.error} />
  </>;
}

export function ContentPage() {
  return <Listing section="content" tabs={['公开帖子', '用户评论']} placeholder="搜索标题、正文或作者" empty="暂无公开内容"
    render={(item, comment, confirm) => <div className="stack">
      <div className="row">
        {item.isPinned && <Badge tone="primary">置顶</Badge>}
        {item.isFeatured && <Badge tone="primary">精华</Badge>}
        <h2 className="section-title">{comment ? '评论于「' + item.title + '」' : item.title}</h2>
      </div>
      <p className={s.body}>{item.content}</p>
      <div className="row-between">
        <p className="small muted">{item.author} · {formatDateTime(item.createdAt)}{!comment && ' · ' + item.replyCount + ' 条回复'}</p>
        <div className={s.buttons}>
          {!comment && <Highlights post={item} />}
          <Button size="sm" variant="dangerGhost" onClick={() => confirm({
            title: comment ? '删除评论？' : '删除帖子？', label: '确认删除', danger: true,
            description: '「' + item.title + '」' + removalWarning(comment),
            removal: { postId: item.postId, comment },
            submit: reason => moderationApi.remove(item.postId, comment ? item.id : null, reason),
          })}>删除{comment ? '评论' : '帖子'}</Button>
        </div>
      </div>
    </div>} />;
}

export function LogEntry({ entry, compact }: { entry: ActionLog; compact?: boolean }) {
  return <div className={s.log}>
    <time className="small muted">{localTime(entry.createdUtc)}</time>
    <b title={entry.actorId}>{entry.actor}</b>
    <Badge tone="primary">{entry.action}</Badge>
    <div><p>{entry.target}</p>
      {!compact && <>
        {entry.reason && <p>原因：{entry.reason}</p>}
        <p className="small muted">对象 ID · {entry.targetId}</p>
      </>}
    </div>
  </div>;
}

export function LogsPage() {
  return <Listing section="actions" placeholder="搜索操作人、操作或对象" empty="暂无管理员操作记录"
    render={entry => <LogEntry entry={entry} />} />;
}
