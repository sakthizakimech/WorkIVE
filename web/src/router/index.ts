import { createRouter, createWebHistory, type RouteRecordRaw } from 'vue-router'
import { reportError } from '@/utils/errorReporter'
import { useSession } from '@/stores/session'
import { P } from '@/utils/permissions'

declare module 'vue-router' {
  interface RouteMeta {
    public?: boolean
    title?: string
    /** Any of these permissions grants access. */
    permission?: string[]
    platform?: boolean
    /** Self-service screen that needs the signed-in user to be linked to an employee record. */
    employee?: boolean
    resource?: string
    tabs?: { label: string; resource?: string; component?: string }[]
  }
}

const views = import.meta.glob('../views/**/*.vue')
/** Lazy-loads a view by its path under src/views (one chunk per screen). */
const v = (path: string) => {
  const loader = views[`../views/${path}.vue`]
  if (!loader) throw new Error(`Unknown view: ${path}`)
  return loader
}
const resource = (path: string, key: string, title: string, permission?: string[]): RouteRecordRaw =>
  ({ path, component: v('ResourceView'), meta: { resource: key, title, permission } })
const tabs = (path: string, title: string, items: { label: string; resource?: string; component?: string }[], permission?: string[]): RouteRecordRaw =>
  ({ path, component: v('TabsView'), meta: { title, tabs: items, permission } })

