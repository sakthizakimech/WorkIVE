import { http } from '@/api/http'
import { loc } from '@/utils/format'
import type { FieldDef, Model } from './types'

/** Address as flat form fields and back. Every part has a field: one left out would be erased on save, and payroll reads the state. */
export const addressModel = (a?: Model | null): Model => ({
  addressLine1: a?.line1, addressLine2: a?.line2, addressCity: a?.city, addressState: a?.state, addressPostalCode: a?.postalCode, addressCountry: a?.countryCode
})
export const addressBody = (m: Model): Model => ({
  line1: m.addressLine1 || null, line2: m.addressLine2 || null, city: m.addressCity || null, state: String(m.addressState ?? '').trim() || null,
  postalCode: m.addressPostalCode || null, countryCode: m.addressCountry || null
})

/** Field sets shared by the employee record and self-service profile. */
export const personalFields: FieldDef[] = [
  { key: 'firstName', required: true }, { key: 'middleName' }, { key: 'lastName', required: true }, { key: 'nativeFullName', hint: 'hints.nativeName' },
  { key: 'personalEmail', type: 'email' }, { key: 'mobilePhone' }, { key: 'dateOfBirth', type: 'date' }, { key: 'gender', type: 'select', options: 'enum:Gender' },
  { key: 'maritalStatus', type: 'select', options: 'enum:MaritalStatus' }, { key: 'nationality', type: 'select', options: 'countries' }, { key: 'religion' },
  { key: 'addressLine1', label: 'fields.addressLine1' }, { key: 'addressLine2', label: 'fields.addressLine2' }, { key: 'addressCity', label: 'fields.city' },
  { key: 'addressState', label: 'fields.state', hint: 'hints.stateCode' }, { key: 'addressPostalCode', label: 'fields.postalCode' }, { key: 'addressCountry', label: 'fields.countryCode', type: 'select', options: 'countries' },
  { key: 'emergencyContactName' }, { key: 'emergencyContactPhone' },
  { key: 'nationalIdNumber' }, { key: 'taxIdNumber' }, { key: 'socialSecurityNumber' }
]

export function personalModel(e: Model): Model {
  return {
    firstName: e.name?.firstName, middleName: e.name?.middleName, lastName: e.name?.lastName, nativeFullName: e.name?.nativeFullName,
    personalEmail: e.personalEmail, mobilePhone: e.mobilePhone, dateOfBirth: e.dateOfBirth, gender: e.gender, maritalStatus: e.maritalStatus,
    nationality: e.nationality, religion: e.religion, ...addressModel(e.homeAddress),
    emergencyContactName: e.emergencyContactName, emergencyContactPhone: e.emergencyContactPhone,
    nationalIdNumber: e.nationalIdNumber, taxIdNumber: e.taxIdNumber, socialSecurityNumber: e.socialSecurityNumber
  }
}

const unmasked = (v: unknown) => (!v || String(v).includes('•') ? null : String(v))

export function personalBody(employeeId: string, m: Model, customFieldsJson: string | null) {
  return {
    employeeId, firstName: m.firstName, middleName: m.middleName || null, lastName: m.lastName, nativeFullName: m.nativeFullName || null,
    personalEmail: m.personalEmail || null, mobilePhone: m.mobilePhone || null, dateOfBirth: m.dateOfBirth || null, gender: m.gender ?? 'Unspecified',
    maritalStatus: m.maritalStatus ?? 'Unspecified', nationality: m.nationality || null, religion: m.religion || null,
    homeAddress: addressBody(m),
    emergencyContactName: m.emergencyContactName || null, emergencyContactPhone: m.emergencyContactPhone || null,
    // Masked values come back as "••••1234": null tells the API to keep the stored value.
    nationalIdNumber: unmasked(m.nationalIdNumber), taxIdNumber: unmasked(m.taxIdNumber), socialSecurityNumber: unmasked(m.socialSecurityNumber),
    customFieldsJson
  }
}

