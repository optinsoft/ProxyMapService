export type ColumnKey =
  | 'time'
  | 'inbound'
  | 'mode'
  | 'route'
  | 'clientProto'
  | 'targetProto'
  | 'targetHost'
  | 'requestURI'
  | 'method'
  | 'status'
  | 'type'
  | 'size'
  | 'duration'

export type ColumnFilters = Record<ColumnKey, string>

export interface Column<K extends string = ColumnKey> {
  key: K
  label: string
}

export const allColumns: Column[] = [
  { key: 'time', label: 'Time' },
  { key: 'inbound', label: 'Inbound' },
  { key: 'mode', label: 'Mode' },
  { key: 'route', label: 'Route' },
  { key: 'clientProto', label: 'Client Proto' },
  { key: 'targetProto', label: 'Target Proto' },
  { key: 'targetHost', label: 'Target Host' },
  { key: 'requestURI', label: 'Request URI' },
  { key: 'method', label: 'Method' },
  { key: 'status', label: 'Status' },
  { key: 'type', label: 'Type' },
  { key: 'size', label: 'Size' },
  { key: 'duration', label: 'Duration' },
]

export type ConnectionColumnKey =
  | 'time'
  | 'inbound'
  | 'mode'
  | 'route'
  | 'clientProto'
  | 'targetProto'
  | 'targetHost'
  | 'sent'
  | 'received'
  | 'duration'

export type ConnectionColumnFilters = Record<ConnectionColumnKey, string>

export const connectionColumns: Column<ConnectionColumnKey>[] = [
  { key: 'time', label: 'Time' },
  { key: 'inbound', label: 'Inbound' },
  { key: 'mode', label: 'Mode' },
  { key: 'route', label: 'Route' },
  { key: 'clientProto', label: 'Client Proto' },
  { key: 'targetProto', label: 'Target Proto' },
  { key: 'targetHost', label: 'Target Host' },
  { key: 'sent', label: 'Sent' },
  { key: 'received', label: 'Received' },
  { key: 'duration', label: 'Duration' },
]
