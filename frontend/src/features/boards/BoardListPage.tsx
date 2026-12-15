import { semesterLabel } from '../../shared/lib/weeks';
import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { coursesApi } from '../../api/courses';
import { Badge } from '../../shared/components/Badges';
import { buttonClass } from '../../shared/components/Button';
import { PageHeader } from '../../shared/components/PageHeader';
import { EmptyState, ErrorState, LoadingState } from '../../shared/components/States';
import { COURSE_STATUS_LABELS } from '../../shared/lib/labels';
import { hasUsableBoard } from '../../shared/lib/weeks';
import styles from './boards.module.css';

export function BoardListPage() {
  const query = useQuery({ queryKey: ['courses'], queryFn: ({ signal }) => coursesApi.list(signal) });

  return (
    <div className="page">
      <PageHeader
        title="课程板块"
        subtitle="每个已加入课程自动拥有一个板块，分学习问答与闲聊分享。"
        backTo="/home"
        backLabel="返回首页"
      />

      {query.isPending ? <LoadingState label="正在加载课程板块…" /> : null}
      {query.isError ? <ErrorState error={query.error} onRetry={() => void query.refetch()} /> : null}

      {query.isSuccess && query.data.length === 0 ? (
        <EmptyState
          title="还没有可用的课程板块"
          description="创建或加入课程后会自动生成板块。"
          action={
            <Link className={buttonClass('primary', 'sm')} to="/courses/new">
              新建课程
            </Link>
          }
        />
      ) : null}

      {query.isSuccess && query.data.length > 0 ? (
        <div className="grid-2">
          {query.data.map((course) => {
            const boardReady = hasUsableBoard(course);
            return (
              <article key={course.id} className={`card ${styles.boardCard}`}>
                <div className="row-between">
                  <h2 className="section-title">{course.name}</h2>
                  <Badge tone={course.status === 'Confirmed' ? 'success' : 'defense'}>
                    {COURSE_STATUS_LABELS[course.status]}
                  </Badge>
                </div>
                <p className="small muted">
                  {course.academicYear} · {semesterLabel(course.semester)}
                  {course.teacher ? ` · ${course.teacher}` : ''}
                </p>
                <div className="row">
                  {boardReady ? (
                    <>
                      <Link className={buttonClass('secondary', 'sm')} to={`/boards/${course.boardId}`}>
                        进入板块
                      </Link>
                      <Link className={buttonClass('ghost', 'sm')} to={`/boards/${course.boardId}/new?zone=QnA`}>
                        发学习问答
                      </Link>
                    </>
                  ) : (
                    <>
                      <span className="small muted">课程待确认，暂无板块</span>
                      <Link className={buttonClass('ghost', 'sm')} to={`/courses/${course.id}`}>
                        去确认
                      </Link>
                    </>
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
