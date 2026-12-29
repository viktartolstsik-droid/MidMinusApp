import { Component, type ReactNode } from 'react'

/** Keeps the page usable when the chart code cannot be loaded, for example after a redeploy. */
export class ChartBoundary extends Component<{ children: ReactNode }, { failed: boolean }> {
  state = { failed: false }

  static getDerivedStateFromError() {
    return { failed: true }
  }

  render() {
    if (!this.state.failed) {
      return this.props.children
    }
    return (
      <section>
        <p className="status error" role="alert">
          Could not open the charts. Reload the page to try again.
        </p>
      </section>
    )
  }
}
