import type { Query } from '@/api/http'
import type { OptionSource } from './options'

export type FieldType =
  | 'text' | 'textarea' | 'number' | 'decimal' | 'money' | 'bool' | 'date' | 'datetime' | 'time' | 'select' | 'multiselect'
  | 'localized' | 'color' | 'json' | 'code' | 'employee' | 'user' | 'password' | 'tags' | 'email' | 'url' | 'file'

export type Model = Record<string, any> // eslint-disable-line @typescript-eslint/no-explicit-any

export interface FieldDef {
  key: string
  label?: string
  type?: FieldType
  options?: OptionSource
  required?: boolean
  default?: unknown
  hint?: string
  placeholder?: string
  /** 2 = full width in the two-column form grid. */
  span?: 1 | 2
  min?: number
  max?: number
  step?: number
  rows?: number
  showWhen?: (m: Model) => boolean
  disabledWhen?: (m: Model, isEdit: boolean) => boolean
  /** Child option source depends on another field (e.g. departments of a legal entity). */
  dependsOn?: string
}

export type ColumnType = 'text' | 'date' | 'datetime' | 'time' | 'money' | 'number' | 'bool' | 'status' | 'localized' | 'tags' | 'color' | 'minutes' | 'enum' | 'avatar'

export interface ColumnDef {
  key: string
  label?: string
  type?: ColumnType
  /** Row property holding the currency for money columns. */
  currencyKey?: string
  enumName?: string
  format?: (row: Model) => string
  sortable?: boolean
  width?: string
}

export interface ActionContext { reload: () => Promise<void>; openEdit: (row: Model) => void; toast: (summary: string, severity?: 'success' | 'info' | 'warn' | 'error') => void }

export interface RowAction {
  key: string
  label: string
  icon: string
  severity?: 'secondary' | 'success' | 'info' | 'warn' | 'danger' | 'help' | 'contrast'
  permission?: string
  visible?: (row: Model) => boolean
  /** Confirmation prompt (i18n key or text) shown before running. */
  confirm?: string
  /** Fields of a small dialog collected before running (e.g. a reason). */
  prompt?: FieldDef[]
  run: (row: Model, input: Model, ctx: ActionContext) => Promise<unknown>
}

export interface ResourceConfig {
  title: string
  subtitle?: string
  icon?: string
  /** Permission(s) needed to create / edit / delete (any of). */
  manage?: string[]
  list: {
    path: string | (() => string)
    query?: Query | (() => Query)
    /** Server-side paging (PagedResult); otherwise the endpoint returns an array. */
    paged?: boolean
    map?: (raw: any) => Model[] // eslint-disable-line @typescript-eslint/no-explicit-any
  }
  rowKey?: string
  columns: ColumnDef[]
  filters?: FieldDef[]
  /** Free-text search: sent as `search` when paged, filtered client-side otherwise. */
  searchable?: boolean
  form?: FieldDef[]
  formWidth?: string
  create?: false | { path?: string | ((m: Model) => string); method?: 'POST' | 'PUT'; toBody?: (m: Model) => unknown; label?: string }
  /** Editing is on for every resource with a form: the save endpoint takes the row's id. Set to false to turn it off. */
  update?: false | { path?: (row: Model) => string; method?: 'POST' | 'PUT'; toBody?: (m: Model, row: Model) => unknown; fromRow?: (row: Model) => Model | Promise<Model> }
  remove?: false | { path: (row: Model) => string; visible?: (row: Model) => boolean }
  rowActions?: RowAction[]
  rowLink?: (row: Model) => string
  /** Options sources to invalidate after a save. */
  invalidates?: string[]
  emptyIcon?: string
}
