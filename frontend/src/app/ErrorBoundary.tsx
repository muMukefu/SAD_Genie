import { Component, type ErrorInfo, type ReactNode } from 'react';

interface Props {
  children: ReactNode;
}

interface State {
  error: Error | null;
}

export class ErrorBoundary extends Component<Props, State> {
  state: State = { error: null };

  static getDerivedStateFromError(error: Error): State {
    return { error };
  }

  componentDidCatch(error: Error, info: ErrorInfo) {
    console.error('页面渲染失败', error, info);
  }

  render() {
    if (this.state.error) {
      return (
        <div className="page" style={{ padding: 24 }}>
          <div className="card stack">
            <h1 className="page-title">页面出错了</h1>
            <p className="muted">{this.state.error.message}</p>
            <button className="card" type="button" onClick={() => window.location.reload()}>
              刷新页面
            </button>
          </div>
        </div>
      );
    }
    return this.props.children;
  }
}