export const jobFields: FieldDef[] = [
  { key: 'kind', type: 'select', options: 'enum:JobChangeKind', default: 'Transfer', required: true }, { key: 'effectiveFrom', type: 'date', required: true },
  { key: 'legalEntityId', type: 'select', options: 'legalEntities', required: true }, { key: 'branchId', type: 'select', options: 'branches' },
  { key: 'departmentId', type: 'select', options: 'departments', required: true }, { key: 'teamId', type: 'select', options: 'teams' },
  { key: 'positionId', type: 'select', options: 'positions' }, { key: 'gradeId', type: 'select', options: 'grades' },
  { key: 'managerId', type: 'employee' }, { key: 'functionalManagerId', type: 'employee', hint: 'hints.functionalManager' }, { key: 'costCenterId', type: 'select', options: 'costCenters' },
  { key: 'jobTitle', required: true, span: 2 }, { key: 'notes', type: 'textarea' }, { key: 'requireApproval', type: 'bool' }
]

interface DimensionDef { id: string; code: string; name: Record<string, string>; isRequired: boolean; values: { id: string; code: string; name: Record<string, string> }[] }

/** One select per active dimension, keyed `dim:<dimensionId>`. */
/** The dimensions (and values) that apply to a company; all of them when no company is given. */
export async function dimensionFieldDefs(legalEntityId?: string | null): Promise<FieldDef[]> {
  const dims = await http.get<DimensionDef[]>('/organization/dimensions', legalEntityId ? { legalEntityId } : undefined).catch(() => [] as DimensionDef[])
  return dims.map(d => ({
    key: `dim:${d.id}`, label: loc(d.name), type: 'select' as const, required: d.isRequired,
    options: d.values.map(v => ({ value: v.id, label: `${loc(v.name)} (${v.code})` }))
  }))
}
export const dimensionModel = (values: Record<string, string> | null | undefined): Model =>
  Object.fromEntries(Object.entries(values ?? {}).map(([k, v]) => [`dim:${k}`, v]))
/** Dimension values of a form model as the API's dimensionId → valueId map; the `dim:` keys are removed from the body. */
export function withDimensions(m: Model): Model {
  const body: Model = {}
  const dimensions: Record<string, string> = {}
  for (const [k, v] of Object.entries(m)) {
    if (!k.startsWith('dim:')) body[k] = v
    else if (v) dimensions[k.slice(4)] = String(v)
  }
  return { ...body, dimensions }
}

export interface CustomFieldDef { key: string; label: Record<string, string>; fieldType: string; isRequired: boolean; isActive: boolean; order: number; options: { value: string; label: Record<string, string> | string }[]; lookupTypeCode: string | null; countryCodes: string[] }
const CF_TYPES: Record<string, FieldDef['type']> = { Text: 'text', TextArea: 'textarea', Number: 'number', Decimal: 'decimal', Date: 'date', Boolean: 'bool', Lookup: 'select', MultiSelect: 'multiselect', File: 'file', Email: 'email', Phone: 'text' }
const labelOf = (l: Record<string, string> | string) => (typeof l === 'string' ? l : (l[document.documentElement.lang] ?? l.en ?? Object.values(l)[0] ?? ''))

/** Tenant-defined custom fields, as form fields keyed `cf:<key>` (filtered by the employee's country). */
export function customFieldDefs(defs: CustomFieldDef[], countryCode?: string | null): FieldDef[] {
  return defs
    .filter(d => d.isActive && (!d.countryCodes?.length || (countryCode && d.countryCodes.includes(countryCode))))
    .sort((a, b) => a.order - b.order)
    .map(d => ({
      key: `cf:${d.key}`, label: labelOf(d.label), type: CF_TYPES[d.fieldType] ?? 'text', required: d.isRequired,
      options: d.lookupTypeCode ? `lookup:${d.lookupTypeCode}` : d.options?.length ? d.options.map(o => ({ value: o.value, label: labelOf(o.label) })) : undefined
    }))
}
export function customFieldValues(json: string | null | undefined): Model {
  try { return Object.fromEntries(Object.entries(JSON.parse(json || '{}') as Model).map(([k, v]) => [`cf:${k}`, v])) } catch { return {} }
}
export function customFieldJson(m: Model): string {
  return JSON.stringify(Object.fromEntries(Object.entries(m).filter(([k]) => k.startsWith('cf:')).map(([k, v]) => [k.slice(3), v ?? null])))
}
