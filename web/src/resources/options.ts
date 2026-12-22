import { http } from '@/api/http'
import { loc } from '@/utils/format'
import { i18n } from '@/i18n'

export interface Option { label: string; value: unknown; color?: string }
export type OptionSource = Option[] | string | ((model?: Record<string, any>) => Promise<Option[]>) // eslint-disable-line @typescript-eslint/no-explicit-any

/** Enumerations exposed by the API (serialized as strings). */
export const ENUMS: Record<string, string[]> = {
  Gender: ['Unspecified', 'Male', 'Female', 'Other'],
  MaritalStatus: ['Unspecified', 'Single', 'Married', 'Divorced', 'Widowed'],
  EmploymentType: ['FullTime', 'PartTime', 'Contract', 'Intern', 'Consultant'],
  EmploymentStatus: ['PreHire', 'Probation', 'Active', 'OnNotice', 'Suspended', 'Terminated'],
  ContractType: ['Unlimited', 'Limited', 'Probationary', 'Fixed'],
  DependentRelation: ['Spouse', 'Child', 'Parent', 'Sibling', 'Other'],
  TerminationType: ['Resignation', 'Termination', 'EndOfContract', 'Retirement', 'Death', 'Absconding', 'Redundancy'],
  JobChangeKind: ['Transfer', 'Promotion'],
  SalaryChangeReason: ['Increment', 'Promotion', 'Adjustment', 'Correction', 'Demotion'],
  ProbationAction: ['Confirm', 'Extend'],
  ChecklistKind: ['Onboarding', 'Offboarding'],
  WorkflowStatus: ['Draft', 'Submitted', 'InProgress', 'Approved', 'Rejected', 'Returned', 'Cancelled'],
  WorkflowDecision: ['Approve', 'Reject', 'Return', 'Resubmit', 'Cancel'],
  ApproverType: ['LineManager', 'NthLevelManager', 'FunctionalManager', 'Role', 'UserGroup', 'SpecificUser', 'DepartmentHead', 'PositionManager', 'Initiator'],
  ApprovalMode: ['AnyOne', 'All'],
  SlaBreachAction: ['Notify', 'Escalate', 'AutoApprove', 'AutoReject'],
  LeaveUnit: ['Day', 'Hour'],
  HalfDaySession: ['None', 'FirstHalf', 'SecondHalf'],
  AccrualFrequency: ['AnnualUpfront', 'Monthly', 'Quarterly', 'None'],
  LeaveLedgerEntryType: ['Opening', 'Accrual', 'Taken', 'Adjustment', 'CarryForward', 'Expiry', 'Encashment', 'Reversal'],
  AttendanceStatus: ['Pending', 'Present', 'Late', 'HalfDay', 'Absent', 'OnLeave', 'Holiday', 'WeeklyOff', 'HalfDayLeave'],
  DayOfWeek: ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'],
  PayComponentType: ['Earning', 'Deduction', 'EmployerContribution', 'Information'],
  CalculationMethod: ['Fixed', 'Formula', 'PercentOfComponent', 'Attendance', 'Input'],
  RoundingRule: ['None', 'Nearest', 'Up', 'Down'],
  PayrollRunType: ['Regular', 'OffCycle', 'FinalSettlement', 'Bonus'],
  PayrollRunStatus: ['Draft', 'Calculated', 'InReview', 'Approved', 'Locked', 'Published', 'Cancelled'],
  LoanStatus: ['Requested', 'Active', 'Closed', 'Rejected', 'Cancelled'],
  BankFileFormat: ['Generic', 'WpsSif', 'Neft', 'Bacs', 'Nacha', 'SaudiWps', 'Giro'],
  AssetStatus: ['Available', 'Assigned', 'InMaintenance', 'Disposed', 'Lost', 'Reserved'],
  AssetCondition: ['New', 'Good', 'Fair', 'Poor', 'Damaged'],
  DepreciationMethod: ['None', 'StraightLine', 'DecliningBalance'],
  DisposalMethod: ['Sold', 'Scrapped', 'Donated', 'WrittenOff'],
  AssetMaintenanceAction: ['Start', 'Complete'],
  DataScope: ['Own', 'Team', 'TeamAllLevels', 'Department', 'LegalEntity', 'Country', 'Region', 'Dimension', 'All'],
  CustomFieldType: ['Text', 'TextArea', 'Number', 'Decimal', 'Date', 'Boolean', 'Lookup', 'MultiSelect', 'File', 'Email', 'Phone'],
  NotificationChannel: ['InApp', 'Email', 'Sms', 'Push', 'WhatsApp'],
  SequenceReset: ['Never', 'Yearly', 'Monthly'],
  SettingScope: ['Tenant', 'Country', 'LegalEntity', 'Branch', 'Department', 'Employee'],
  RuleCategory: ['Eligibility', 'Penalty', 'Overtime', 'Payroll', 'Alert', 'Validation', 'Workflow'],
  AnnouncementAudienceType: ['Everyone', 'LegalEntity', 'Department', 'Branch', 'Country'],
  Aggregate: ['None', 'Sum', 'Avg', 'Count', 'CountDistinct', 'Min', 'Max'],
  ReportVisibility: ['Private', 'Shared', 'Published'],
  RosterDayType: ['Work', 'Off', 'OnCall'],
  ShiftSwapStatus: ['AwaitingColleague', 'AwaitingApproval', 'Approved', 'Declined', 'Rejected', 'Cancelled'],
  RuleMode: ['Ignore', 'Warn', 'Block'],
  ExportFormat: ['Excel', 'Csv', 'Pdf'],
  DataSubjectRequestType: ['Export', 'Erasure', 'Rectification'],
  DataSubjectRequestStatus: ['Pending', 'InProgress', 'Completed', 'Rejected'],
  DataSubjectDecision: ['Complete', 'Reject'],
  TenantStatus: ['Onboarding', 'Trial', 'Active', 'PastDue', 'Suspended', 'Cancelled'],
  TenantAdminAction: ['Suspend', 'Reactivate', 'Cancel', 'ExtendTrial'],
  PlanTier: ['Free', 'Basic', 'Pro', 'Enterprise'],
  BillingCycle: ['Monthly', 'Annual'],
  UserAdminAction: ['Activate', 'Deactivate', 'ResetPassword', 'RevokeSessions', 'Unlock', 'ResetMfa', 'GrantAdmin', 'RevokeAdmin'],
  WorkflowSubjectType: ['LeaveRequest', 'AttendanceRegularization', 'PayrollRun', 'EmployeeChange', 'AssetRequest', 'AssetAssignment', 'Onboarding', 'Offboarding', 'LetterRequest', 'ServiceRequest', 'OvertimeRequest', 'LeaveEncashment', 'Loan'],
  JobChangeReason: ['Hire', 'Transfer', 'Promotion', 'Demotion', 'Reorganization', 'Correction', 'Rehire', 'CompanyTransfer'],
  ExportJobStatus: ['Queued', 'Running', 'Completed', 'Failed'],
  SubscriptionStatus: ['Trialing', 'Active', 'PastDue', 'Cancelled', 'Expired'],
  InvoiceStatus: ['Draft', 'Open', 'Paid', 'Void', 'Uncollectible'],
  DimensionItemType: ['Dimension', 'Value', 'Region'],
  GlAccountKind: ['Expense', 'Deduction', 'EmployerLiability', 'NetPayable'],
  GratuityDayBasis: ['Calendar365', 'Month30'],
  TransferServiceMode: ['ContinuousService', 'SettleAndRestart'],
  AssignmentKind: ['Concurrent', 'Secondment'],
  SgShgFund: ['None', 'Cdac', 'Mbmf', 'Sinda', 'Ecf'],
  SgPassType: ['None', 'PermanentResident', 'EmploymentPass', 'SPass', 'WorkPermit'],
  TransferLeaveHandling: ['Carry', 'Encash', 'Forfeit'],
  OrgUnitType: ['LegalEntity', 'Branch', 'Department', 'Team', 'CostCenter', 'Grade', 'Position']
}