const appRoutes: RouteRecordRaw[] = [
  { path: '', component: v('HomeView'), meta: { title: 'nav.home' } },
  { path: 'notifications', component: v('NotificationsView'), meta: { title: 'nav.notifications' } },
  { path: 'approvals', component: v('ApprovalsView'), meta: { title: 'nav.approvals' } },

  // Self-service
  { path: 'me/profile', component: v('me/ProfileView'), meta: { title: 'nav.myProfile' } },
  { path: 'me/leave', component: v('me/MyLeaveView'), meta: { title: 'nav.myLeave', employee: true } },
  { path: 'me/attendance', component: v('me/MyAttendanceView'), meta: { title: 'nav.myAttendance', employee: true } },
  { path: 'me/roster', component: v('me/MyRosterView'), meta: { title: 'nav.myRoster' } },
  { path: 'me/payslips', component: v('me/MyPayslipsView'), meta: { title: 'nav.myPayslips', employee: true } },
  { path: 'me/payslips/:id', component: v('payroll/PayslipView'), meta: { title: 'nav.payslip' } },
  { path: 'me/requests', component: v('me/MyRequestsView'), meta: { title: 'nav.myRequests', employee: true } },
  { path: 'me/assets', component: v('me/MyAssetsView'), meta: { title: 'nav.myAssets', employee: true } },
  { path: 'me/tax', component: v('me/MyTaxView'), meta: { title: 'nav.myTax', employee: true } },
  { path: 'me/documents', component: v('me/MyDocumentsView'), meta: { title: 'nav.myDocuments' } },
  { path: 'me/privacy', component: v('me/MyPrivacyView'), meta: { title: 'nav.myPrivacy', employee: true } },

  // People
  { path: 'employees', component: v('employees/EmployeeListView'), meta: { title: 'nav.employees', permission: [P.Employees.View] } },
  { path: 'employees/new', component: v('employees/HireView'), meta: { title: 'employees.hire', permission: [P.Employees.Create] } },
  { path: 'employees/changes', component: v('employees/ChangeRequestsView'), meta: { title: 'nav.changeRequests', permission: [P.Employees.ChangeApprove, P.Employees.View] } },
  { path: 'employees/import', component: v('employees/EmployeeImportView'), meta: { title: 'nav.employeeImport', permission: [P.Employees.Import] } },
  { path: 'employees/fte-by-company', component: v('employees/FteByCompanyView'), meta: { title: 'nav.fteByCompany', permission: [P.Employees.View] } },
  { path: 'employees/:id', component: v('employees/EmployeeDetailView'), meta: { title: 'nav.employees', permission: [P.Employees.View] } },
  { path: 'organization', component: v('organization/OrganizationView'), meta: { title: 'nav.organization', permission: [P.Organization.View] } },

  // Leave
  { path: 'leave/requests', component: v('leave/LeaveRequestsView'), meta: { title: 'nav.leaveRequests', permission: [P.Leave.RequestView, P.Leave.RequestApprove] } },
  { path: 'leave/calendar', component: v('leave/LeaveCalendarView'), meta: { title: 'nav.leaveCalendar' } },
  { path: 'leave/balances', component: v('leave/LeaveBalancesView'), meta: { title: 'nav.leaveBalances', permission: [P.Leave.BalanceView, P.Leave.BalanceAdjust] } },
  tabs('leave/types', 'nav.leaveTypes', [{ label: 'leave.types', resource: 'leaveTypes' }, { label: 'leave.policies', resource: 'leavePolicies' }, { label: 'leave.jobs', component: 'leave/LeaveJobsPanel' }], [P.Leave.TypeManage, P.Leave.PolicyManage]),
  { path: 'leave/holidays', component: v('leave/HolidaysView'), meta: { title: 'nav.holidays', permission: [P.Leave.HolidayManage] } },

  // Attendance
  { path: 'attendance/records', component: v('attendance/AttendanceRegisterView'), meta: { title: 'nav.attendanceRecords', permission: [P.Attendance.View] } },
  { path: 'attendance/regularizations', component: v('attendance/RegularizationsView'), meta: { title: 'nav.regularizations' } },
  { path: 'attendance/timesheets', component: v('attendance/TimesheetsView'), meta: { title: 'nav.timesheets' } },
  tabs('attendance/roster-setup', 'nav.rosterSetup', [{ label: 'attendance.board.rotations', component: 'attendance/RosterPatternsPanel' }, { label: 'attendance.board.posts', resource: 'dutyPosts' }, { label: 'attendance.board.staffing', resource: 'staffingRules' }], [P.Attendance.ShiftManage]),
  tabs('attendance/shifts', 'nav.shifts', [{ label: 'attendance.shifts', resource: 'shifts' }, { label: 'attendance.overtimeRules', resource: 'overtimeRules' }, { label: 'attendance.devices', component: 'attendance/DevicesPanel' }], [P.Attendance.ShiftManage]),
  { path: 'attendance/roster', component: v('attendance/RosterView'), meta: { title: 'nav.roster', permission: [P.Attendance.RosterManage, P.Attendance.View] } },

  // Payroll
  { path: 'payroll/runs', component: v('payroll/PayrollRunsView'), meta: { title: 'nav.payrollRuns', permission: [P.Payroll.View] } },
  { path: 'payroll/runs/:id', component: v('payroll/PayrollRunDetailView'), meta: { title: 'nav.payrollRuns', permission: [P.Payroll.View] } },
  { path: 'payroll/payslips/:id', component: v('payroll/PayslipView'), meta: { title: 'nav.payslip', permission: [P.Payroll.View] } },
  { path: 'payroll/adjustments', component: v('payroll/AdjustmentsView'), meta: { title: 'nav.adjustments', permission: [P.Payroll.AdjustmentManage, P.Payroll.View] } },
  resource('payroll/loans', 'loans', 'nav.loans', [P.Payroll.LoanManage, P.Payroll.View]),
  resource('payroll/gl-mappings', 'glMappings', 'nav.glMappings', [P.Payroll.ComponentManage, P.Payroll.Export]),
  resource('payroll/gratuity-rules', 'gratuityRules', 'nav.gratuityRules', [P.Payroll.ComponentManage, P.Payroll.SettlementManage]),
  { path: 'payroll/gratuity-openings', component: v('payroll/GratuityOpeningsView'), meta: { title: 'nav.gratuityOpenings', permission: [P.Payroll.SettlementManage] } },
  { path: 'payroll/provisions', component: v('payroll/ProvisionsView'), meta: { title: 'nav.provisions', permission: [P.Payroll.Run, P.Payroll.View] } },
  { path: 'payroll/recharges', component: v('payroll/RechargesView'), meta: { title: 'nav.recharges', permission: [P.Payroll.View] } },
  resource('payroll/statutory-rules', 'statutoryRules', 'nav.statutoryRules', [P.Payroll.ComponentManage]),
  { path: 'payroll/year-end', component: v('payroll/YearEndView'), meta: { title: 'nav.yearEnd', permission: [P.Payroll.View] } },
  { path: 'payroll/tax-profiles', component: v('payroll/TaxProfilesView'), meta: { title: 'nav.taxProfiles', permission: [P.Payroll.TaxProfileManage] } },
  { path: 'payroll/settlements', component: v('payroll/SettlementsView'), meta: { title: 'nav.settlements', permission: [P.Payroll.SettlementManage] } },
  { path: 'payroll/components', component: v('payroll/ComponentsView'), meta: { title: 'nav.payComponents', permission: [P.Payroll.ComponentManage] } },
  { path: 'payroll/structures', component: v('payroll/StructuresView'), meta: { title: 'nav.salaryStructures', permission: [P.Payroll.StructureManage] } },

  // Assets
  { path: 'assets', component: v('assets/AssetListView'), meta: { title: 'nav.assets', permission: [P.Assets.View] } },
  resource('assets/requests', 'assetRequests', 'nav.assetRequests', [P.Assets.View, P.Assets.RequestApprove, P.Assets.Assign]),
  resource('assets/categories', 'assetCategories', 'nav.assetCategories', [P.Assets.CategoryManage]),
  { path: 'assets/:id', component: v('assets/AssetDetailView'), meta: { title: 'nav.assets', permission: [P.Assets.View] } },

  // Service desk
  { path: 'services/requests', component: v('services/ServiceRequestsView'), meta: { title: 'nav.serviceRequests' } },
  { path: 'services/letters', component: v('services/LettersView'), meta: { title: 'nav.letters' } },
  resource('services/types', 'requestTypes', 'nav.requestTypes', [P.Settings.FormManage]),

  // Analytics
  { path: 'dashboards', component: v('dashboards/DashboardsView'), meta: { title: 'nav.dashboards', permission: [P.Dashboards.View] } },
  { path: 'dashboards/:code', component: v('dashboards/DashboardView'), meta: { title: 'nav.dashboards', permission: [P.Dashboards.View] } },
  { path: 'reports', component: v('reports/ReportCatalogView'), meta: { title: 'nav.reports', permission: [P.Reports.View] } },
  { path: 'reports/builder', component: v('reports/ReportBuilderView'), meta: { title: 'nav.reportBuilder', permission: [P.Reports.Build] } },
  { path: 'reports/builder/:id', component: v('reports/ReportBuilderView'), meta: { title: 'nav.reportBuilder', permission: [P.Reports.Build] } },
  { path: 'reports/:id', component: v('reports/ReportRunView'), meta: { title: 'nav.reports', permission: [P.Reports.View] } },

  // Administration
  { path: 'admin/users', component: v('admin/UsersView'), meta: { title: 'nav.users', permission: [P.Security.UsersView, P.Security.UsersManage] } },
  { path: 'admin/groups', component: v('admin/GroupsView'), meta: { title: 'nav.groups', permission: [P.Security.GroupsManage] } },
  { path: 'admin/groups/:id', component: v('admin/GroupDetailView'), meta: { title: 'nav.groups', permission: [P.Security.GroupsManage] } },
  { path: 'admin/security', component: v('admin/SecurityView'), meta: { title: 'nav.security', permission: [P.Security.PoliciesManage, P.Security.AuditView] } },
  { path: 'admin/settings', component: v('admin/SettingsView'), meta: { title: 'nav.settings', permission: [P.Settings.View, P.Settings.Manage] } },
  { path: 'admin/workflows', component: v('admin/WorkflowsView'), meta: { title: 'nav.workflows', permission: [P.Workflow.Design] } },
  { path: 'admin/workflows/:id', component: v('admin/WorkflowDesignerView'), meta: { title: 'nav.workflows', permission: [P.Workflow.Design] } },
  { path: 'admin/forms', component: v('admin/FormsView'), meta: { title: 'nav.forms', permission: [P.Settings.FormManage, P.Organization.CustomFieldsManage] } },
  { path: 'admin/lookups', component: v('admin/LookupsView'), meta: { title: 'nav.lookups', permission: [P.Settings.LookupManage] } },
  { path: 'admin/menus', component: v('admin/MenusView'), meta: { title: 'nav.menus', permission: [P.Settings.MenuManage] } },
  tabs('admin/templates', 'nav.templates', [{ label: 'admin.notificationTemplates', resource: 'notificationTemplates' }, { label: 'admin.documentTemplates', resource: 'documentTemplates' }, { label: 'admin.translations', component: 'admin/TranslationsPanel' }], [P.Settings.TemplateManage]),
  resource('admin/sequences', 'sequences', 'nav.sequences', [P.Settings.SequenceManage]),
  { path: 'admin/rules', component: v('admin/RulesView'), meta: { title: 'nav.rules', permission: [P.Settings.RuleManage] } },
  { path: 'admin/branding', component: v('admin/BrandingView'), meta: { title: 'nav.branding', permission: [P.Settings.BrandingManage] } },
  resource('admin/announcements', 'announcements', 'nav.announcements', [P.Tenant.Announcements]),
  { path: 'admin/audit', component: v('admin/AuditView'), meta: { title: 'nav.audit', permission: [P.Security.AuditView] } },
  { path: 'admin/api-keys', component: v('admin/ApiKeysView'), meta: { title: 'nav.apiKeys', permission: [P.Security.ApiKeysManage] } },
  { path: 'admin/webhooks', component: v('admin/WebhooksView'), meta: { title: 'nav.webhooks', permission: [P.Tenant.Webhooks] } },
  resource('admin/privacy', 'privacyRequests', 'nav.privacyRequests', [P.Tenant.Privacy]),
  { path: 'admin/billing', component: v('admin/BillingView'), meta: { title: 'nav.billing', permission: [P.Tenant.Billing] } },
  { path: 'admin/company', component: v('admin/CompanyView'), meta: { title: 'nav.company', permission: [P.Tenant.Manage, P.Settings.Import] } },

  // Platform (SaaS operator)
  { path: 'platform/tenants', component: v('platform/TenantsView'), meta: { title: 'nav.tenants', platform: true } },
  { path: 'platform/tenants/:id', component: v('platform/TenantDetailView'), meta: { title: 'nav.tenants', platform: true } },
  { path: 'platform/plans', component: v('ResourceView'), meta: { resource: 'plans', title: 'nav.plans', platform: true } },
  { path: 'platform/metrics', component: v('platform/MetricsView'), meta: { title: 'nav.metrics', platform: true } }
]

