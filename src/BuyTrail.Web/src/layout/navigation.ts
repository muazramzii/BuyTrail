import { Banknote, Building2, ClipboardCheck, FileSearch, FileText, History, LayoutDashboard, PackageCheck, PieChart, Receipt, Settings, ShoppingCart, WalletCards, type LucideIcon } from 'lucide-react'

export interface NavItem { to: string; label: string; icon: LucideIcon; permission?: string; hideFor?: string }

// Grouped by the stage of a purchase. Icons exist so the collapsed sidebar stays readable.
export const navigation: Array<{ label: string; items: NavItem[] }> = [
  {
    label: 'Request',
    items: [
      { to: '/', label: 'Dashboard', icon: LayoutDashboard },
      { to: '/requisitions', label: 'Requests', icon: FileText, permission: 'requisitions.view' },
      { to: '/approvals', label: 'Approvals', icon: ClipboardCheck, permission: 'approvals.decide' },
    ],
  },
  {
    label: 'Source and order',
    items: [
      { to: '/portal/invitations', label: 'Quote invitations', icon: FileSearch, permission: 'quotations.submit' },
      { to: '/rfqs', label: 'RFQs', icon: FileSearch, permission: 'rfqs.view' },
      { to: '/suppliers', label: 'Suppliers', icon: Building2, permission: 'suppliers.view' },
      { to: '/purchase-orders', label: 'Purchase orders', icon: ShoppingCart, permission: 'orders.view' },
      { to: '/receiving', label: 'Receiving', icon: PackageCheck, permission: 'receipts.view' },
    ],
  },
  {
    label: 'Pay',
    items: [
      { to: '/invoices', label: 'Invoices', icon: Receipt, permission: 'invoices.view' },
      { to: '/payments', label: 'Payments', icon: Banknote, permission: 'payments.view' },
    ],
  },
  {
    label: 'Control',
    items: [
      { to: '/budgets', label: 'Budgets', icon: WalletCards, permission: 'budgets.view' },
      { to: '/reports', label: 'Reports', icon: PieChart, permission: 'reports.view' },
      { to: '/audit', label: 'Audit trail', icon: History, permission: 'audit.view' },
      { to: '/admin', label: 'Administration', icon: Settings, permission: 'admin.manage' },
    ],
  },
]
