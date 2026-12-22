// Shapes returned by the HCM API (camelCase JSON). Only fields the UI uses are listed.
export type Guid = string
export type LocalizedText = Record<string, string>
export type WorkflowStatus = 'Draft' | 'Submitted' | 'InProgress' | 'Approved' | 'Rejected' | 'Returned' | 'Cancelled'

export interface PagedResult<T> { items: T[]; total: number; page: number; pageSize: number; totalPages: number }
export interface CursorPage<T> { items: T[]; nextCursor: string | null; hasMore: boolean }

export interface MenuNode { id: Guid; key: string; label: string; icon: string; accentColor: string | null; route: string | null; order: number; showInMobileTabBar: boolean; children: MenuNode[] }
export interface Branding { logoUrl: string | null; primaryColor: string; accentColor: string; sidebarColor: string; loginBackgroundUrl: string | null; loginTagline: string | null; theme: string }
export interface Me {
  userId: Guid; email: string; displayName: string; employeeId: Guid | null; culture: string; timeZone: string
  isTenantAdmin: boolean; isPlatformAdmin: boolean; tenantId: Guid | null; tenantName: string | null; planCode: string | null
  permissions: string[]; modules: string[]; features: string[]; menu: MenuNode[]; branding: Branding | null; unmaskedFields: string[]
}
export interface TenantChoice { tenantId: Guid; name: string; subdomain: string }
export interface LoginResult {
  succeeded: boolean; tokens: { accessToken: string; accessTokenExpiresAt: string } | null; requiresMfa: boolean; mfaChallengeToken: string | null
  mustChangePassword: boolean; error: string | null; tenants: TenantChoice[] | null
}
export interface PublicTenantInfo { name: string; subdomain: string; branding: Branding; defaultCulture: string; ssoEnabled: boolean }

export interface EmployeeLite { id: Guid; employeeNumber: string; displayName: string; jobTitle: string; photoUrl: string | null; departmentId: Guid; userId: Guid | null }
export interface EmployeeListItem extends EmployeeLite {
  workEmail: string; mobilePhone: string | null; status: string; hireDate: string; legalEntityId: Guid; legalEntityName: string | null
  departmentName: string | null; branchId: Guid | null; branchName: string | null; managerId: Guid | null; managerName: string | null; countryCode: string
}
export interface LeaveType { id: Guid; code: string; name: LocalizedText; color: string; isPaid: boolean; unit: 'Day' | 'Hour'; allowHalfDay: boolean; minNoticeDays: number; isBalanceTracked: boolean; isActive: boolean; requireAttachmentAfterDays: number | null }
export interface LeaveBalance { leaveTypeId: Guid; code: string; name: string; color: string; isPaid: boolean; unit: string; opening: number; accrued: number; taken: number; adjusted: number; pending: number; available: number; entitlement: number; isBalanceTracked: boolean }
export interface LeaveRequest {
  id: Guid; employeeId: Guid; employeeName: string; employeePhoto: string | null; leaveTypeId: Guid; leaveTypeName: string; color: string
  startDate: string; endDate: string; startSession: string; endSession: string; days: number; reason: string | null; status: WorkflowStatus
  workflowInstanceId: Guid | null; submittedAt: string | null; attachmentFileId: Guid | null
}
export interface LeavePreview { days: number; available: number; sufficient: boolean; warnings: string[] }
export interface Holiday { id: Guid; date: string; name: LocalizedText; isOptional: boolean; isHalfDay: boolean }

export interface Punch { id: Guid; timestampUtc: string; type: 'In' | 'Out'; source: string; withinGeofence: boolean | null }
export interface AttendanceDay {
  id: Guid | null; employeeId: Guid; employeeName: string | null; workDate: string; shiftName: string | null; firstInUtc: string | null; lastOutUtc: string | null
  workedMinutes: number; lateMinutes: number; earlyOutMinutes: number; overtimeMinutes: number; approvedOvertimeMinutes: number; status: string
  isRegularized: boolean; isLocked: boolean; hasGeofenceViolation: boolean; punches: Punch[]
}
export interface TodayStatus {
  workDate: string; timeZone: string; isCheckedIn: boolean; firstInUtc: string | null; lastOutUtc: string | null; workedMinutes: number
  shiftName: string | null; shiftStart: string | null; shiftEnd: string | null; geofence: { latitude: number; longitude: number; radiusMeters: number } | null
  requireSelfie: boolean; enforceGeofence: boolean; mobileEnabled: boolean; webEnabled: boolean; punches: Punch[]
}

export interface InboxItem {
  instanceId: Guid; taskId: Guid; subjectType: string; subjectId: Guid; title: string; summary: string | null; initiatorName: string | null
  submittedAt: string; stepName: string; sequence: number; totalSequences: number; dueAt: string | null; isOverdue: boolean; requireComment: boolean
}
export interface WorkflowInstance {
  id: Guid; subjectType: string; subjectId: Guid; title: string; summary: string | null; status: WorkflowStatus; currentSequence: number; totalSequences: number
  submittedAt: string; completedAt: string | null; tasks: { id: Guid; sequence: number; stepName: string; assigneeName: string | null; status: string; dueAt: string | null; actedAt: string | null; comment: string | null }[]
  history: { action: string; userName: string | null; comment: string | null; sequence: number | null; at: string }[]
  canAct: boolean; canCancel: boolean; canResubmit: boolean
}
export interface WorkflowSummary { id: Guid; subjectType: string; subjectId: Guid; title: string; summary: string | null; status: WorkflowStatus; submittedAt: string; completedAt: string | null; currentSequence: number; totalSequences: number }

