import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { coursesApi } from '../../api/courses';
import { Badge } from '../../shared/components/Badges';
import { buttonClass } from '../../shared/components/Button';
import { PageHeader } from '../../shared/components/PageHeader';
import { EmptyState, ErrorState, LoadingState } from '../../shared/components/States';
import { formatDateTime } from '../../shared/lib/datetime';
import { IMPORT_STATUS_LABELS } from '../../shared/lib/labels';
import styles from './import.module.css';

function statusTone(status: 'Success' | 'Failed' | 'Partial') {
  if (status === 'Success') return 'success' as const;
  if (status === 'Failed') return 'danger' as const;
  return 'defense' as const;
}

export function ImportHistoryPage() {
  const query = useQuery({
    queryKey: ['importHistory'],
    queryFn: ({ signal }) => coursesApi.importHistory(signal),
  });

  return (
    <div className="page">
      <PageHeader
        title="导入历史"
        subtitle="每次教务或 ICS 导入的结果都会留痕，便于核对重复导入。"
        backTo="/courses"
        backLabel="返回课程列表"
        actions={
          <Link className={buttonClass('secondary', 'sm')} to="/courses/import">
            继续导入
          </Link>
        }
      />

      {query.isPending ? <LoadingState label="正在加载导入历史…" /> : null}
      {query.isError ? <ErrorState error={query.error} onRetry={() => void query.refetch()} /> : null}

      {query.isSuccess && query.data.length === 0 ? (
        <EmptyState
          title="还没有导入记录"
          description="完成一次教务或 ICS 导入后，这里会显示结果。"
          action={
            <Link className={buttonClass('primary', 'sm')} to="/courses/import">
              去导入
            </Link>
          }
        />
      ) : null}

      {query.isSuccess && query.data.length > 0 ? (
        <section className="card">
          {query.data.map((item) => (
            <div key={item.id} className={styles.historyRow}>
              <div className="row-between">
                <span className="strong">
                  {item.source === 'urp' ? '同济教务' : item.source === 'text' ? '粘贴文本' : item.source}
                </span>
                <Badge tone={statusTone(item.status)}>{IMPORT_STATUS_LABELS[item.status]}</Badge>
              </div>
              <div className={styles.historyMeta}>
                <span>{formatDateTime(item.createdAt)}</span>
                <span>处理 {item.importedCount} 门</span>
              </div>
              {item.detail ? <p className="small muted">{item.detail}</p> : null}
            </div>
          ))}
        </section>
      ) : null}
    </div>
  );
}
