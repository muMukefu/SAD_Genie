import { semesterLabel, hasUsableBoard } from '../../shared/lib/weeks';
import { useMemo, useState } from 'react';
import { ConfirmDialog } from '../../shared/components/ConfirmDialog';
import { invalidateCourseData } from './invalidateCourses';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { coursesApi } from '../../api/courses';
import { Badge } from '../../shared/components/Badges';
import { Button, buttonClass } from '../../shared/components/Button';
import { PageHeader } from '../../shared/components/PageHeader';
import { EmptyState, ErrorState, InlineError, LoadingState } from '../../shared/components/States';
import { TextInput } from '../../shared/components/FormField';
import { COURSE_STATUS_LABELS } from '../../shared/lib/labels';
import styles from './courses.module.css';

export function CourseListPage() {
  const [search, setSearch] = useState('');
  const query = useQuery({ queryKey: ['courses'], queryFn: ({ signal }) => coursesApi.list(signal) });

  const courses = useMemo(() => {
    const keyword = search.trim().toLowerCase();
    const items = query.data ?? [];
    if (!keyword) return items;
    return items.filter((course) =>
      [course.name, course.code ?? '', course.teacher ?? '']
        .some((value) => value.toLowerCase().includes(keyword)),
    );
  }, [query.data, search]);

  const client = useQueryClient();
  const [selected, setSelected] = useState<string[] | null>(null);
  const [confirming, setConfirming] = useState(false);
  const chosen = courses.filter((course) => selected?.includes(course.id));
  const batch = useMutation({
    mutationFn: coursesApi.batchUnenroll,
    onSuccess: async () => {
      setSelected(null);
      await invalidateCourseData(client);
    },
    onSettled: () => setConfirming(false),
  });

  return (
    <div className="page">
      <PageHeader
        title="我的课程"
        subtitle="手动建课需核对后确认；确认后自动生成板块并开放发帖。"
        actions={
          <>
            <Link className={buttonClass('secondary', 'sm')} to="/courses/timetable">
              周课表
            </Link>
            <Link className={buttonClass('secondary', 'sm')} to="/courses/import">
              导入课表
            </Link>
            {!!query.data?.length && !selected && (
              <Button variant="secondary" size="sm" onClick={() => { batch.reset(); setSelected([]); }}>
                批量管理
              </Button>
            )}
            <Link className={buttonClass('primary', 'sm')} to="/courses/new">
              手动新建
            </Link>
          </>
        }
      />

      <div className={styles.searchRow}>
        <label className="sr-only" htmlFor="course-search">
          搜索课程
        </label>
        <TextInput
          id="course-search"
          className={styles.searchInput}
          value={search}
          onChange={(event) => { setSearch(event.target.value); if (selected) setSelected([]); }}
          placeholder="搜索名称、代码或教师"
        />
        {search ? (
          <Button variant="ghost" size="sm" onClick={() => { setSearch(''); if (selected) setSelected([]); }}>
            清除
          </Button>
        ) : null}
      </div>

      {selected && (
        <div className="card stack">
          <div className="row-between">
            <label className="row">
              <input type="checkbox" disabled={!courses.length || batch.isPending}
                checked={!!courses.length && chosen.length === courses.length}
                onChange={(event) => setSelected(event.target.checked ? courses.map((item) => item.id) : [])} />
              全选当前结果（已选 {chosen.length} 门）
            </label>
            <div className="row">
              <Button size="sm" variant="secondary" disabled={batch.isPending} onClick={() => setSelected(null)}>取消</Button>
              <Button size="sm" variant="danger" disabled={!chosen.length || batch.isPending} onClick={() => setConfirming(true)}>
                批量退课
              </Button>
            </div>
          </div>
          <p className="small muted">更改搜索条件会清空选择。</p>

        </div>
      )}
      <InlineError error={batch.error} />
      {batch.isSuccess && (
        <p className="card" role="status">
          已退选 {batch.data.deletedCount} 门课程。
          {batch.data.distinctCount > batch.data.deletedCount &&
            `另有 ${batch.data.distinctCount - batch.data.deletedCount} 门未退选，请核对最新列表。`}
        </p>
      )}
      <ConfirmDialog
        open={confirming}
        title={`确认退选 ${chosen.length} 门课程？`}
        description={`${chosen.map((item) => item.name).join('、')}。退课将移除排课和相关提醒。将删除的关联待办：${chosen.flatMap(c => c.linkedTodos ?? []).join("、") || "无"}。公共板块保留。`}
        confirmLabel="确认退课"
        danger
        busy={batch.isPending}
        onCancel={() => setConfirming(false)}
        onConfirm={() => chosen.length && batch.mutate(chosen)}
      />
      {query.isPending ? <LoadingState label="正在加载课程…" /> : null}
      {query.isError ? <ErrorState error={query.error} onRetry={() => void query.refetch()} /> : null}

      {query.isSuccess && query.data.length === 0 ? (
        <EmptyState
          title="还没有课程"
          description="手动创建一门课，或从教务/ICS 导入完整课表。"
          action={
            <div className="row">
              <Link className={buttonClass('primary', 'sm')} to="/courses/new">
                手动新建
              </Link>
              <Link className={buttonClass('secondary', 'sm')} to="/courses/import">
                导入课表
              </Link>
            </div>
          }
        />
      ) : null}

      {query.isSuccess && query.data.length > 0 && courses.length === 0 ? (
        <EmptyState title="没有匹配的课程" description="换一个关键词试试。" />
      ) : null}

      {courses.length > 0 ? (
        <div className="grid-2">
          {courses.map((course) => {
            const boardReady = hasUsableBoard(course);
            return (
              <article key={course.id} className={`card ${styles.courseCard}`}>
                <div className="row-between">
                  {selected ? (
                    <label className={`row ${styles.courseName}`}>
                      <input type="checkbox" checked={selected.includes(course.id)} disabled={batch.isPending}
                        onChange={(event) => setSelected(event.target.checked
                          ? [...selected, course.id] : selected.filter((id) => id !== course.id))} />
                      {course.name}
                    </label>
                  ) : (
                    <Link className={styles.courseName} to={`/courses/${course.id}`}>{course.name}</Link>
                  )}
                  <Badge tone={course.status === 'Confirmed' ? 'success' : 'defense'}>
                    {COURSE_STATUS_LABELS[course.status]}
                  </Badge>
                </div>
                <div className={styles.meta}>
                  <span>{course.academicYear} · {semesterLabel(course.semester)}</span>
                  {course.code ? <span>课程代码 {course.code}</span> : null}
                  {course.teacher ? <span>教师 {course.teacher}</span> : null}
                </div>
                <div className="row">
                  <Link className={buttonClass('secondary', 'sm')} to={`/courses/${course.id}`}>
                    课程详情
                  </Link>
                  {boardReady ? (
                    <Link className={buttonClass('ghost', 'sm')} to={`/boards/${course.boardId}`}>
                      进入板块
                    </Link>
                  ) : (
                    <span className="small muted">确认课程后开放板块</span>
                  )}
                </div>
              </article>
            );
          })}
        </div>
      ) : null}
    </div>
  );
}
