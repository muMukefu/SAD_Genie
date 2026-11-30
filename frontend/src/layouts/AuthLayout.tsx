import { Outlet } from 'react-router-dom';
import styles from './layout.module.css';

export function AuthLayout() {
  return (
    <div className={styles.authShell}>
      <Outlet />
    </div>
  );
}
