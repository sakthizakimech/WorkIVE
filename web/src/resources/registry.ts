import { http } from '@/api/http'
import { P } from '@/utils/permissions'
import { loc } from '@/utils/format'
import { addressBody, addressModel } from './employeeForms'
import type { FieldDef, Model, ResourceConfig } from './types'

const year = new Date().getFullYear()
const parseJson = (v: unknown, fallback: unknown = null) => {
  if (v === null || v === undefined || v === '') return fallback
  if (typeof v !== 'string') return v
  try { return JSON.parse(v) } catch { return fallback }
}
const active: FieldDef = { key: 'isActive', type: 'bool', default: true }
/** Empty "applies to" lists mean everywhere. */
const appliesTo = (m: Model): Model => ({ ...m, legalEntityIds: m.legalEntityIds ?? [], regionIds: m.regionIds ?? [], countryCodes: m.countryCodes ?? [] })
const gratuityBody = (m: Model): Model => {
  const { slabsJson, resignationJson, ...rest } = m
  return { ...rest, baseComponents: m.baseComponents ?? [], slabs: parseJson(slabsJson, []), resignationFactors: parseJson(resignationJson, []) }
}
const orgDelete = (type: string) => ({ path: (r: Model) => `/organization/${type}/${r.id}` })
const address = addressBody
const addressFields: FieldDef[] = [
  { key: 'addressLine1', label: 'fields.addressLine1' }, { key: 'addressLine2', label: 'fields.addressLine2' }, { key: 'addressCity', label: 'fields.city' },
  { key: 'addressState', label: 'fields.state' }, { key: 'addressPostalCode', label: 'fields.postalCode' }, { key: 'addressCountry', label: 'fields.countryCode', type: 'select', options: 'countries' }
]
const fromAddress = (r: Model) => ({ ...r, ...addressModel(r.address) })

