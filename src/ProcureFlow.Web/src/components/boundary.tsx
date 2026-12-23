import { Component, type ReactNode } from 'react'
import { useLocation } from 'react-router-dom'
import { Button, ButtonLink } from './button'
import { useTitle } from './page'
import { Failure } from './states'

interface Props {
  /** A change here clears the error, so opening another page works again. */
  path?: string
  fallback: (error: unknown) => ReactNode
  children: ReactNode
}

class Boundary extends Component<Props, { caught: { error: unknown } | null }> {
  state = { caught: null as { error: unknown } | null }
  static getDerivedStateFromError = (error: unknown) => ({ caught: { error } })
  componentDidUpdate(previous: Props) {
    if (previous.path !== this.props.path && this.state.caught) this.setState({ caught: null })
  }
  render() {
    return this.state.caught ? this.props.fallback(this.state.caught.error) : this.props.children
  }
}

const reload = () => window.location.reload()

/** A broken page must not take the navigation down with it. */
export const PageBoundary = ({ path, children }: { path: string; children: ReactNode }) => (
  <Boundary path={path} fallback={(error) => <Failure error={error} what="page" retry={reload} />}>{children}</Boundary>
)

/** The last resort, for errors in the menu, the header, sign-in or anything else outside a page. */
export const AppBoundary = ({ children }: { children: ReactNode }) => (
  <Boundary fallback={(error) => <AppFailure error={error} />}>{children}</Boundary>
)

function AppFailure({ error }: { error: unknown }) {
  useTitle('Something went wrong')
  const { pathname } = useLocation()
  return (
    <main className="grid min-h-dvh place-items-center px-4 py-10">
      <div role="alert" className="w-full max-w-lg">
        <p className="mb-6 flex items-center gap-2.5 text-base font-semibold">
          <span aria-hidden className="flex size-8 items-center justify-center rounded-control bg-brand text-[0.8125rem] font-bold text-white">PF</span>ProcureFlow
        </p>
        <h1 className="text-xl font-semibold tracking-tight text-balance md:text-2xl">This screen stopped working</h1>
        <p className="mt-2 text-quiet">Reload the page to continue. Records you saved are not affected, but anything you typed and did not save is lost.</p>
        <div className="mt-5 flex flex-wrap gap-2">
          <Button variant="primary" onClick={reload}>Reload the page</Button>
          {/* A full page load, because the app that would handle the link has stopped. */}
          {pathname !== '/' && <ButtonLink to="/" reloadDocument>Back to the dashboard</ButtonLink>}
        </div>
        <p className="mt-6 border-t border-line pt-4 text-[0.8125rem] text-quiet">If it happens again, send this error to your administrator:</p>
        <p className="mt-1 text-[0.8125rem] [overflow-wrap:anywhere]">{error instanceof Error ? `${error.name}: ${error.message}` : String(error)}</p>
      </div>
    </main>
  )
}
