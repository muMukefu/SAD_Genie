import { semesterLabel } from '../../shared/lib/weeks';
import { useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { coursesApi } from '../../api/courses';
import { Badge } from '../../shared/components/Badges';
import { Button, buttonClass } from '../../shared/components/Button';
import { PageHeader } from '../../shared/components/PageHeader';
import { EmptyState, ErrorState, LoadingState } from '../../shared/components/States';
import { TextInput } from '../../shared/components/FormField';
import { COURSE_STATUS_LABELS } from '../../shared/lib/labels';
import { hasUsableBoard } from '../../shared/lib/weeks';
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
        subtitle="手动建课需核对后确认；确认后自动生成板块并开放发帖。"
        actions={
          <>
            <Link className={buttonClass('secondary', 'sm')} to="/courses/timetable">
              周课表
            </Link>
            <Link className={buttonClass('secondary', 'sm')} to="/courses/import">
              导入课表
            </Link>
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
                  <Link className={styles.courseName} to={`/courses/${course.id}`}>
                    {course.name}
                  </Link>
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
