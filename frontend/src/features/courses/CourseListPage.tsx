import { useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { coursesApi } from '../../api/courses';
import { Button, buttonClass } from '../../shared/components/Button';
import { PageHeader } from '../../shared/components/PageHeader';
import { EmptyState, ErrorState, LoadingState } from '../../shared/components/States';
import { TextInput } from '../../shared/components/FormField';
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

  return (
    <div className="page">
      <PageHeader
        title="我的课程"
        subtitle="课程自动生成课程板块，可进入学习问答与闲聊分享。"
        actions={
          <>
            <Link className={buttonClass('secondary', 'sm')} to="/boards">
              课程板块
            </Link>
            <Link className={buttonClass('primary', 'sm')} to="/courses/new">
              新建课程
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
          onChange={(event) => setSearch(event.target.value)}
          placeholder="在本学期课程中搜索名称、代码或教师"
        />
        {search ? (
          <Button variant="ghost" size="sm" onClick={() => setSearch('')}>
            清除
          </Button>
        ) : null}
      </div>

      {query.isPending ? <LoadingState label="正在加载课程…" /> : null}
      {query.isError ? <ErrorState error={query.error} onRetry={() => void query.refetch()} /> : null}

      {query.isSuccess && query.data.length === 0 ? (
        <EmptyState
          title="还没有课程"
          description="手动创建一门课，系统会自动选课并生成课程板块。"
          action={
            <Link className={buttonClass('primary', 'sm')} to="/courses/new">
              新建课程
            </Link>
          }
        />
      ) : null}

      {query.isSuccess && query.data.length > 0 && courses.length === 0 ? (
        <EmptyState title="没有匹配的课程" description="换一个关键词试试。" />
      ) : null}

      {courses.length > 0 ? (
        <div className="grid-2">
          {courses.map((course) => (
            <article key={course.id} className={`card ${styles.courseCard}`}>
              <div className="row-between">
                <h2 className={styles.courseName}>{course.name}</h2>
                <span className="muted small">
                  {course.academicYear} · {course.semester}
                </span>
              </div>
              <div className={styles.meta}>
                {course.code ? <span>课程代码 {course.code}</span> : null}
                {course.teacher ? <span>教师 {course.teacher}</span> : null}
                {!course.code && !course.teacher ? <span>未填写课程代码与教师</span> : null}
              </div>
              <div className="row">
                <Link className={buttonClass('secondary', 'sm')} to={`/boards/${course.boardId}`}>
                  进入课程板块
                </Link>
              </div>
            </article>
          ))}
        </div>
      ) : null}
    </div>
  );
}