export const enumLabel = (enumName: string, value: string) => {
  const key = `enums.${enumName}.${value}`
  return i18n.global.te(key) ? i18n.global.t(key) : value.replace(/([a-z0-9])([A-Z])/g, '$1 $2')
}
export const enumOptions = (name: string): Option[] => (ENUMS[name] ?? []).map(v => ({ value: v, label: enumLabel(name, v) }))

export const CURRENCIES = ['AED', 'INR', 'USD', 'EUR', 'GBP', 'SAR', 'QAR', 'KWD', 'BHD', 'OMR', 'EGP', 'SGD']
export const TIME_ZONES = ['Asia/Dubai', 'Asia/Kolkata', 'Asia/Riyadh', 'Asia/Qatar', 'Asia/Kuwait', 'Asia/Bahrain', 'Asia/Muscat', 'Africa/Cairo', 'Europe/London', 'Asia/Singapore', 'America/New_York', 'UTC']

type Loader = () => Promise<Option[]>
const cache = new Map<string, Promise<Option[]>>()
const pick = <T>(path: string, map: (x: T) => Option, query?: Record<string, unknown>): Loader => async () => (await http.get<T[]>(path, query)).map(map)
type Named = { id: string; code?: string; name: string | Record<string, string> }
const byName = (x: Named): Option => ({ value: x.id, label: x.code ? `${loc(x.name)} (${x.code})` : loc(x.name) })

