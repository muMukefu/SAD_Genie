import { useState, type FormEvent } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate, useLocation, useSearchParams } from 'react-router-dom';
import { boardsApi } from '../../api/boards';
import type { PostZone } from '../../api/types';
import { Button } from '../../shared/components/Button';
import { FormField, Select, TextArea, TextInput } from '../../shared/components/FormField';
import { PageHeader } from '../../shared/components/PageHeader';
import { errorMessage, fieldError } from '../../shared/lib/errors';
import { ZONE_LABELS } from '../../shared/lib/labels';
import styles from './boards.module.css';

export function PostCreatePage() {
  const from = useLocation().state?.from;
  const [searchParams] = useSearchParams();
  const tags = useQuery({ queryKey: ['courseTags'], queryFn: ({ signal }) => boardsApi.tags(signal) });
  const [courseIds, setCourseIds] = useState<string[]>(() => searchParams.getAll('courseId').slice(0, 1));
  const [keyword, setKeyword] = useState('');
  const matches = (tags.data ?? []).filter(t => !courseIds.includes(t.id) &&
    (t.name + ' ' + t.code).toLowerCase().includes(keyword.trim().toLowerCase()));
  const initialZone: PostZone = searchParams.get('zone') === 'QnA' ? 'QnA' : 'Casual';
  const navigate = useNavigate();
  const queryClient = useQueryClient();

  const [zone, setZone] = useState<PostZone>(initialZone);
  const [title, setTitle] = useState('');
  const [content, setContent] = useState('');
  const [teachingWeek, setTeachingWeek] = useState('');
  const [error, setError] = useState<unknown>(null);
  const [localErrors, setLocalErrors] = useState<Record<string, string>>({});

  const mutation = useMutation({
    mutationFn: () =>
      boardsApi.publish({
        courseIds,
        title: title.trim(),
        content: content.trim(),
        zone,
        teachingWeek: teachingWeek ? Number(teachingWeek) : null,
      }),
    onSuccess: async (post) => {
      void queryClient.invalidateQueries({ queryKey: ['community'] });
      void queryClient.resetQueries({ queryKey: ['boardPosts', 'search'] });
      await queryClient.invalidateQueries({ queryKey: ['boardPosts', null] });
      navigate(`/posts/${post.id}`, { replace: true, state: { from: backTo } });
    },
    onError: (err) => setError(err),
  });

  function validate(): boolean {
    const next: Record<string, string> = {};
    if (!title.trim()) next.title = '请填写标题';
    if (title.trim().length > 100) next.title = '标题最多 100 个字符';
    if (!content.trim()) next.content = '请填写正文';
    if (content.trim().length > 2000) next.content = '正文最多 2000 个字符';
    if (teachingWeek) {
      const week = Number(teachingWeek);
      if (!Number.isInteger(week) || week < 1 || week > 30) next.teachingWeek = '教学周需为 1–30 的整数';
    }
    setLocalErrors(next);
    return Object.keys(next).length === 0;
  }

  function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (mutation.isPending) return;
    setError(null);
    if (!validate()) return;
    mutation.mutate();
  }

  const backTo = typeof from === 'string' && /^\/boards(\?|$)/.test(from) ? from : '/boards';

  return (
    <div className="page">
      <PageHeader
        title={zone === 'Casual' ? '写学习分享' : '提出问题'}
        subtitle="所有登录用户都能查看帖子和评论。请勿发布个人隐私信息。"
        backTo={backTo}
        backLabel="返回学习交流区"
      />

      <form className={`card stack-lg ${styles.formCard}`} onSubmit={handleSubmit} noValidate>
        {error ? (
          <p className="form-error" role="alert">
            {errorMessage(error)}
          </p>
        ) : null}

        <FormField label="分区" htmlFor="post-zone" required>
          <Select id="post-zone" value={zone} onChange={(event) => setZone(event.target.value as PostZone)}>
            {(['Casual', 'QnA'] as PostZone[]).map((item) => (
              <option key={item} value={item}>
                {ZONE_LABELS[item]}
              </option>
            ))}
          </Select>
        </FormField>

        <section className="stack" aria-label="课程标签">
          <FormField label="课程标签" htmlFor="tag-search" hint="选填，最多 3 门。未选修的课程也可以添加。">
            <TextInput id="tag-search" type="search" value={keyword} placeholder="搜索课程名或课程号"
              disabled={courseIds.length >= 3} onChange={e => setKeyword(e.target.value)} />
          </FormField>
          {courseIds.length > 0 && <div className="row">{courseIds.map(id =>
            <button type="button" key={id} className={styles.tag} onClick={() => setCourseIds(courseIds.filter(x => x !== id))}>
              #{tags.data?.find(t => t.id === id)?.name ?? '课程标签'} ×
            </button>)}</div>}
          {tags.isError && <Button variant="ghost" onClick={() => void tags.refetch()}>标签加载失败，点击重试</Button>}
          {tags.isPending && <span className="small muted">正在加载标签…</span>}
          {tags.isSuccess && courseIds.length < 3 && <div className={styles.tagPicker}>
            {matches.map(t => <button type="button" key={t.id} className={styles.tagOption}
              onClick={() => { setCourseIds([...courseIds, t.id]); setKeyword(''); }}>{t.name} · {t.code}</button>)}
            {!matches.length && <span className="small muted">暂无匹配课程，可直接发帖。</span>}
          </div>}
        </section>

        <FormField label="标题" htmlFor="post-title" required error={localErrors.title ?? fieldError(error, 'title')}>
          <TextInput
            id="post-title"
            required
            maxLength={100}
            value={title}
            invalid={Boolean(localErrors.title ?? fieldError(error, 'title'))}
            onChange={(event) => setTitle(event.target.value)}
            placeholder={zone === 'Casual' ? '例如：我用一张图理清了数据库三大范式' : '一句话描述你遇到的问题'}
          />
        </FormField>

        <FormField label="正文" htmlFor="post-content" required hint="纯文本，最多 2000 字符" error={localErrors.content ?? fieldError(error, 'content')}>
          <TextArea
            id="post-content"
            required
            maxLength={2000}
            value={content}
            invalid={Boolean(localErrors.content)}
            onChange={(event) => setContent(event.target.value)}
            placeholder={zone === 'Casual'
              ? '学到了什么？哪种方法帮到了你？可以结合一次作业或实验，分享自己的思考和收获。'
              : '说明问题背景、已尝试的方法和仍有疑问的地方。'}
          />
        </FormField>

        <FormField
          label="帖子相关教学周（选填）"
          htmlFor="post-week"
          hint="标记帖子涉及本学期的第几周，方便同学了解讨论背景。"
          error={localErrors.teachingWeek ?? fieldError(error, 'teachingWeek')}
        >
          <TextInput
            id="post-week"
            type="number"
            min={1}
            max={30}
            value={teachingWeek}
            invalid={Boolean(localErrors.teachingWeek)}
            onChange={(event) => setTeachingWeek(event.target.value)}
            placeholder="例如：9"
          />
        </FormField>

        <div className="row">
          <Button type="submit" loading={mutation.isPending}>
            {mutation.isPending ? '发布中…' : zone === 'Casual' ? '发布分享' : '发布问题'}
          </Button>
          <Button variant="secondary" onClick={() => navigate(backTo)} disabled={mutation.isPending}>
            取消
          </Button>
        </div>
      </form>
    </div>
  );
}
