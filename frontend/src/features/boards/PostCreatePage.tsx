import { useState, type FormEvent } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { boardsApi } from '../../api/boards';
import type { PostZone } from '../../api/types';
import { Button } from '../../shared/components/Button';
import { FormField, Select, TextArea, TextInput } from '../../shared/components/FormField';
import { PageHeader } from '../../shared/components/PageHeader';
import { errorMessage, fieldError } from '../../shared/lib/errors';
import { ZONE_LABELS } from '../../shared/lib/labels';
import styles from './boards.module.css';

export function PostCreatePage() {
  const { boardId = '' } = useParams();
  const [searchParams] = useSearchParams();
  const initialZone: PostZone = searchParams.get('zone') === 'Casual' ? 'Casual' : 'QnA';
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
      boardsApi.createPost(boardId, {
        title: title.trim(),
        content: content.trim(),
        zone,
        teachingWeek: teachingWeek ? Number(teachingWeek) : null,
      }),
    onSuccess: async (post) => {
      await queryClient.invalidateQueries({ queryKey: ['boardPosts', boardId] });
      navigate(`/posts/${post.id}`, { replace: true });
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

  const backTo = `/boards/${boardId}${initialZone === 'Casual' ? '?zone=Casual' : ''}`;

  return (
    <div className="page">
      <PageHeader
        title="发帖"
        subtitle="选择分区后填写标题和正文，发帖成功后可直接查看和评论。"
        backTo={backTo}
        backLabel="返回板块"
      />

      <form className={`card stack-lg ${styles.formCard}`} onSubmit={handleSubmit} noValidate>
        {error ? (
          <p className="form-error" role="alert">
            {errorMessage(error)}
          </p>
        ) : null}

        <FormField label="分区" htmlFor="post-zone" required>
          <Select id="post-zone" value={zone} onChange={(event) => setZone(event.target.value as PostZone)}>
            {(['QnA', 'Casual'] as PostZone[]).map((item) => (
              <option key={item} value={item}>
                {ZONE_LABELS[item]}
              </option>
            ))}
          </Select>
        </FormField>

        <FormField label="标题" htmlFor="post-title" required error={localErrors.title ?? fieldError(error, 'title')}>
          <TextInput
            id="post-title"
            required
            maxLength={100}
            value={title}
            invalid={Boolean(localErrors.title ?? fieldError(error, 'title'))}
            onChange={(event) => setTitle(event.target.value)}
            placeholder="一句话描述问题或分享"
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
            placeholder="写清楚背景、已经尝试过什么，方便同学和 Genie 理解。"
          />
        </FormField>

        <FormField
          label="教学周"
          htmlFor="post-week"
          hint="选填，1–30。没有可信周次时留空，不做自动填充。"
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
            {mutation.isPending ? '发布中…' : '发布帖子'}
          </Button>
          <Button variant="secondary" onClick={() => navigate(backTo)} disabled={mutation.isPending}>
            取消
          </Button>
        </div>
      </form>
    </div>
  );
}
