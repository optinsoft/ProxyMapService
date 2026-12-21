<script setup lang="ts">
import { ref, computed, onMounted, onUnmounted, nextTick, watch } from 'vue'
import type { LogEntry } from '../types/log'

const props = defineProps<{
  logs: LogEntry[],
  isConnected: boolean,
  isCapturing: boolean
}>()

const emit = defineEmits<{
  (e: 'clear-logs'): void,
  (e: 'toggle-capture'): void
}>()

const filterLevel = ref<string>('All')
const logsContainer = ref<HTMLDivElement | null>(null)

// Persist a plain boolean ("true"/"false"), defaulting to off when missing/invalid.
const NEWEST_FIRST_STORAGE_KEY = 'logsNewestFirst'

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

// Newest first: reverse the (chronological) list, so the latest entries are on top.
const displayLogs = computed(() => {
  if (!newestFirst.value) return props.logs
  return [...props.logs].reverse()
})

const getLogClass = (level: LogEntry['level']): string => {
  switch (level) {
    case 'Debug': return 'text-gray-400'
    case 'Information': return 'text-green-400'
    case 'Warning': return 'text-yellow-400'
    case 'Error': return 'text-red-500 font-bold'
    case 'Critical': return 'text-red-100 bg-red-800 px-1 font-bold'
    default: return 'text-white'
  }
}

const formatTime = (timestamp: string): string => {
  return new Date(timestamp).toLocaleTimeString()
}

const scrollToBottom = async (): Promise<void> => {
  await nextTick()
  if (logsContainer.value) {
    logsContainer.value.scrollTop = logsContainer.value.scrollHeight
  }
}

const scrollToTop = async (): Promise<void> => {
  await nextTick()
  if (logsContainer.value) {
    logsContainer.value.scrollTop = 0
  }
}

watch(() => props.logs, () => {
  // Keep the newest entry in view regardless of the display order.
  if (newestFirst.value) {
    scrollToTop()
  } else {
    scrollToBottom()
  }
}, { deep: true })

watch(newestFirst, (value) => {
  if (value) {
    scrollToTop()
  } else {
    scrollToBottom()
  }
})

const handleClear = (): void => {
  emit('clear-logs')
}

const handleToggle = (): void => {
  emit('toggle-capture')
}

</script>

<template>
  <div class="log-viewer">
    <div class="toolbar">
      <div class="status-indicator">
        <span :class="['dot', isConnected ? 'online' : 'offline']"></span>
        {{ isConnected ? 'Connected' : 'Disconnected' }}
        
        <button 
          @click="handleToggle" 
          :class="['capture-btn', isCapturing ? 'active' : 'paused']"
        >
          {{ isCapturing ? '⏸️ Pause Capture' : '▶️ Resume Capture' }}
        </button>
      </div>

      <div class="controls">
        <label class="newest-first-toggle">
          <input
            type="checkbox"
            v-model="newestFirst"
          >
          Newest first
        </label>
        <select v-model="filterLevel">
          <option value="All">All levels</option>
          <option value="Debug">Debug</option>
          <option value="Information">Information</option>
          <option value="Warning">Warning</option>
          <option value="Error">Error</option>
        </select>
        <button class="btn-clear" @click="handleClear">Clear</button>
      </div>
    </div>

    <div class="console" ref="logsContainer">
      <div v-if="logs.length === 0" class="empty-msg">
        Waiting for logs...
      </div>
      
      <div 
        v-for="(log, index) in displayLogs" 
        :key="index"
        v-show="filterLevel === 'All' || log.level === filterLevel"
        :data-row-number="index + 1"
        class="log-line"
      >
        <span class="time">[{{ formatTime(log.timestamp) }}]</span>
        <span :class="['level', getLogClass(log.level)]">[{{ log.level.toUpperCase() }}]</span>
        <!-- span class="category">{{ log.category }}:</span -->
        <span class="message">{{ log.message }}</span>
        
        <div v-if="log.exception" class="exception">
          {{ log.exception }}
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.log-viewer {
  display: flex;
  flex-direction: column;
  height: calc(100vh - 140px);
  background-color: #1e1e1e;
  color: #d4d4d4;
  border-radius: 8px;
  overflow: hidden;
  box-shadow: 0 4px 12px rgba(0,0,0,0.5);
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
.controls select, .controls button {
  background: #3c3c3c;
  color: #fff;
  border: 1px solid #555;
  padding: 5px 10px;
  margin-left: 10px;
  border-radius: 4px;
  cursor: pointer;
}
.newest-first-toggle {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  margin-right: 4px;

  font-size: 13px;
  color: #ddd;
  cursor: pointer;
  user-select: none;
}
.newest-first-toggle input {
  margin: 0;
  cursor: pointer;
}
.console { 
  flex: 1; 
  padding: 15px; 
  overflow-y: auto; 
  font-family: 'Courier New', Courier, monospace;
  font-size: 13px; 
  line-height: 1.5; 
}
.empty-msg { color: #666; text-align: center; margin-top: 20px; }
.log-line { margin-bottom: 4px; white-space: pre-wrap; word-break: break-all; }
.time { color: #858585; margin-right: 5px; }
.level { margin-right: 5px; }
.category { color: #569cd6; margin-right: 5px; }
.message { color: #e3e3e3; }
.exception { color: #f44336; padding-left: 20px; font-size: 12px; margin-top: 2px; }
.text-gray-400 { color: #9e9e9e; }
.text-green-400 { color: #4caf50; }
.text-yellow-400 { color: #ffeb3b; }
.text-red-500 { color: #f44336; font-weight: bold; }
.text-red-100 { color: #ffebee; }
.bg-red-800 { background-color: #c62828; border-radius: 2px; }
.px-1 { padding-left: 4px; padding-right: 4px; }
.font-bold { font-weight: bold; }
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
</style>