import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import styles from './ui.module.css';

export function PageHeader({
  title,
  subtitle,
  backTo,
  backLabel = '返回',
  actions,
}: {
  title: string;
  subtitle?: string;
  backTo?: string;
  backLabel?: string;
  actions?: ReactNode;
}) {
  return (
    <header className="stack">
      {backTo ? (
        <div>
          <Link className={styles.backLink} to={backTo}>
            <span aria-hidden="true">←</span> {backLabel}
          </Link>
        </div>
      ) : null}
      <div className="page-head">
        <div className="stack" style={{ gap: 4 }}>
          <h1 className="page-title">{title}</h1>
          {subtitle ? <p className="page-subtitle">{subtitle}</p> : null}
        </div>
        {actions ? <div className="row">{actions}</div> : null}
      </div>
    </header>
  );
}
