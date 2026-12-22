import { Component, lazy, type ReactNode } from 'react'
import { Route, Routes, useLocation } from 'react-router-dom'
import { Allow, RequireSignIn } from '@/auth/auth'
import { ButtonLink } from '@/components/button'
import { Empty, Failure } from '@/components/states'
import { LoginPage } from '@/features/account/login'
import { Shell } from '@/layout/shell'


const Dashboard = lazy(() => import('@/features/dashboard/dashboard'))
const ChangePassword = lazy(() => import('@/features/account/change-password'))
const Notifications = lazy(() => import('@/features/account/notifications'))
const RequisitionList = lazy(() => import('@/features/requisitions/list'))
const RequisitionForm = lazy(() => import('@/features/requisitions/form'))
const RequisitionDetail = lazy(() => import('@/features/requisitions/detail'))
const Approvals = lazy(() => import('@/features/approvals/inbox'))
const Budgets = lazy(() => import('@/features/budgets/list'))
const BudgetLedger = lazy(() => import('@/features/budgets/ledger'))

/** A broken page must not take the navigation down with it. */
class PageBoundary extends Component<{ path: string; children: ReactNode }, { error: unknown }> {
  state = { error: null as unknown }
  static getDerivedStateFromError = (error: unknown) => ({ error })
  componentDidUpdate(previous: { path: string }) {
    if (previous.path !== this.props.path && this.state.error) this.setState({ error: null })
  }
  render() {
    return this.state.error ? <Failure error={this.state.error} what="page" retry={() => window.location.reload()} /> : this.props.children
  }
}

const NotFound = () => (
  <Empty title="There is no page at this address" action={<ButtonLink to="/">Back to the dashboard</ButtonLink>}>Check the address, or open the page from the menu.</Empty>
)

export function App() {
  const { pathname } = useLocation()
  const allow = (permission: string, element: ReactNode) => <Allow permission={permission}><PageBoundary path={pathname}>{element}</PageBoundary></Allow>

  return (
    <Routes>
      <Route path="/login" element={<LoginPage />} />
      <Route element={<RequireSignIn><Shell /></RequireSignIn>}>
        <Route index element={<PageBoundary path={pathname}><Dashboard /></PageBoundary>} />
        <Route path="change-password" element={<ChangePassword />} />
        <Route path="notifications" element={<Notifications />} />

        <Route path="requisitions" element={allow('requisitions.view', <RequisitionList />)} />
        <Route path="requisitions/new" element={allow('requisitions.create', <RequisitionForm />)} />
        <Route path="requisitions/:id" element={allow('requisitions.view', <RequisitionDetail />)} />
        <Route path="requisitions/:id/edit" element={allow('requisitions.create', <RequisitionForm />)} />
        <Route path="approvals" element={allow('approvals.decide', <Approvals />)} />
        <Route path="budgets" element={allow('budgets.view', <Budgets />)} />
        <Route path="budgets/:id" element={allow('budgets.view', <BudgetLedger />)} />



        <Route path="*" element={<NotFound />} />
      </Route>
    </Routes>
  )
}