const loaders: Record<string, Loader> = {
  legalEntities: pick<Named>('/organization/legal-entities', byName),
  branches: pick<Named>('/organization/branches', byName),
  departments: pick<Named>('/organization/departments', byName),
  teams: pick<Named>('/organization/teams', x => ({ value: x.id, label: loc(x.name) })),
  grades: pick<Named>('/organization/grades', byName),
  positions: pick<{ id: string; code: string; title: Record<string, string> }>('/organization/positions', x => ({ value: x.id, label: `${loc(x.title)} (${x.code})` })),
  costCenters: pick<Named>('/organization/cost-centers', byName),
  dimensions: pick<Named>('/organization/dimensions', byName),
  dimensionValues: pick<Named & { dimensionName: Record<string, string> }>('/organization/dimensions/values', x => ({ value: x.id, label: `${loc(x.dimensionName)}: ${loc(x.name)} (${x.code})` })),
  regions: pick<Named>('/organization/regions', byName),
  countries: pick<{ code: string; name: Record<string, string> }>('/organization/countries', x => ({ value: x.code, label: `${loc(x.name)} (${x.code})` })),
  leaveTypes: pick<{ id: string; code: string; name: Record<string, string>; color: string }>('/leave/types', x => ({ value: x.id, label: loc(x.name), color: x.color })),
  myLeaveTypes: pick<{ id: string; code: string; name: Record<string, string>; color: string }>('/leave/types', x => ({ value: x.id, label: loc(x.name), color: x.color }), { forCurrentEmployee: true }),
  holidayCalendars: pick<{ id: string; name: string }>('/leave/holiday-calendars', x => ({ value: x.id, label: x.name })),
  shifts: pick<Named>('/attendance/shifts', byName),
  overtimeRules: pick<{ id: string; name: string }>('/attendance/overtime-rules', x => ({ value: x.id, label: x.name })),
  dutyPosts: pick<Named>('/attendance/duty-posts', byName),
  payComponents: pick<{ code: string; name: Record<string, string> }>('/payroll/components', x => ({ value: x.code, label: `${loc(x.name)} (${x.code})` })),
  assetCategories: pick<Named>('/assets/categories', byName),
  userGroups: pick<Named>('/security/groups', x => ({ value: x.id, label: `${loc(x.name)} (${x.code})` })),
  userGroupCodes: pick<Named>('/security/groups', x => ({ value: x.code, label: `${loc(x.name)} (${x.code})` })),
  requestTypes: pick<Named>('/services/types', byName),
  letterTemplates: pick<{ id: string; name: string }>('/services/letter-templates', x => ({ value: x.id, label: x.name })),
  webhookEvents: async () => (await http.get<string[]>('/integrations/webhooks/events')).map(e => ({ value: e, label: e })),
  permissions: async () => (await http.get<{ actions: { code: string }[] }[]>('/security/permissions')).flatMap(g => g.actions.map(a => ({ value: a.code, label: a.code }))),
  lookupTypes: pick<{ code: string; name: Record<string, string> }>('/config/lookups', x => ({ value: x.code, label: loc(x.name) })),
  currencies: async () => CURRENCIES.map(c => ({ value: c, label: c })),
  timeZones: async () => TIME_ZONES.map(z => ({ value: z, label: z })),
  languages: async () => [{ value: 'en', label: 'English' }, { value: 'ar', label: 'العربية' }],
  modules: async () => ['Core', 'Employees', 'Leave', 'Attendance', 'Payroll', 'Assets', 'Workflow', 'Reports', 'Dashboards', 'Requests', 'Integrations'].map(m => ({ value: m, label: m }))
}

/** Resolves an option source: inline list, "enum:Name", a named loader (cached per session) or a function. */
export async function resolveOptions(source: OptionSource | undefined, model?: Record<string, unknown>): Promise<Option[]> {
  if (!source) return []
  if (Array.isArray(source)) return source
  if (typeof source === 'function') return source(model)
  if (source.startsWith('enum:')) return enumOptions(source.slice(5))
  const loader = source.startsWith('lookup:')
    ? () => http.get<{ code: string; label: string }[]>(`/config/lookups/${source.slice(7)}`).then(r => r.map(o => ({ value: o.code, label: o.label })))
    : loaders[source]
  if (!loader) throw new Error(`Unknown option source '${source}'`)
  if (!cache.has(source)) cache.set(source, loader().catch(e => { cache.delete(source); throw e }))
  return cache.get(source)!
}
/** Drops cached option lists after a save so dropdowns pick up the change. */
export const invalidateOptions = (...sources: string[]) => (sources.length ? sources.forEach(s => cache.delete(s)) : cache.clear())