export const router = createRouter({
  history: createWebHistory(),
  scrollBehavior: (_to, _from, saved) => saved ?? { top: 0 },
  routes: [
    {
      // Not '/': that path belongs to the app layout below, and a second '/' parent would capture it and render empty.
      path: '/auth',
      redirect: '/login',
      component: () => import('@/layouts/AuthLayout.vue'),
      children: [
        { path: '/login', component: v('auth/LoginView'), meta: { public: true, title: 'auth.signIn' } },
        { path: '/forgot-password', component: v('auth/ForgotPasswordView'), meta: { public: true, title: 'auth.forgotPassword' } },
        { path: '/reset-password', component: v('auth/ResetPasswordView'), meta: { public: true, title: 'auth.resetPassword' } },
        { path: '/signup', component: v('auth/SignupView'), meta: { public: true, title: 'auth.signUp' } }
      ]
    },
    { path: '/', component: () => import('@/layouts/AppLayout.vue'), children: appRoutes },
    { path: '/:pathMatch(.*)*', component: v('NotFoundView'), meta: { public: true, title: 'common.notFound' } }
  ]
})

// A page left open across a release can ask for code files that no longer exist; load the new version instead of
// showing a blank screen (at most once per minute, so a real outage cannot cause a reload loop).
router.onError((error, to) => {
  const missingChunk = /dynamically imported module|Importing a module script failed|error loading dynamically imported|Failed to fetch/i.test(String(error?.message ?? error))
  const last = Number(sessionStorage.getItem('hcm.chunkReload') ?? 0)
  if (missingChunk && Date.now() - last > 60_000) {
    sessionStorage.setItem('hcm.chunkReload', String(Date.now()))
    window.location.assign(to.fullPath)
  } else reportError(error, 'router')
})

router.beforeEach(async to => {
  const session = useSession()
  await session.bootstrap()
  if (to.meta.public) {
    if (session.isAuthenticated && to.path === '/login') return session.platformOnly ? '/platform/tenants' : '/'
    return true
  }
  if (!session.isAuthenticated) return { path: '/login', query: to.fullPath !== '/' ? { redirect: to.fullPath } : undefined }
  if (to.meta.platform && !session.me?.isPlatformAdmin) return '/'
  // Without an organization only the platform pages and the user's own profile (password, MFA) work.
  if (session.platformOnly && !to.meta.platform && to.path !== '/me/profile') return '/platform/tenants'
  if (to.meta.permission?.length && !session.can(...to.meta.permission)) return { path: '/', query: { denied: '1' } }
  return true
})
