<script setup lang="ts">
import { ref, computed, reactive, watch } from 'vue'
import type { ConnectionEntry } from '../types/connections'
import { type ConnectionColumnKey, type ConnectionColumnFilters, connectionColumns } from '../types/column'
import { formatBytes, formatDuration } from '../utils/format'

const props = defineProps<{
  connections: ConnectionEntry[],
  isConnected: boolean,
  isCapturing: boolean,
}>()

const emit = defineEmits<{
  (e: 'clear-connections'): void,
  (e: 'toggle-capture'): void,
}>()

const selectedId = defineModel<number | null>('selected-id')
const inspectorWidth = ref(420)

const isResizing = ref(false)

const getConnectionProto = (conn: ConnectionEntry, key: 'clientProto' | 'targetProto'): string => {
  return conn[key] ?? '-'
}

const getRowClass = (conn: ConnectionEntry): string => {
  if (!conn.ended) return 'conn-active-row'
  if (conn.rejected || conn.failed) return 'conn-rejected-row'
  return ''
}

const getStatusLabel = (conn: ConnectionEntry): string => {
  if (!conn.ended) return 'Connected'
  if (conn.rejected) return 'Rejected'
  if (conn.failed) return 'Failed'
  return 'Closed'
}

const getStatusClass = (conn: ConnectionEntry): string => {
  if (!conn.ended) return 'conn-status-connected'
  return conn.rejected || conn.failed ? 'conn-status-rejected' : 'conn-status-closed'
}

const selectRow = (id: number) => {
  // Toggle selection closed if clicked again, otherwise open details
  selectedId.value = selectedId.value === id ? null : id
}

const selectedConnection = computed(() => {
  return props.connections.find(c => c.id === selectedId.value) || null
})

const startResize = (e: MouseEvent) => {
  isResizing.value = true

  const startX = e.clientX
  const startWidth = inspectorWidth.value

  const onMove = (ev: MouseEvent) => {
    const delta = startX - ev.clientX

    inspectorWidth.value = Math.min(
      1200,
      Math.max(250, startWidth + delta)
    )
  }

  const onUp = () => {
    isResizing.value = false
    window.removeEventListener('mousemove', onMove)
    window.removeEventListener('mouseup', onUp)
  }

  window.addEventListener('mousemove', onMove)
  window.addEventListener('mouseup', onUp)
}

// We persist the *hidden* columns rather than the visible ones, so that columns
// added in newer versions show up by default until the user explicitly hides them.
const COLUMNS_STORAGE_KEY = 'connectionsHiddenColumns'
const allColumnKeys = connectionColumns.map(c => c.key)

function loadVisibleColumns(): ConnectionColumnKey[] {
  try {
    const raw = localStorage.getItem(COLUMNS_STORAGE_KEY)
    if (!raw) return allColumnKeys
    const parsed = JSON.parse(raw)
    if (!Array.isArray(parsed)) return allColumnKeys
    // Only keep keys we actually know about, to guard against stale/unknown values.
    const hidden = allColumnKeys.filter(key => parsed.includes(key))
    return allColumnKeys.filter(key => !hidden.includes(key))
  } catch (err) {
    console.error('Failed to load column settings from localStorage:', err)
    return allColumnKeys
  }
}

const visibleColumns = ref<ConnectionColumnKey[]>(loadVisibleColumns())

watch(visibleColumns, (value) => {
  try {
    const hidden = allColumnKeys.filter(key => !value.includes(key))
    localStorage.setItem(COLUMNS_STORAGE_KEY, JSON.stringify(hidden))
  } catch (err) {
    console.error('Failed to save column settings to localStorage:', err)
  }
}, { deep: true })

const displayedColumns = computed(() =>
    connectionColumns.filter(c => visibleColumns.value.includes(c.key))
)

const filters = reactive<ConnectionColumnFilters>(
  Object.fromEntries(
    connectionColumns.map(c => [c.key, ''])
  ) as ConnectionColumnFilters
)

// Persist a plain boolean ("true"/"false"), defaulting to off when missing/invalid.
const ACTIVE_FIRST_STORAGE_KEY = 'connectionsActiveFirst'

function loadActiveFirst(): boolean {
  try {
    return localStorage.getItem(ACTIVE_FIRST_STORAGE_KEY) === 'true'
  } catch (err) {
    console.error('Failed to load active-first setting from localStorage:', err)
    return false
  }
}