export interface Notification { id: Guid; eventCode: string; title: string; body: string; link: string | null; isRead: boolean; createdAt: string }
export interface Announcement { id: Guid; title: string; body: string; publishAt: string; expiresAt: string | null; isPinned: boolean }

export interface Widget { id: Guid; type: string; title: LocalizedText; datasetCode: string | null; config: Record<string, unknown> | null; x: number; y: number; w: number; h: number }
export interface Dashboard { id: Guid; code: string; name: LocalizedText; isPersonal: boolean; isPublished: boolean; isSystem: boolean; audience: string[]; priority: number; globalFilters: unknown; widgets: Widget[] }
export interface ReportColumnMeta { key: string; label: string; dataType: string; format: string | null; masked: boolean }
export interface WidgetData { kind: string; value: number | null; previousValue: number | null; unit: string | null; labels: string[]; series: { name: string; data: number[] }[]; columns: ReportColumnMeta[]; rows: Record<string, unknown>[]; link: string | null }
export interface ReportResult { columns: ReportColumnMeta[]; rows: Record<string, unknown>[]; totalRows: number; hasMore: boolean; totals: Record<string, unknown> | null }

export interface PayrollRun {
  id: Guid; legalEntityId: Guid; legalEntityName: string; year: number; month: number; runType: string; periodStart: string; periodEnd: string; payDate: string
  currency: string; runStatus: string; approvalStatus: WorkflowStatus; workflowInstanceId: Guid | null; employeeCount: number; totalGross: number
  totalDeductions: number; totalNet: number; totalEmployerCost: number; calculatedAt: string | null; lockedAt: string | null; publishedAt: string | null; notes: string | null
}
export interface Payslip {
  id: Guid; payrollRunId: Guid; year: number; month: number; periodStart: string; periodEnd: string; payDate: string; employeeId: Guid; employeeNumber: string
  employeeName: string; currency: string; workingDays: number; paidDays: number; lopDays: number; overtimeHours: number; grossEarnings: number; totalDeductions: number
  employerContributions: number; netPay: number; bankName: string | null; bankAccountMasked: string | null; lines: { code: string; name: string; type: string; amount: number; note: string | null }[]; warnings: string | null
}

export type IndiaTaxRegime = 'New' | 'Old'
export type UsFilingStatus = 'Single' | 'MarriedJointly' | 'HeadOfHousehold'
export type TaxDeclarationStatus = 'Draft' | 'Submitted' | 'Verified' | 'Rejected'
export interface TaxProfile {
  id: Guid | null; employeeId: Guid; employeeNumber: string; employeeName: string; countryCode: string; taxYear: number; taxYearLabel: string
  ukTaxCode: string | null; ukStudentLoanPlans: string[]
  indiaRegime: IndiaTaxRegime; indiaDeclarations: Record<string, number>; declarationStatus: TaxDeclarationStatus; reviewNote: string | null
  submittedAt: string | null; reviewedAt: string | null
  usFilingStatus: UsFilingStatus; usDependentsCredit: number; usOtherIncome: number; usDeductions: number; usExtraWithholding: number
}
export interface TaxProfileRow {
  employeeId: Guid; employeeNumber: string; employeeName: string; countryCode: string; profileId: Guid | null; ukTaxCode: string | null; ukStudentLoanPlans: string | null
  indiaRegime: IndiaTaxRegime | null; declarationStatus: TaxDeclarationStatus | null; declaredTotal: number; usFilingStatus: UsFilingStatus | null; submittedAt: string | null
}

// ---- Roster ----
export interface RosterBreach { date: string; rule: 'Rest' | 'WeeklyHours' | 'ConsecutiveDays' | 'Leave'; actual: number; limit: number }
export interface RosterCell { date: string; type: 'Work' | 'Off' | 'OnCall'; shiftId: string | null; postId: string | null; origin: 'Roster' | 'Assignment' | 'Default'; isDraft: boolean; isHoliday: boolean; leaveName: string | null; isLocked: boolean; notes: string | null; breaches: RosterBreach[]; employed: boolean }
export interface RosterRow { employeeId: string; employeeNumber: string; employeeName: string; jobTitle: string; days: RosterCell[] }
export interface RosterBoard { from: string; to: string; rows: RosterRow[]; total: number; staffing: { ruleId: string; name: string; shiftId: string; days: { date: string; required: number; planned: number }[] }[]; draftDays: number; requirePublish: boolean }
export interface RosterResult { changed: number; published: boolean; warnings: { employeeId: string; employeeName: string; date: string; rule: string; actual: number; limit: number; blocked: boolean }[] }
export interface ShiftSwap { id: string; status: string; requester: { employeeId: string; name: string; date: string; shiftName: string | null }; colleagueId: string | null; colleagueName: string | null; returnDate: string | null; returnShiftName: string | null; reason: string | null; decisionNote: string | null; isMine: boolean; canAnswer: boolean; createdAt: string }
