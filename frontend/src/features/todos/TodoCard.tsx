import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import type { TodoResponse } from '../../api/types';
import { formatDateTime, isOverdue } from '../../shared/lib/datetime';
import { PriorityBadge, ScopeBadge, TodoStatusBadge, TodoTypeBadge } from '../../shared/components/Badges';
import styles from './todos.module.css';

export function TodoCard({ todo, actions }: { todo: TodoResponse; actions?: ReactNode }) {
  const anchor = todo.dueTime ?? todo.startTime;
  const overdue = todo.status === 'Published' && isOverdue(todo.dueTime);

  return (
    <article className={styles.card}>
      <div className="row">
        <TodoTypeBadge type={todo.type} />
        <TodoStatusBadge status={todo.status} />
        <PriorityBadge priority={todo.priority} />
        <ScopeBadge scope={todo.scope} />
      </div>
      <div className={styles.titleRow}>
        <Link className={styles.title} to={`/todos/${todo.id}`}>
          {todo.title}
        </Link>
      </div>
      <div className={styles.meta}>
        <span className={overdue ? styles.overdue : undefined}>
          {todo.dueTime ? `截止 ${formatDateTime(todo.dueTime)}` : `开始 ${formatDateTime(todo.startTime)}`}
          {overdue ? '（已逾期）' : ''}
        </span>
        {todo.endTime ? <span>结束 {formatDateTime(todo.endTime)}</span> : null}
        {todo.courseName ? <span>{todo.courseName}</span> : null}
        {todo.location ? <span>{todo.location}</span> : null}
        {!anchor ? <span>未设置时间</span> : null}
      </div>
      {actions ? <div className={styles.actions}>{actions}</div> : null}
    </article>
  );
}