const activeFirst = ref(loadActiveFirst())

watch(activeFirst, (value) => {
  try {
    localStorage.setItem(ACTIVE_FIRST_STORAGE_KEY, value ? 'true' : 'false')
  } catch (err) {
    console.error('Failed to save active-first setting to localStorage:', err)
  }
})

// Persist a plain boolean ("true"/"false"), defaulting to off when missing/invalid.
const NEWEST_FIRST_STORAGE_KEY = 'connectionsNewestFirst'

function loadNewestFirst(): boolean {
  try {
    return localStorage.getItem(NEWEST_FIRST_STORAGE_KEY) === 'true'
  } catch (err) {
    console.error('Failed to load newest-first setting from localStorage:', err)
    return false
  }
}

const newestFirst = ref(loadNewestFirst())

watch(newestFirst, (value) => {
  try {
    localStorage.setItem(NEWEST_FIRST_STORAGE_KEY, value ? 'true' : 'false')
  } catch (err) {
    console.error('Failed to save newest-first setting to localStorage:', err)
  }
})

const valueGetters: Record<ConnectionColumnKey, (conn: ConnectionEntry) => string> = {
  time: conn => new Date(conn.timestamp).toLocaleTimeString(),
  inbound: conn => conn.inbound ?? '',
  mode: conn => conn.mode ?? '',
  route: conn => conn.route ?? '',
  clientProto: conn => conn.clientProto ?? '',
  targetProto: conn => conn.targetProto ?? '',
  targetHost: conn => conn.targetHost ?? '',
  sent: conn => conn.outgoingSent.toString(),
  received: conn => conn.outgoingReceived.toString(),
  duration: conn => conn.durationMs?.toString() ?? '',
}

const filteredConnections = computed<ConnectionEntry[]>(() => {
  return props.connections.filter((conn: ConnectionEntry) => {
    return displayedColumns.value.every(column => {
      const filter = filters[column.key]
        .trim()
        .toLowerCase()

      if (!filter) {
        return true
      }
      const getter = valueGetters[column.key]
      if (!getter) {
        return true
      }
      return getter(conn).toLowerCase().includes(filter)
    })
  })
})

const sortedConnections = computed<ConnectionEntry[]>(() => {
  let rows = filteredConnections.value
  // Newest first: reverse the (insertion-ordered) list, so the latest rows are on top.
  if (newestFirst.value) {
    rows = [...rows].reverse()
  }
  // When enabled, show active (green-highlighted) connections first, then all the rest.
  // Sort() is stable in modern JS, so the relative order is preserved within each group.
  if (activeFirst.value) {
    rows = [...rows].sort((a, b) => Number(a.ended) - Number(b.ended))
  }
  return rows
})
</script>

