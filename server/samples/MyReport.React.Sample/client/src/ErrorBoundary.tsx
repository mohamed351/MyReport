import { Component, type ReactNode } from 'react';

/** Shows a page's error instead of a blank screen. */
export class ErrorBoundary extends Component<{ children: ReactNode }, { error: Error | null }> {
  state = { error: null as Error | null };
  static getDerivedStateFromError(error: Error) { return { error }; }
  render() {
    return this.state.error
      ? <main className="page"><h1>Something went wrong</h1><p className="error">{this.state.error.message}</p></main>
      : this.props.children;
  }
}
