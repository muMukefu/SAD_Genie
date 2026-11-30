import { Link } from 'react-router-dom';
import styles from '../../layouts/layout.module.css';

export function NotFoundPage() {
  return (
    <div className={styles.authShell}>
      <div className={styles.notFound}>
        <p className="page-title">404</p>
        <p className="muted">没有找到这个页面，可能链接已失效。</p>
        <Link className="card card-tight" to="/home">
          回到首页
        </Link>
      </div>
    </div>
  );
}