<template>
  <div class="connection-viewer">
    <div class="toolbar">
      <div class="status-indicator">
        <span :class="['dot', isConnected ? 'online' : 'offline']"></span>
        {{ isConnected ? 'Connected' : 'Disconnected' }}

        <button
          @click="emit('toggle-capture');"
          :class="['capture-btn', isCapturing ? 'active' : 'paused']"
        >
          {{ isCapturing ? '⏸️ Pause Capture' : '▶️ Resume Capture' }}
        </button>
      </div>
      <div class="controls">
        <label class="active-first-toggle">
          <input
            type="checkbox"
            v-model="newestFirst"
          >
          Newest first
        </label>
        <label class="active-first-toggle">
          <input
            type="checkbox"
            v-model="activeFirst"
          >
          Active first
        </label>
        <div class="columns-menu">
          <button class="btn-columns">
            Columns ▼
          </button>
          <div class="columns-popup">
            <label
              v-for="column in connectionColumns"
              :key="column.key"
            >
              <input
                type="checkbox"
                v-model="visibleColumns"
                :value="column.key"
              >
              {{ column.label }}
            </label>
          </div>
        </div>
        <button class="btn-clear" @click="emit('clear-connections'); selectedId = null">Clear</button>
      </div>
    </div>

    <!-- Master-Detail Layout Container -->
    <div class="workspace">
      <!-- Left side: The Main connections table grid -->
      <div class="table-container">
        <div class="table-head">
        <table class="connections-table">
          <colgroup>
            <col
              v-for="column in displayedColumns"
              :key="column.key"
              :class="`col-${column.key}`"
            />
          </colgroup>
          <thead>
            <tr>
              <th
                v-for="column in displayedColumns"
                :key="column.key"
                :class="`col-${column.key}`"
              >
                {{ column.label }}
              </th>
            </tr>
            <tr class="filters-row">
              <th
                v-for="column in displayedColumns"
                :key="column.key"
              >
                <input
                  v-model="filters[column.key]"
                  class="column-filter"
                  type="text"
                  placeholder="Filter..."
                >
              </th>
            </tr>
          </thead>
        </table>
        </div>
        <div class="table-body">
        <table class="connections-table">
          <colgroup>
            <col
              v-for="column in displayedColumns"
              :key="column.key"
              :class="`col-${column.key}`"
            />
          </colgroup>
          <tbody>
            <tr v-if="connections.length === 0">
              <td :colspan="displayedColumns.length" class="empty-row">No connections captured yet...</td>
            </tr>
            <tr
              v-for="conn in sortedConnections"
              :key="conn.id"
              :class="[getRowClass(conn), { 'active-row': selectedId === conn.id }]"
              @click="selectRow(conn.id)"
            >
              <td
                v-for="column in displayedColumns"
                :key="column.key"
                :class="`cell-${column.key}`"
              >
                <template v-if="column.key === 'time'">
                  {{ new Date(conn.timestamp).toLocaleTimeString() }}
                </template>
                <template v-else-if="column.key === 'inbound'">
                  {{ conn.inbound || '-' }}
                </template>
                <template v-else-if="column.key === 'mode'">
                  {{ conn.mode || '-' }}
                </template>
                <template v-else-if="column.key === 'route'">
                  {{ conn.route || '-' }}
                </template>
                <template v-else-if="column.key === 'clientProto'">
                  {{ getConnectionProto(conn, 'clientProto') }}
                </template>
                <template v-else-if="column.key === 'targetProto'">
                  {{ getConnectionProto(conn, 'targetProto') }}
                </template>
                <template v-else-if="column.key === 'targetHost'">
                  <span :title="conn.targetHost ?? ''">
                    {{ conn.targetHost || '-' }}
                  </span>
                </template>
                <template v-else-if="column.key === 'sent'">
                  {{ formatBytes(conn.outgoingSent) }}
                </template>
                <template v-else-if="column.key === 'received'">
                  {{ formatBytes(conn.outgoingReceived) }}
                </template>
                <template v-else-if="column.key === 'duration'">
                  {{ conn.durationMs !== null ? formatDuration(conn.durationMs) : '-' }}
                </template>
              </td>
            </tr>
          </tbody>
        </table>
        </div>
      </div>

      <!-- splitter between the connections table and the inspector sidebar -->
      <div
        v-if="selectedConnection"
        class="splitter"
        @mousedown="startResize"
      ></div>

      <!-- Right side: Connection inspector sidebar (Appears only when a row is clicked) -->
      <div
        v-if="selectedConnection"
        class="details-sidebar"
        :style="{ width: `${inspectorWidth}px` }"
      >
        <div class="sidebar-header">
          <h4>Connection Inspector</h4>
          <button class="btn-close" @click="selectedId = null">✕</button>
        </div>

        <div class="sidebar-content">
          <div class="info-block">
            <p><strong>Time:</strong> <span class="mono">{{ new Date(selectedConnection.timestamp).toLocaleTimeString() }}</span></p>
            <p><strong>Status:</strong> <span :class="['conn-status', getStatusClass(selectedConnection)]">{{ getStatusLabel(selectedConnection) }}</span></p>
            <p v-if="selectedConnection.failed && selectedConnection.failReason"><strong>Fail Reason:</strong> <span class="mono">{{ selectedConnection.failReason }}</span></p>
            <p><strong>Inbound:</strong> <span class="mono">{{ selectedConnection.inbound || '-' }}</span></p>
            <p><strong>Mode:</strong> <span class="mono">{{ selectedConnection.mode || '-' }}</span></p>
            <p><strong>Route:</strong> <span class="mono">{{ selectedConnection.route || '-' }}</span></p>
            <p><strong>Client Protocol:</strong> <span class="mono">{{ selectedConnection.clientProto || '-' }}</span></p>
            <p><strong>Target Protocol:</strong> <span class="mono">{{ selectedConnection.targetProto || '-' }}</span></p>
            <p><strong>Target Host:</strong> <span class="mono">{{ selectedConnection.targetHost || '-' }}</span></p>
            <p><strong>Upstream Sent:</strong> <span class="mono">{{ formatBytes(selectedConnection.outgoingSent) }}</span></p>
            <p><strong>Upstream Received:</strong> <span class="mono">{{ formatBytes(selectedConnection.outgoingReceived) }}</span></p>
            <p><strong>Downstream Sent:</strong> <span class="mono">{{ formatBytes(selectedConnection.incomingSent) }}</span></p>
            <p><strong>Downstream Received:</strong> <span class="mono">{{ formatBytes(selectedConnection.incomingReceived) }}</span></p>
            <p><strong>Duration:</strong> <span class="mono">{{ selectedConnection.durationMs !== null ? formatDuration(selectedConnection.durationMs) : '-' }}</span></p>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.connection-viewer {
  display: flex;
  flex-direction: column;
  height: calc(100vh - 140px);
  background-color: #1e1e1e;
  border-radius: 8px;
  overflow: hidden;
  box-shadow: 0 4px 12px rgba(0,0,0,0.5);
  color: #d4d4d4;
}
.toolbar {
  display: flex;
  justify-content: space-between;
  align-items: center;
  background-color: #2d2d2d;
  padding: 10px 15px;
  height: 36px;
  border-bottom: 1px solid #3c3c3c;
}
.status-indicator { display: flex; align-items: center; font-size: 14px; }
.dot { width: 10px; height: 10px; border-radius: 50%; margin-right: 8px; }
.dot.online { background-color: #4caf50; }
.dot.offline { background-color: #f44336; }
.btn-clear {
  background: #3c3c3c; color: #fff; border: 1px solid #555;
  padding: 4px 10px; border-radius: 4px; cursor: pointer; font-size: 13px;
}
.btn-clear:hover { background: #444; }

/* Workspace Splitter Layout */
.workspace { display: flex; flex: 1; overflow: hidden; }
.table-container { flex: 1; display: flex; flex-direction: column; overflow: hidden; background-color: #1e1e1e; }
/* Header (column labels + filter inputs) is static; only the records area scrolls.
   scrollbar-gutter: stable on both keeps the column widths aligned with the body scrollbar */
.table-head { overflow: hidden; scrollbar-gutter: stable; }
.table-body { flex: 1; overflow-y: auto; scrollbar-gutter: stable; }

.connections-table { width: 100%; border-collapse: collapse; text-align: left; font-size: 13px; color: #d4d4d4; table-layout: fixed; }
.connections-table th {
  background-color: #252526; color: #858585; font-weight: 600;
  padding: 10px; border-bottom: 1px solid #2d2d2d;
}
/* Width distribution metrics */
.col-time { width: 7%; }
.col-inbound { width: 14%; }
.col-mode { width: 6%; }
.col-route { width: 12%; }
.col-clientProto { width: 8%; }
.col-targetProto { width: 8%; }
.col-targetHost { width: 17%; }
.col-sent { width: 8%; }
.col-received { width: 8%; }
.col-duration { width: 8%; }

.connections-table td { padding: 8px 10px; border-bottom: 1px solid #2d2d2d; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; cursor: pointer; }
.connections-table tbody tr:hover { background-color: #2a2a2a; }
.connections-table tbody tr.conn-active-row:not(.active-row) { background-color: rgba(76, 175, 80, 0.14); }
.connections-table tbody tr.conn-active-row:not(.active-row) td { color: #81c784; }
.connections-table tbody tr.conn-active-row:not(.active-row) td.cell-sent,
.connections-table tbody tr.conn-active-row:not(.active-row) td.cell-received { color: #a5d6a7; }
.connections-table tbody tr.conn-rejected-row:not(.active-row) td { color: #ef7a70; }
.connections-table tbody tr.active-row { background-color: #094771 !important; color: #fff; }
.connections-table tbody tr.active-row td { color: #fff; }

.empty-row { text-align: center; color: #666; padding: 40px !important; font-style: italic; }

.cell-time { color: #858585; font-family: monospace; }
.cell-inbound { color: #e3e3e3; font-family: monospace; }
.cell-mode { color: #e3e3e3; font-family: monospace; }
.cell-route { color: #e3e3e3; font-family: monospace; }
.cell-clientProto { color: #e3e3e3; font-family: monospace; }
.cell-targetProto { color: #e3e3e3; font-family: monospace; }
.cell-targetHost { color: #e3e3e3; font-family: monospace; }
.cell-sent { color: #e3e3e3; font-family: monospace; text-align: right; }
.cell-received { color: #e3e3e3; font-family: monospace; text-align: right; }
.cell-duration { font-family: monospace; text-align: right; padding-right: 15px !important; }

.splitter {
  width: 5px;
  cursor: col-resize;
  background: #2d2d2d;
  flex-shrink: 0;
}

.splitter:hover {
  background: #007acc;
}

/* Side panel layout styles */
.details-sidebar {
  min-width: 250px;
  max-width: 1200px;
  flex-shrink: 0;
  overflow: scroll;
}
.sidebar-header {
  display: flex;
  justify-content: space-between;
  align-items: center;
  padding: 10px 15px;
  background-color: #2d2d2d;
  border-bottom: 1px solid #3c3c3c;
}
.sidebar-header h4 { margin: 0; font-size: 13px; color: #4caf50; text-transform: uppercase; }
.btn-close { background: none; border: none; color: #aaa; cursor: pointer; font-size: 14px; }
.btn-close:hover { color: #fff; }

.sidebar-content { flex: 1; overflow-y: auto; padding: 15px; font-size: 12px; }
.info-block { padding-bottom: 10px; }
.info-block p { margin: 4px 0; color: #aaa; }
.mono { font-family: monospace; color: #fff; }

/* Connection status colors */
.conn-status { font-family: monospace; font-weight: 600; }
.conn-status-connected { color: #4caf50; }
.conn-status-closed { color: #858585; }
.conn-status-rejected { color: #ef5350; }

.status-indicator .capture-btn {
  background: #3c3c3c;
  color: #fff;
  border: 1px solid #555;
  padding: 5px 12px;
  margin-left: 15px;
  border-radius: 4px;
  cursor: pointer;
  font-family: inherit;
  font-size: 13px;
  transition: all 0.2s ease;
  display: inline-flex;
  align-items: center;
  gap: 6px;
}
.status-indicator .capture-btn:hover {
  filter: brightness(1.2);
}
.status-indicator .capture-btn.active {
  background-color: rgba(76, 175, 80, 0.15);
  border-color: #4caf50;
  color: #4caf50;
}
.status-indicator .capture-btn.paused {
  background-color: rgba(244, 67, 54, 0.1);
  border-color: #f44336;
  color: #ef5350;
}
.columns-menu {
  position: relative;
  display: inline-block;
}
.btn-columns {
  background: #3c3c3c;
  color: #fff;
  border: 1px solid #555;
  padding: 4px 10px;
  border-radius: 4px;
  cursor: pointer;
  font-size: 13px;
}
.btn-columns:hover {
  background: #444;
}
.columns-menu:hover .columns-popup {
  display: block;
}
.columns-popup {
  display: none;
  position: absolute;
  top: calc(100%);
  right: 0;
  z-index: 100;

  min-width: 180px;
  max-height: 350px;
  overflow-y: auto;

  background: #252526;
  border: 1px solid #3c3c3c;
  border-radius: 6px;
  box-shadow: 0 6px 16px rgba(0,0,0,.5);

  padding: 6px 0;
}
.columns-popup label {
  display: flex;
  align-items: center;
  gap: 8px;

  padding: 6px 12px;
  cursor: pointer;
  user-select: none;
  font-size: 13px;
  color: #ddd;
}
.columns-popup label:hover {
  background: #2d2d2d;
}
.columns-popup input {
  margin: 0;
}
.controls div, .controls button {
  margin-left: 10px;
}
.active-first-toggle {
  display: inline-flex;
  align-items: center;
  gap: 6px;

  font-size: 13px;
  color: #ddd;
  cursor: pointer;
  user-select: none;

  margin-left: 16px;
}
.active-first-toggle input {
  margin: 0;
  cursor: pointer;
}
.filters-row th {
    padding: 4px;
    background: #1f1f1f;
    border-bottom: 1px solid #2d2d2d;
}

.column-filter {
    width: 100%;
    box-sizing: border-box;

    background: #2d2d2d;
    color: #ddd;

    border: 1px solid #444;
    border-radius: 3px;

    padding: 3px 6px;
    font-size: 12px;
}

.column-filter:focus {
    outline: none;
    border-color: #007acc;
}
</style>