export const resources: Record<string, ResourceConfig> = {
  // ---------------- Organization ----------------
  legalEntities: {
    title: 'org.legalEntities', icon: 'pi pi-building', manage: [P.Organization.Manage], invalidates: ['legalEntities'],
    list: { path: '/organization/legal-entities' },
    columns: [{ key: 'code' }, { key: 'name' }, { key: 'countryCode' }, { key: 'baseCurrency' }, { key: 'timeZone' }, { key: 'isActive', type: 'bool' }],
    form: [
      { key: 'code', required: true }, { key: 'name', required: true }, { key: 'countryCode', type: 'select', options: 'countries', required: true },
      { key: 'parentId', label: 'fields.parentLegalEntityId', type: 'select', options: 'legalEntities', hint: 'hints.parentLegalEntity' },
      { key: 'baseCurrency', type: 'select', options: 'currencies', required: true }, { key: 'timeZone', type: 'select', options: 'timeZones', required: true },
      { key: 'registrationNumber' }, { key: 'taxNumber' }, ...addressFields, { key: 'employerBankId', hint: 'hints.employerBankId' }, { key: 'payerBankRoutingCode' }, { key: 'payerIban' }, active
    ],
    create: { toBody: m => ({ ...m, address: address(m) }) },
    update: { fromRow: fromAddress, toBody: (m, r) => ({ ...m, id: r.id, address: address(m) }) },
    remove: orgDelete('LegalEntity')
  },
  branches: {
    title: 'org.branches', icon: 'pi pi-map-marker', manage: [P.Organization.Manage], invalidates: ['branches'],
    list: { path: '/organization/branches' },
    columns: [{ key: 'code' }, { key: 'name' }, { key: 'timeZone' }, { key: 'address.city', label: 'fields.city' }, { key: 'geofence.radiusMeters', label: 'fields.geofenceRadius' }, { key: 'isActive', type: 'bool' }],
    form: [
      { key: 'legalEntityId', type: 'select', options: 'legalEntities', required: true }, { key: 'code', required: true }, { key: 'name', required: true },
      { key: 'timeZone', type: 'select', options: 'timeZones', required: true }, { key: 'holidayCalendarId', type: 'select', options: 'holidayCalendars' }, ...addressFields,
      { key: 'latitude', type: 'decimal', hint: 'hints.geofence' }, { key: 'longitude', type: 'decimal' }, { key: 'radiusMeters', type: 'number', min: 0 }, active
    ],
    create: { toBody: m => ({ ...m, address: address(m), geofence: m.latitude != null && m.longitude != null ? { latitude: m.latitude, longitude: m.longitude, radiusMeters: m.radiusMeters ?? 200 } : null }) },
    update: {
      fromRow: r => ({ ...fromAddress(r), latitude: r.geofence?.latitude, longitude: r.geofence?.longitude, radiusMeters: r.geofence?.radiusMeters }),
      toBody: (m, r) => ({ ...m, id: r.id, address: address(m), geofence: m.latitude != null && m.longitude != null ? { latitude: m.latitude, longitude: m.longitude, radiusMeters: m.radiusMeters ?? 200 } : null })
    },
    remove: orgDelete('Branch')
  },
  departments: {
    title: 'org.departments', icon: 'pi pi-sitemap', manage: [P.Organization.Manage], invalidates: ['departments'],
    list: { path: '/organization/departments' },
    columns: [{ key: 'code' }, { key: 'name' }, { key: 'headEmployeeName' }, { key: 'employeeCount', type: 'number' }, { key: 'isActive', type: 'bool' }],
    form: [
      { key: 'legalEntityId', type: 'select', options: 'legalEntities', required: true }, { key: 'code', required: true }, { key: 'name', required: true },
      { key: 'parentId', type: 'select', options: 'departments' }, { key: 'branchId', type: 'select', options: 'branches' }, { key: 'costCenterId', type: 'select', options: 'costCenters' },
      { key: 'headEmployeeId', type: 'employee' }, active
    ],
    remove: orgDelete('Department')
  },
  teams: {
    title: 'org.teams', icon: 'pi pi-users', manage: [P.Organization.Manage], invalidates: ['teams'],
    list: { path: '/organization/teams' },
    columns: [{ key: 'name' }, { key: 'isActive', type: 'bool' }],
    form: [{ key: 'departmentId', type: 'select', options: 'departments', required: true }, { key: 'name', required: true }, { key: 'leadEmployeeId', type: 'employee' }, active],
    remove: orgDelete('Team')
  },
  costCenters: {
    title: 'org.costCenters', icon: 'pi pi-wallet', manage: [P.Organization.Manage], invalidates: ['costCenters'],
    list: { path: '/organization/cost-centers' },
    columns: [{ key: 'code' }, { key: 'name' }, { key: 'glAccount' }, { key: 'isActive', type: 'bool' }],
    form: [{ key: 'code', required: true }, { key: 'name', required: true }, { key: 'legalEntityId', type: 'select', options: 'legalEntities' }, { key: 'glAccount' }, active],
    remove: orgDelete('CostCenter')
  },
  grades: {
    title: 'org.grades', icon: 'pi pi-chart-bar', manage: [P.Organization.Manage], invalidates: ['grades'],
    list: { path: '/organization/grades' },
    columns: [{ key: 'code' }, { key: 'name' }, { key: 'level', type: 'number' }, { key: 'minSalary', type: 'money', currencyKey: 'currency' }, { key: 'maxSalary', type: 'money', currencyKey: 'currency' }, { key: 'isActive', type: 'bool' }],
    form: [
      { key: 'code', required: true }, { key: 'name', required: true }, { key: 'level', type: 'number', min: 0, default: 1 },
      { key: 'currency', type: 'select', options: 'currencies' }, { key: 'minSalary', type: 'money' }, { key: 'maxSalary', type: 'money' }, active
    ],
    remove: orgDelete('Grade')
  },
  positions: {
    title: 'org.positions', icon: 'pi pi-id-card', manage: [P.Organization.Manage], invalidates: ['positions'],
    list: { path: '/organization/positions' },
    filters: [{ key: 'departmentId', type: 'select', options: 'departments' }, { key: 'vacantOnly', type: 'bool' }],
    columns: [{ key: 'code' }, { key: 'title', type: 'localized' }, { key: 'headcount', type: 'number' }, { key: 'filled', type: 'number' }, { key: 'vacant', type: 'number' }, { key: 'isActive', type: 'bool' }],
    form: [
      { key: 'code', required: true }, { key: 'title', type: 'localized', required: true }, { key: 'departmentId', type: 'select', options: 'departments', required: true },
      { key: 'gradeId', type: 'select', options: 'grades' }, { key: 'reportsToPositionId', type: 'select', options: 'positions' }, { key: 'headcount', type: 'number', min: 0, default: 1 }, active
    ],
    remove: orgDelete('Position')
  },
  dimensions: {
    title: 'org.dimensions', icon: 'pi pi-th-large', manage: [P.Organization.Manage], invalidates: ['dimensions', 'dimensionValues'],
    list: { path: '/organization/dimensions', query: { includeInactive: true } },
    columns: [{ key: 'code' }, { key: 'name', type: 'localized' }, { key: 'order', type: 'number' }, { key: 'isRequired', type: 'bool' }, { key: 'inJournal', type: 'bool' }, { key: 'isActive', type: 'bool' }],
    form: [
      { key: 'code', required: true, disabledWhen: (_m, e) => e }, { key: 'name', type: 'localized', required: true }, { key: 'description', type: 'textarea', span: 2 },
      { key: 'order', type: 'number', min: 0, default: 0 }, { key: 'isRequired', type: 'bool', hint: 'hints.dimensionRequired' }, { key: 'inJournal', type: 'bool', default: true, hint: 'hints.dimensionInJournal' },
      { key: 'legalEntityIds', type: 'multiselect', options: 'legalEntities', hint: 'hints.appliesTo' }, { key: 'regionIds', type: 'multiselect', options: 'regions' }, { key: 'countryCodes', type: 'multiselect', options: 'countries' }, active
    ],
    create: { toBody: appliesTo },
    remove: { path: r => `/organization/dimension-items/Dimension/${r.id}` }
  },
  dimensionValues: {
    title: 'org.dimensionValues', icon: 'pi pi-list', manage: [P.Organization.Manage], invalidates: ['dimensionValues'],
    list: { path: '/organization/dimensions/values' },
    filters: [{ key: 'dimensionId', type: 'select', options: 'dimensions' }],
    searchable: true,
    columns: [{ key: 'dimensionName', type: 'localized', label: 'fields.dimensionId' }, { key: 'code' }, { key: 'name', type: 'localized' }, { key: 'externalCode' }, { key: 'employeeCount', type: 'number' }, { key: 'isActive', type: 'bool' }],
    form: [
      { key: 'dimensionId', type: 'select', options: 'dimensions', required: true, disabledWhen: (_m, e) => e }, { key: 'code', required: true, disabledWhen: (_m, e) => e },
      { key: 'name', type: 'localized', required: true },
      { key: 'parentId', type: 'select', dependsOn: 'dimensionId', options: async (m?: Model) => (m?.dimensionId ? (await http.get<Model[]>('/organization/dimensions/values', { dimensionId: m.dimensionId })).filter(v => v.id !== m.id).map(v => ({ value: v.id, label: `${loc(v.name)} (${v.code})` })) : []) },
      { key: 'externalCode', hint: 'hints.externalCode' },
      { key: 'legalEntityIds', type: 'multiselect', options: 'legalEntities', hint: 'hints.appliesTo' }, { key: 'regionIds', type: 'multiselect', options: 'regions' }, { key: 'countryCodes', type: 'multiselect', options: 'countries' }, active
    ],
    create: { toBody: appliesTo },
    remove: { path: r => `/organization/dimension-items/Value/${r.id}` }
  },
  regions: {
    title: 'org.regions', icon: 'pi pi-map', manage: [P.Organization.Manage], invalidates: ['regions'],
    list: { path: '/organization/regions' },
    columns: [{ key: 'code' }, { key: 'name', type: 'localized' }, { key: 'countryCodes', type: 'tags' }, { key: 'isActive', type: 'bool' }],
    form: [
      { key: 'code', required: true, disabledWhen: (_m, e) => e }, { key: 'name', type: 'localized', required: true },
      { key: 'parentId', label: 'fields.parentRegionId', type: 'select', options: 'regions' },
      { key: 'countryCodes', type: 'multiselect', options: 'countries', span: 2 }, active
    ],
    create: { toBody: m => ({ ...m, countryCodes: m.countryCodes ?? [] }) },
    remove: { path: r => `/organization/dimension-items/Region/${r.id}` }
  },
  countries: {
    title: 'org.countries', icon: 'pi pi-globe', manage: [P.Organization.Manage], invalidates: ['countries'],
    list: { path: '/organization/countries', query: { activeOnly: false } },
    columns: [{ key: 'code' }, { key: 'name', type: 'localized' }, { key: 'currencyCode' }, { key: 'defaultTimeZone' }, { key: 'weekendDays', type: 'tags' }, { key: 'payrollRuleCode' }, { key: 'isActive', type: 'bool' }],
    form: [
      { key: 'code', required: true, disabledWhen: (_m, e) => e }, { key: 'name', type: 'localized', required: true }, { key: 'currencyCode', type: 'select', options: 'currencies', required: true },
      { key: 'phoneCode' }, { key: 'timeZone', type: 'select', options: 'timeZones' }, { key: 'culture', type: 'select', options: 'languages' }, { key: 'dateFormat', default: 'dd/MM/yyyy' },
      { key: 'weekendDays', type: 'multiselect', options: 'enum:DayOfWeek' }, { key: 'idDocumentTypes', type: 'tags' }, { key: 'payrollRuleCode', hint: 'hints.payrollRuleCode' },
      { key: 'statutoryRulesJson', type: 'json', default: '{}' }, active
    ],
    update: { fromRow: r => ({ ...r, timeZone: r.defaultTimeZone, culture: r.defaultCulture }) }
  },
  customFields: {
    title: 'org.customFields', icon: 'pi pi-list', manage: [P.Organization.CustomFieldsManage],
    list: { path: '/organization/custom-fields/Employee' },
    columns: [{ key: 'key' }, { key: 'label', type: 'localized' }, { key: 'fieldType', type: 'enum', enumName: 'CustomFieldType' }, { key: 'section' }, { key: 'isRequired', type: 'bool' }, { key: 'isSensitive', type: 'bool' }, { key: 'countryCodes', type: 'tags' }],
    form: [
      { key: 'entityType', type: 'select', options: [{ value: 'Employee', label: 'Employee' }, { value: 'Asset', label: 'Asset' }], default: 'Employee', required: true },
      { key: 'key', required: true }, { key: 'label', type: 'localized', required: true }, { key: 'fieldType', type: 'select', options: 'enum:CustomFieldType', default: 'Text', required: true },
      { key: 'section', default: 'Additional' }, { key: 'order', type: 'number', default: 0 }, { key: 'lookupTypeCode', type: 'select', options: 'lookupTypes', showWhen: m => m.fieldType === 'Lookup' || m.fieldType === 'MultiSelect' },
      { key: 'validationRegex' }, { key: 'countryCodes', type: 'multiselect', options: 'countries' }, { key: 'legalEntityIds', type: 'multiselect', options: 'legalEntities', hint: 'hints.appliesTo' }, { key: 'regionIds', type: 'multiselect', options: 'regions' }, { key: 'isRequired', type: 'bool' }, { key: 'isSensitive', type: 'bool' }, active
    ],
    create: { path: '/organization/custom-fields', toBody: m => ({ ...appliesTo(m), options: [] }) },
    update: { path: () => '/organization/custom-fields', toBody: (m, r) => ({ ...m, id: r.id, options: r.options ?? [] }) },
    remove: { path: r => `/organization/custom-fields/${r.id}` }
  },

  // ---------------- Leave ----------------
  leaveTypes: {
    title: 'leave.types', icon: 'pi pi-calendar', manage: [P.Leave.TypeManage], invalidates: ['leaveTypes', 'myLeaveTypes'],
    list: { path: '/leave/types' },
    columns: [{ key: 'code' }, { key: 'name', type: 'localized' }, { key: 'color', type: 'color' }, { key: 'countryCode' }, { key: 'unit', type: 'enum', enumName: 'LeaveUnit' }, { key: 'isPaid', type: 'bool' }, { key: 'minNoticeDays', type: 'number' }, { key: 'isActive', type: 'bool' }],
    form: [
      { key: 'code', required: true }, { key: 'name', type: 'localized', required: true }, { key: 'color', type: 'color', default: '#3B82F6' },
      { key: 'unit', type: 'select', options: 'enum:LeaveUnit', default: 'Day' }, { key: 'countryCode', type: 'select', options: 'countries' }, { key: 'legalEntityId', type: 'select', options: 'legalEntities' },
      { key: 'genderRestriction', type: 'select', options: 'enum:Gender' }, { key: 'minNoticeDays', type: 'number', min: 0, default: 0 }, { key: 'maxConsecutiveDays', type: 'number', min: 1 },
      { key: 'requireAttachmentAfterDays', type: 'number', min: 0 }, { key: 'maxNegativeBalance', type: 'decimal', default: 0 }, { key: 'maxTeamAbsencePercent', type: 'number', min: 0, max: 100 },
      { key: 'maxTimesPerYear', type: 'number', min: 1 }, { key: 'sortOrder', type: 'number', default: 0 },
      { key: 'eligibilityExpression', type: 'code', rows: 2, hint: 'hints.expression' },
      { key: 'isPaid', type: 'bool', default: true }, { key: 'allowHalfDay', type: 'bool', default: true }, { key: 'allowNegativeBalance', type: 'bool' },
      { key: 'countWeekends', type: 'bool' }, { key: 'countHolidays', type: 'bool' }, { key: 'allowOverlapWithTeam', type: 'bool', default: true },
      { key: 'isBalanceTracked', type: 'bool', default: true }, { key: 'availableDuringProbation', type: 'bool' }, active
    ]
  },
  leavePolicies: {
    title: 'leave.policies', icon: 'pi pi-book', manage: [P.Leave.PolicyManage],
    list: { path: '/leave/policies' },
    columns: [{ key: 'name' }, { key: 'accrualFrequency', type: 'enum', enumName: 'AccrualFrequency' }, { key: 'annualEntitlement', type: 'number' }, { key: 'maxCarryForward', type: 'number' }, { key: 'encashmentAllowed', type: 'bool' }, { key: 'effectiveFrom', type: 'date' }],
    form: [
      { key: 'leaveTypeId', type: 'select', options: 'leaveTypes', required: true }, { key: 'name', required: true },
      { key: 'legalEntityId', type: 'select', options: 'legalEntities' }, { key: 'gradeId', type: 'select', options: 'grades' }, { key: 'employmentType', type: 'select', options: 'enum:EmploymentType' },
      { key: 'accrualFrequency', type: 'select', options: 'enum:AccrualFrequency', default: 'Monthly' }, { key: 'annualEntitlement', type: 'decimal', required: true, default: 30 },
      { key: 'minServiceMonthsToAvail', type: 'number', default: 0 }, { key: 'maxCarryForward', type: 'decimal', default: 0 }, { key: 'carryForwardExpiryMonths', type: 'number', default: 0 },
      { key: 'maxBalanceCap', type: 'decimal' }, { key: 'maxEncashmentDaysPerYear', type: 'decimal', default: 0 }, { key: 'roundingStep', type: 'decimal', default: 0.5 },
      { key: 'effectiveFrom', type: 'date', required: true, default: `${year}-01-01` },
      { key: 'serviceTiers', type: 'json', rows: 3, default: '{}', hint: 'hints.serviceTiers' },
      { key: 'proRataOnJoin', type: 'bool', default: true }, { key: 'proRataOnExit', type: 'bool', default: true }, { key: 'encashmentAllowed', type: 'bool' }, { key: 'encashOnExit', type: 'bool' }
    ],
    create: { toBody: m => ({ ...m, serviceTiers: parseJson(m.serviceTiers, {}) }) },
    update: { fromRow: r => ({ ...r, serviceTiers: JSON.stringify(r.serviceTiers ?? {}) }), toBody: (m, r) => ({ ...m, id: r.id, serviceTiers: parseJson(m.serviceTiers, {}) }) }
  },

  // ---------------- Attendance ----------------
  shifts: {
    title: 'attendance.shifts', icon: 'pi pi-clock', manage: [P.Attendance.ShiftManage], invalidates: ['shifts'],
    list: { path: '/attendance/shifts' },
    columns: [{ key: 'code' }, { key: 'name' }, { key: 'startTime', type: 'time' }, { key: 'endTime', type: 'time' }, { key: 'breakMinutes', type: 'minutes' }, { key: 'weeklyOffDays', type: 'tags' }, { key: 'color', type: 'color' }, { key: 'isActive', type: 'bool' }],
    form: [
      { key: 'code', required: true }, { key: 'name', required: true }, { key: 'startTime', type: 'time', required: true, default: '09:00:00' }, { key: 'endTime', type: 'time', required: true, default: '18:00:00' },
      { key: 'breakMinutes', type: 'number', default: 60 }, { key: 'graceInMinutes', type: 'number', default: 10 }, { key: 'graceOutMinutes', type: 'number', default: 10 },
      { key: 'requiredMinutes', type: 'number' }, { key: 'halfDayThresholdMinutes', type: 'number' }, { key: 'absentThresholdMinutes', type: 'number' },
      { key: 'coreStart', type: 'time', showWhen: m => m.isFlexible }, { key: 'coreEnd', type: 'time', showWhen: m => m.isFlexible },
      { key: 'weeklyOffDays', type: 'multiselect', options: 'enum:DayOfWeek', default: ['Saturday', 'Sunday'] }, { key: 'overtimeRuleId', type: 'select', options: 'overtimeRules' }, { key: 'allowancePerDay', type: 'money', default: 0, hint: 'hints.shiftAllowance' },
      { key: 'color', type: 'color', default: '#6366F1' }, { key: 'isFlexible', type: 'bool' }, active
    ]
  },
  dutyPosts: {
    title: 'attendance.board.posts', icon: 'pi pi-map-marker', manage: [P.Attendance.ShiftManage], invalidates: ['dutyPosts'],
    list: { path: '/attendance/duty-posts' },
    columns: [{ key: 'code' }, { key: 'name' }, { key: 'isActive', type: 'bool' }],
    form: [{ key: 'code', required: true, disabledWhen: (_, isEdit) => isEdit }, { key: 'name', required: true }, { key: 'branchId', type: 'select', options: 'branches' }, active]
  },
  staffingRules: {
    title: 'attendance.board.staffing', icon: 'pi pi-users', manage: [P.Attendance.ShiftManage],
    list: { path: '/attendance/staffing-rules' },
    columns: [{ key: 'name' }, { key: 'shiftName', label: 'fields.shiftId' }, { key: 'minimumStaff', type: 'number' }, { key: 'daysOfWeek', type: 'tags' }, { key: 'isActive', type: 'bool' }],
    form: [
      { key: 'name', required: true, span: 2 }, { key: 'shiftId', type: 'select', options: 'shifts', required: true }, { key: 'minimumStaff', type: 'number', required: true, default: 1, min: 1 },
      { key: 'departmentId', type: 'select', options: 'departments' }, { key: 'branchId', type: 'select', options: 'branches' }, { key: 'postId', type: 'select', options: 'dutyPosts' },
      { key: 'daysOfWeek', type: 'multiselect', options: 'enum:DayOfWeek', default: [], hint: 'hints.staffingDays' }, active
    ]
  },
  overtimeRules: {
    title: 'attendance.overtimeRules', icon: 'pi pi-stopwatch', manage: [P.Attendance.ShiftManage], invalidates: ['overtimeRules'],
    list: { path: '/attendance/overtime-rules' },
    columns: [{ key: 'name' }, { key: 'minimumMinutes', type: 'minutes' }, { key: 'workdayMultiplier', type: 'number' }, { key: 'weekendMultiplier', type: 'number' }, { key: 'holidayMultiplier', type: 'number' }, { key: 'requiresApproval', type: 'bool' }, { key: 'isActive', type: 'bool' }],
    form: [
      { key: 'name', required: true }, { key: 'legalEntityId', type: 'select', options: 'legalEntities' }, { key: 'minimumMinutes', type: 'number', default: 30 }, { key: 'roundingMinutes', type: 'number', default: 15 },
      { key: 'workdayMultiplier', type: 'decimal', default: 1.25 }, { key: 'weekendMultiplier', type: 'decimal', default: 1.5 }, { key: 'holidayMultiplier', type: 'decimal', default: 2 },
      { key: 'nightMultiplier', type: 'decimal', default: 1.5 }, { key: 'maxDailyMinutes', type: 'number', default: 120 }, { key: 'maxMonthlyMinutes', type: 'number', default: 2400 },
      { key: 'expression', type: 'code', rows: 2, hint: 'hints.expression' }, { key: 'requiresApproval', type: 'bool', default: true }, active
    ]
  },

  // ---------------- Payroll ----------------
  payComponents: {
    title: 'payroll.components', icon: 'pi pi-percentage', manage: [P.Payroll.ComponentManage], invalidates: ['payComponents'],
    list: { path: '/payroll/components', query: { includeInactive: true } },
    columns: [{ key: 'code' }, { key: 'name', type: 'localized' }, { key: 'type', type: 'enum', enumName: 'PayComponentType' }, { key: 'method', type: 'enum', enumName: 'CalculationMethod' }, { key: 'countryCode' }, { key: 'calculationOrder', type: 'number' }, { key: 'isTaxable', type: 'bool' }, { key: 'isActive', type: 'bool' }],
    form: [
      { key: 'code', required: true, disabledWhen: (m, e) => e && m.isSystem }, { key: 'name', type: 'localized', required: true }, { key: 'type', type: 'select', options: 'enum:PayComponentType', default: 'Earning', required: true },
      { key: 'method', type: 'select', options: 'enum:CalculationMethod', default: 'Fixed', required: true }, { key: 'formula', type: 'code', rows: 3, showWhen: m => m.method === 'Formula', hint: 'hints.formula' },
      { key: 'baseComponentCode', type: 'select', options: 'payComponents', showWhen: m => m.method === 'PercentOfComponent' }, { key: 'percentage', type: 'decimal', showWhen: m => m.method === 'PercentOfComponent' },
      { key: 'countryCode', type: 'select', options: 'countries' }, { key: 'glAccount' }, { key: 'payslipOrder', type: 'number', default: 10 }, { key: 'calculationOrder', type: 'number', default: 10 },
      { key: 'rounding', type: 'select', options: 'enum:RoundingRule', default: 'Nearest' }, { key: 'roundingDecimals', type: 'number', default: 2, min: 0, max: 4 },
      { key: 'isTaxable', type: 'bool' }, { key: 'isRecurring', type: 'bool', default: true }, { key: 'isProrated', type: 'bool', default: true }, { key: 'countsForGratuity', type: 'bool' },
      { key: 'countsForSocialSecurity', type: 'bool' }, { key: 'showOnPayslip', type: 'bool', default: true }, active
    ],
    remove: { path: r => `/payroll/components/${r.id}`, visible: r => !r.isSystem }
  },
  glMappings: {
    title: 'payroll.glMappings', subtitle: 'payroll.glMappingsHint', icon: 'pi pi-book', manage: [P.Payroll.ComponentManage],
    list: { path: '/payroll/gl-mappings' },
    columns: [{ key: 'legalEntityName', label: 'fields.legalEntityId', format: r => (r.legalEntityName as string) ?? '—' }, { key: 'kind', type: 'enum', enumName: 'GlAccountKind' }, { key: 'componentCode', format: r => (r.componentCode as string) ?? '—' }, { key: 'account' }],
    form: [
      { key: 'legalEntityId', type: 'select', options: 'legalEntities', hint: 'hints.glEntity', disabledWhen: (_m, e) => e },
      { key: 'kind', type: 'select', options: 'enum:GlAccountKind', required: true, default: 'Expense', disabledWhen: (_m, e) => e },
      { key: 'componentCode', type: 'select', options: 'payComponents', hint: 'hints.glComponent', showWhen: m => m.kind !== 'NetPayable', disabledWhen: (_m, e) => e },
      { key: 'account', required: true }
    ],
    remove: { path: r => `/payroll/gl-mappings/${r.id}` }
  },
  gratuityRules: {
    title: 'payroll.gratuityRules', subtitle: 'payroll.gratuityRulesHint', icon: 'pi pi-briefcase', manage: [P.Payroll.ComponentManage], formWidth: '52rem',
    list: { path: '/payroll/gratuity-rules' },
    columns: [{ key: 'code' }, { key: 'name' }, { key: 'countryCode' }, { key: 'legalEntityName', label: 'fields.legalEntityId', format: r => (r.legalEntityName as string) ?? '—' },
      { key: 'effectiveFrom', type: 'date' }, { key: 'slabs', label: 'fields.gratuitySlabs', format: r => (r.slabs as Model[]).map(x => `${x.fromYears}y: ${x.daysPerYear}d`).join(', ') }, { key: 'isActive', type: 'bool' }],
    form: [
      { key: 'code', required: true, disabledWhen: (_m, e) => e }, { key: 'name', required: true },
      { key: 'countryCode', type: 'select', options: 'countries', required: true, disabledWhen: (_m, e) => e },
      { key: 'legalEntityId', type: 'select', options: 'legalEntities', hint: 'hints.statutoryCompany', disabledWhen: (_m, e) => e },
      { key: 'effectiveFrom', type: 'date', required: true }, { key: 'dayBasis', type: 'select', options: 'enum:GratuityDayBasis', default: 'Calendar365', required: true },
      { key: 'baseComponents', type: 'multiselect', options: 'payComponents', hint: 'hints.gratuityBase', span: 2 },
      { key: 'minServiceYears', type: 'decimal', min: 0, default: 1 }, { key: 'capMonths', type: 'decimal', min: 0, hint: 'hints.gratuityCap' },
      { key: 'slabsJson', label: 'fields.gratuitySlabs', type: 'json', span: 2, required: true, default: '[{"fromYears":0,"daysPerYear":21},{"fromYears":5,"daysPerYear":30}]', hint: 'hints.gratuitySlabs' },
      { key: 'resignationJson', label: 'fields.resignationFactors', type: 'json', span: 2, default: '[]', hint: 'hints.resignationFactors' },
      { key: 'excludeUnpaidLeave', type: 'bool', default: true }, active
    ],
    create: { toBody: m => gratuityBody(m) },
    update: { fromRow: r => ({ ...r, slabsJson: JSON.stringify(r.slabs), resignationJson: JSON.stringify(r.resignationFactors) }), toBody: (m, r) => ({ ...gratuityBody(m), id: r.id }) },
    remove: { path: r => `/payroll/gratuity-rules/${r.id}` }
  },
  gratuityOpenings: {
    title: 'payroll.gratuityOpenings', subtitle: 'payroll.gratuityOpeningsHint', icon: 'pi pi-wallet', manage: [P.Payroll.SettlementManage],
    list: { path: '/payroll/gratuity-openings' }, searchable: true,
    columns: [{ key: 'employeeNumber' }, { key: 'employeeName', label: 'fields.employee' }, { key: 'asOfDate', type: 'date' }, { key: 'accruedAmount', type: 'number' },
      { key: 'alreadyPaid', type: 'number' }, { key: 'serviceFrom', type: 'date' }, { key: 'notes' }],
    form: [
      { key: 'employeeId', type: 'employee', required: true, span: 2, disabledWhen: (_m, e) => e }, { key: 'asOfDate', type: 'date', required: true },
      { key: 'serviceFrom', type: 'date', hint: 'hints.gratuityServiceFrom' }, { key: 'accruedAmount', type: 'decimal', min: 0, default: 0, hint: 'hints.gratuityAccrued' },
      { key: 'alreadyPaid', type: 'decimal', min: 0, default: 0, hint: 'hints.gratuityPaid' }, { key: 'notes', span: 2 }
    ],
    update: { toBody: m => m },
    remove: { path: r => `/payroll/gratuity-openings/${r.id}` }
  },
  statutoryRules: {
    title: 'payroll.statutoryRules', subtitle: 'payroll.statutoryRulesHint', icon: 'pi pi-percentage', manage: [P.Payroll.ComponentManage],
    list: { path: '/payroll/statutory-rules' },
    columns: [{ key: 'countryCode' }, { key: 'legalEntityName', label: 'fields.legalEntityId', format: r => (r.legalEntityName as string) ?? '—' }, { key: 'effectiveFrom', type: 'date' }, { key: 'notes' }],
    form: [
      { key: 'countryCode', type: 'select', options: 'countries', required: true, disabledWhen: (_m, e) => e },
      { key: 'legalEntityId', type: 'select', options: 'legalEntities', hint: 'hints.statutoryCompany', disabledWhen: (_m, e) => e },
      { key: 'effectiveFrom', type: 'date', required: true }, { key: 'notes' },
      { key: 'json', label: 'fields.statutoryRulesJson', type: 'json', default: '{}', span: 2, hint: 'hints.statutoryJson' }
    ],
    remove: { path: r => `/payroll/statutory-rules/${r.id}` }
  },
  loans: {
    title: 'payroll.loans', icon: 'pi pi-money-bill', manage: [P.Payroll.LoanManage],
    list: { path: '/payroll/loans' },
    filters: [{ key: 'status', type: 'select', options: 'enum:LoanStatus' }],
    columns: [{ key: 'employeeName', type: 'avatar' }, { key: 'loanType' }, { key: 'principal', type: 'money', currencyKey: 'currency' }, { key: 'installments', type: 'number' }, { key: 'installmentAmount', type: 'money', currencyKey: 'currency' }, { key: 'outstanding', type: 'money', currencyKey: 'currency' }, { key: 'loanStatus', type: 'status', enumName: 'LoanStatus' }, { key: 'approvalStatus', type: 'status', enumName: 'WorkflowStatus' }],
    form: [
      { key: 'employeeId', type: 'employee', required: true }, { key: 'loanType', type: 'select', options: [{ value: 'SalaryAdvance', label: 'Salary advance' }, { value: 'PersonalLoan', label: 'Personal loan' }, { value: 'HousingLoan', label: 'Housing loan' }], default: 'SalaryAdvance' },
      { key: 'principal', type: 'money', required: true }, { key: 'installments', type: 'number', min: 1, max: 60, default: 6 },
      { key: 'startYear', type: 'number', default: year }, { key: 'startMonth', type: 'number', min: 1, max: 12, default: new Date().getMonth() + 2 > 12 ? 1 : new Date().getMonth() + 2 },
      { key: 'reason', type: 'textarea' }
    ],
    update: false
  },

  // ---------------- Assets ----------------
  assetCategories: {
    title: 'assets.categories', icon: 'pi pi-tags', manage: [P.Assets.CategoryManage], invalidates: ['assetCategories'],
    list: { path: '/assets/categories', query: { includeInactive: true } },
    columns: [{ key: 'code' }, { key: 'name', type: 'localized' }, { key: 'depreciationMethod', type: 'enum', enumName: 'DepreciationMethod' }, { key: 'usefulLifeMonths', type: 'number' }, { key: 'assetCount', type: 'number' }, { key: 'isActive', type: 'bool' }],
    form: [
      { key: 'code', required: true }, { key: 'name', type: 'localized', required: true }, { key: 'icon', default: 'pi pi-desktop' },
      { key: 'depreciationMethod', type: 'select', options: 'enum:DepreciationMethod', default: 'StraightLine' }, { key: 'usefulLifeMonths', type: 'number', default: 36 }, { key: 'salvagePercent', type: 'decimal', default: 10 },
      { key: 'attributeSchemaJson', type: 'json', rows: 4, default: '[]', hint: 'hints.attributeSchema' },
      { key: 'requiresHandoverSignature', type: 'bool' }, { key: 'blocksFinalSettlement', type: 'bool', default: true }, active
    ]
  },
  assetRequests: {
    title: 'assets.requests', icon: 'pi pi-inbox', manage: [P.Assets.Assign],
    list: { path: '/assets/requests', query: { mine: false } },
    filters: [{ key: 'status', type: 'select', options: 'enum:WorkflowStatus' }, { key: 'pendingFulfilmentOnly', type: 'select', options: [{ value: true, label: 'Awaiting fulfilment' }] }],
    columns: [{ key: 'employeeName', type: 'avatar' }, { key: 'categoryName' }, { key: 'justification' }, { key: 'neededBy', type: 'date' }, { key: 'status', type: 'status', enumName: 'WorkflowStatus' }, { key: 'fulfilledAt', type: 'datetime' }, { key: 'createdAt', type: 'date' }],
    create: false, update: false,
    rowActions: [{
      key: 'fulfil', label: 'assets.fulfil', icon: 'pi pi-box', permission: P.Assets.Assign, visible: r => r.status === 'Approved' && !r.fulfilledAssetId,
      prompt: [{
        key: 'assetId', type: 'select', required: true, label: 'fields.asset',
        options: async () => (await http.get<{ items: { id: string; tag: string; name: string }[] }>('/assets', { status: 'Available', pageSize: 200 })).items.map(a => ({ value: a.id, label: `${a.tag} — ${a.name}` }))
      }, { key: 'notes', type: 'textarea' }],
      run: (r, i) => http.post(`/assets/${i.assetId}/assign`, { employeeId: r.employeeId, assignedOn: new Date().toISOString().slice(0, 10), notes: i.notes ?? null, fulfilsRequestId: r.id })
    }]
  },

  // ---------------- Service desk ----------------
  requestTypes: {
    title: 'services.types', icon: 'pi pi-list-check', manage: [P.Settings.FormManage], invalidates: ['requestTypes'],
    list: { path: '/services/types', query: { includeInactive: true } },
    columns: [{ key: 'code' }, { key: 'name', type: 'localized' }, { key: 'category' }, { key: 'isActive', type: 'bool' }],
    form: [
      { key: 'code', required: true }, { key: 'name', type: 'localized', required: true }, { key: 'category', default: 'General' }, { key: 'icon', default: 'pi pi-file' },
      { key: 'formSchemaJson', type: 'json', rows: 8, default: '[{"key":"details","label":{"en":"Details","ar":"التفاصيل"},"type":"textarea","required":true}]', hint: 'hints.formSchema' }, active
    ],
    remove: { path: r => `/services/types/${r.id}` }
  },

  // ---------------- Configuration ----------------
  notificationTemplates: {
    title: 'admin.notificationTemplates', icon: 'pi pi-envelope', manage: [P.Settings.TemplateManage],
    list: { path: '/config/notification-templates' },
    columns: [{ key: 'eventCode' }, { key: 'channel', type: 'enum', enumName: 'NotificationChannel' }, { key: 'language' }, { key: 'subject' }, { key: 'isSystem', type: 'bool' }, { key: 'isActive', type: 'bool' }],
    form: [
      { key: 'eventCode', required: true }, { key: 'channel', type: 'select', options: 'enum:NotificationChannel', default: 'Email' }, { key: 'language', type: 'select', options: 'languages', default: 'en' },
      { key: 'subject', span: 2 }, { key: 'body', type: 'textarea', rows: 8, required: true, hint: 'hints.templateBody' }, active
    ],
    create: { method: 'PUT' }, update: { method: 'PUT', toBody: m => m }
  },
  documentTemplates: {
    title: 'admin.documentTemplates', icon: 'pi pi-file-word', manage: [P.Settings.TemplateManage], invalidates: ['letterTemplates'],
    list: { path: '/config/document-templates' },
    columns: [{ key: 'code' }, { key: 'name', type: 'localized' }, { key: 'category' }, { key: 'language' }, { key: 'availableInEss', type: 'bool' }, { key: 'requiresApproval', type: 'bool' }, { key: 'isActive', type: 'bool' }],
    form: [
      { key: 'code', required: true }, { key: 'name', type: 'localized', required: true }, { key: 'category', default: 'Letter' }, { key: 'language', type: 'select', options: 'languages', default: 'en' },
      { key: 'bodyHtml', type: 'code', rows: 14, required: true, hint: 'hints.templateBody' },
      { key: 'requiresApproval', type: 'bool', default: true }, { key: 'requiresSignature', type: 'bool' }, { key: 'availableInEss', type: 'bool', default: true }, active
    ],
    formWidth: '56rem'
  },
  sequences: {
    title: 'nav.sequences', icon: 'pi pi-sort-numeric-up', manage: [P.Settings.SequenceManage], rowKey: 'code',
    list: { path: '/config/sequences' },
    columns: [{ key: 'code' }, { key: 'prefix' }, { key: 'pattern' }, { key: 'reset', type: 'enum', enumName: 'SequenceReset' }, { key: 'nextValue', type: 'number' }, { key: 'preview' }],
    form: [
      { key: 'code', required: true, disabledWhen: (_m, e) => e }, { key: 'prefix', required: true }, { key: 'pattern', required: true, default: '{PREFIX}-{SEQ:5}', hint: 'hints.sequencePattern' },
      { key: 'reset', type: 'select', options: 'enum:SequenceReset', default: 'Never' }, { key: 'startAt', type: 'number', min: 1 }
    ],
    create: { method: 'PUT', path: m => `/config/sequences/${m.code}`, toBody: m => m },
    update: { method: 'PUT', path: r => `/config/sequences/${r.code}`, toBody: m => m }
  },
  announcements: {
    title: 'nav.announcements', icon: 'pi pi-megaphone', manage: [P.Tenant.Announcements],
    list: { path: '/notifications/announcements', paged: true, query: { includeExpired: true } },
    columns: [{ key: 'title', type: 'localized' }, { key: 'audienceType', type: 'enum', enumName: 'AnnouncementAudienceType' }, { key: 'publishAt', type: 'datetime' }, { key: 'expiresAt', type: 'datetime' }, { key: 'isPinned', type: 'bool' }, { key: 'isLive', type: 'bool' }],
    form: [
      { key: 'title', type: 'localized', required: true }, { key: 'body', type: 'localized', required: true },
      { key: 'publishAt', type: 'datetime', required: true, default: new Date().toISOString() }, { key: 'expiresAt', type: 'datetime' },
      { key: 'audienceType', type: 'select', options: 'enum:AnnouncementAudienceType', default: 'Everyone' },
      { key: 'audienceValues', type: 'tags', showWhen: m => m.audienceType && m.audienceType !== 'Everyone', hint: 'hints.audienceValues' },
      { key: 'isPinned', type: 'bool' }, { key: 'sendPush', type: 'bool' }
    ],
    remove: { path: r => `/notifications/announcements/${r.id}` }
  },
  privacyRequests: {
    title: 'nav.privacyRequests', icon: 'pi pi-shield', manage: [P.Tenant.Privacy],
    list: { path: '/privacy/requests', paged: true, query: { mine: false } },
    filters: [{ key: 'status', type: 'select', options: 'enum:DataSubjectRequestStatus' }],
    columns: [{ key: 'employeeName', type: 'avatar' }, { key: 'type', type: 'enum', enumName: 'DataSubjectRequestType' }, { key: 'status', type: 'status', enumName: 'DataSubjectRequestStatus' }, { key: 'requestedAt', type: 'date' }, { key: 'dueAt', type: 'date' }, { key: 'isOverdue', type: 'bool' }, { key: 'notes' }],
    create: false, update: false,
    rowActions: [
      { key: 'complete', label: 'privacy.complete', icon: 'pi pi-check', visible: r => r.status === 'Pending' || r.status === 'InProgress', confirm: 'privacy.confirmComplete', run: r => http.post(`/privacy/requests/${r.id}/decision`, { decision: 'Complete', reason: null }) },
      { key: 'reject', label: 'privacy.reject', icon: 'pi pi-times', severity: 'danger', visible: r => r.status === 'Pending' || r.status === 'InProgress', prompt: [{ key: 'reason', type: 'textarea', required: true }], run: (r, i) => http.post(`/privacy/requests/${r.id}/decision`, { decision: 'Reject', reason: i.reason }) },
      { key: 'download', label: 'common.download', icon: 'pi pi-download', visible: r => !!r.resultFileId, run: r => http.download(`/files/${r.resultFileId}`) }
    ]
  },

  // ---------------- Platform ----------------
  plans: {
    title: 'nav.plans', icon: 'pi pi-box',
    list: { path: '/platform/plans', map: (raw: Model[]) => raw.map(p => ({ ...p.plan, isActive: p.isActive, isPublic: p.isPublic, sortOrder: p.sortOrder, activeSubscriptions: p.activeSubscriptions })) },
    columns: [{ key: 'code' }, { key: 'name' }, { key: 'tier', type: 'enum', enumName: 'PlanTier' }, { key: 'maxEmployees', type: 'number' }, { key: 'modules', type: 'tags' }, { key: 'activeSubscriptions', type: 'number' }, { key: 'isPublic', type: 'bool' }, { key: 'isActive', type: 'bool' }],
    form: [
      { key: 'code', required: true }, { key: 'name', required: true }, { key: 'tier', type: 'select', options: 'enum:PlanTier', default: 'Basic' }, { key: 'sortOrder', type: 'number', default: 10 },
      { key: 'description', type: 'textarea' }, { key: 'maxEmployees', type: 'number', default: 100 }, { key: 'maxUsers', type: 'number', default: 100 }, { key: 'storageGb', type: 'number', default: 10 }, { key: 'trialDays', type: 'number', default: 14 },
      { key: 'modules', type: 'multiselect', options: 'modules' }, { key: 'features', type: 'tags' },
      { key: 'prices', type: 'json', rows: 6, default: '[{"currency":"USD","monthlyPerEmployee":4,"annualPerEmployee":40}]', hint: 'hints.prices' },
      { key: 'isPublic', type: 'bool', default: true }, active
    ],
    create: { toBody: m => ({ ...m, prices: parseJson(m.prices, []) }) },
    update: { fromRow: r => ({ ...r, prices: JSON.stringify(r.prices ?? [], null, 2) }), toBody: (m, r) => ({ ...m, id: r.id, prices: parseJson(m.prices, []) }) },
    formWidth: '52rem'
  }
}

export const labelOf = (x: { name?: unknown; title?: unknown }) => loc((x.name ?? x.title) as Record<string, string>)
