<template>
    <div class="w-full p-4">
        <div
            class="bg-secondary border-field flex h-[calc(100vh-9.5rem)] min-h-[26rem] flex-col overflow-hidden rounded-lg border">
            <div
                class="border-field flex flex-wrap items-center justify-between gap-3 border-b px-4 py-3">
                <h1 class="text-primary-content text-lg font-semibold">
                    {{ translate('settings.logs.systemLogs') }}
                </h1>
                <div class="flex flex-wrap items-center gap-2">
                    <select
                        v-model="filterOptions.logLevel"
                        :aria-label="translate('settings.logs.level')"
                        class="bg-primary border-field text-primary-content focus:ring-accent rounded-md border px-2.5 py-1.5 text-sm outline-hidden focus:ring-2">
                        <option value="all">
                            {{ translate('settings.logs.allLevels') }}
                        </option>
                        <option value="information">
                            {{ translate('settings.logs.information') }}
                        </option>
                        <option value="warning">
                            {{ translate('settings.logs.warning') }}
                        </option>
                        <option value="error">{{ translate('settings.logs.error') }}</option>
                    </select>

                    <input
                        v-model="searchQuery"
                        type="text"
                        :placeholder="translate('settings.logs.searchPlaceholder')"
                        class="bg-primary border-field text-primary-content placeholder:text-secondary-content/60 focus:ring-accent w-44 rounded-md border px-2.5 py-1.5 text-sm outline-hidden transition-all focus:ring-2 sm:w-52" />

                    <div class="flex items-center gap-2">
                        <button
                            type="button"
                            class="border-field bg-primary text-primary-content hover:bg-tertiary focus-visible:ring-accent cursor-pointer rounded-md border px-3 py-1.5 text-sm font-medium transition-colors focus-visible:ring-2 focus-visible:outline-hidden"
                            @click="exportLogs">
                            {{ translate('settings.logs.export') }}
                        </button>
                        <button
                            type="button"
                            class="focus-visible:ring-accent cursor-pointer rounded-md border px-3 py-1.5 text-sm font-medium transition-colors focus-visible:ring-2 focus-visible:outline-hidden"
                            :class="
                                isPaused
                                    ? 'border-success/50 bg-success-soft text-success hover:bg-success/20'
                                    : 'border-warning/50 bg-warning-soft text-warning hover:bg-warning/20'
                            "
                            @click="togglePause">
                            {{
                                isPaused
                                    ? translate('settings.logs.resume')
                                    : translate('settings.logs.pause')
                            }}
                        </button>
                        <button
                            type="button"
                            class="border-danger/50 bg-danger-soft text-danger hover:bg-danger/20 focus-visible:ring-accent cursor-pointer rounded-md border px-3 py-1.5 text-sm font-medium transition-colors focus-visible:ring-2 focus-visible:outline-hidden"
                            @click="clearLogs">
                            {{ translate('settings.logs.clear') }}
                        </button>
                    </div>
                </div>
            </div>

            <div
                class="border-field bg-tertiary text-secondary-content hidden grid-cols-12 border-b text-xs font-semibold tracking-wide uppercase md:grid">
                <div class="col-span-2 px-4 py-2 lg:col-span-1">
                    {{ translate('settings.logs.time') }}
                </div>
                <div class="col-span-2 px-4 py-2 lg:col-span-1">
                    {{ translate('settings.logs.level') }}
                </div>
                <div class="col-span-3 px-4 py-2">
                    {{ translate('settings.logs.source') }}
                </div>
                <div class="col-span-5 px-4 py-2 lg:col-span-7">
                    {{ translate('settings.logs.message') }}
                </div>
            </div>

            <div
                ref="logContainer"
                class="bg-primary text-primary-content min-h-0 flex-1 overflow-x-hidden overflow-y-auto font-mono text-xs sm:text-sm">
                <div
                    v-if="filteredLogs.length === 0"
                    class="flex h-full items-center justify-center p-6">
                    <div
                        class="text-secondary-content flex flex-col items-center gap-2 text-center">
                        <LogIcon class="size-6 opacity-50" aria-hidden="true" />
                        <span class="font-sans text-sm">
                            {{ translate('settings.logs.waitingForLogs') }}
                        </span>
                    </div>
                </div>

                <div class="log-list">
                    <div v-for="log in displayedLogs" :key="log.uniqueId" class="log-entry">
                        <div
                            class="hover:bg-secondary/40 border-field/60 grid grid-cols-1 gap-1 border-b px-4 py-2 transition-colors md:grid-cols-12 md:gap-0 md:px-0">
                            <div
                                class="text-secondary-content flex items-center gap-2 md:col-span-2 md:block md:px-4 lg:col-span-1">
                                <span class="tabular-nums">{{ log.formattedTime }}</span>
                                <span
                                    :class="getLogLevelBadgeClass(log.logLevel)"
                                    class="rounded px-1.5 py-0.5 text-[11px] font-medium md:hidden">
                                    {{ log.logLevel.toUpperCase() }}
                                </span>
                            </div>
                            <div class="hidden md:col-span-2 md:block md:px-4 lg:col-span-1">
                                <span
                                    :class="getLogLevelBadgeClass(log.logLevel)"
                                    class="rounded px-2 py-0.5 text-xs font-medium">
                                    {{ log.logLevel.toUpperCase() }}
                                </span>
                            </div>
                            <div class="text-info truncate md:col-span-3 md:px-4">
                                {{ log.formattedSource }}
                            </div>
                            <div
                                class="break-words md:col-span-5 md:px-4 lg:col-span-7"
                                v-html="log.formattedMessageHtml"></div>
                        </div>

                        <div
                            v-if="log.stackTrace"
                            class="border-field/60 bg-danger-soft/40 border-b py-2 pr-4 pl-6 text-xs md:pl-12">
                            <pre class="whitespace-pre-wrap">{{ log.stackTrace }}</pre>
                        </div>
                    </div>
                </div>
            </div>

            <div
                class="border-field bg-secondary text-secondary-content flex flex-wrap items-center justify-between gap-2 border-t px-4 py-2 text-xs sm:text-sm">
                <div class="flex flex-wrap items-center gap-4">
                    <div class="tabular-nums">
                        {{ translate('settings.logs.totalEntries') }}: {{ filteredLogs.length }}
                    </div>
                    <div class="flex items-center gap-2">
                        <label for="logs-max-select">
                            {{ translate('settings.logs.maxLogs') }}:
                        </label>
                        <select
                            id="logs-max-select"
                            v-model="maxLogs"
                            class="bg-primary border-field text-primary-content rounded border px-1.5 py-0.5 text-xs">
                            <option :value="500">500</option>
                            <option :value="1000">1000</option>
                            <option :value="2000">2000</option>
                        </select>
                    </div>
                </div>
                <div>
                    {{ translate('settings.logs.autoScroll') }}:
                    <span
                        :class="
                            autoScroll ? 'text-success font-medium' : 'text-danger font-medium'
                        ">
                        {{
                            autoScroll
                                ? translate('settings.logs.enabled')
                                : translate('settings.logs.disabled')
                        }}
                    </span>
                </div>
            </div>
        </div>
    </div>
</template>

<script setup lang="ts">
import { computed, nextTick, onMounted, onUnmounted, ref, watch } from 'vue'
import { IFilterOptions, ILogEntry } from '@/ts'
import services from '@/services'
import LogIcon from '@/components/icons/LogIcon.vue'

interface ILogEntryNormalized extends ILogEntry {
    uniqueId: string
    searchText: string
    formattedMessageHtml: string
    logLevelNormalized: string
}

const DISPLAY_WINDOW_SIZE = 150
const LOG_FLUSH_DELAY_MS = 250

const logs = ref<ILogEntryNormalized[]>([])
const pendingLogs = ref<ILogEntryNormalized[]>([])
const autoScroll = ref(true)
const isPaused = ref(false)
const maxLogs = ref(1000)
const searchQuery = ref('')
const logContainer = ref<HTMLElement | null>(null)
const filterOptions = ref<IFilterOptions>({
    logLevel: 'all'
})

const logOccurrences = new Map<string, number>()
const clearedLogKeys = new Set<string>()
const incomingLogBuffer: ILogEntry[] = []
let logStream: EventSource | null = null
let logFlushTimer: ReturnType<typeof setTimeout> | null = null

const normalizedSearchQuery = computed(() => searchQuery.value.trim().toLowerCase())

const filteredLogs = computed(() => {
    return logs.value.filter((log) => {
        if (filterOptions.value.logLevel !== 'all') {
            if (log.logLevelNormalized !== filterOptions.value.logLevel.toLowerCase()) {
                return false
            }
        }

        if (normalizedSearchQuery.value && !log.searchText.includes(normalizedSearchQuery.value)) {
            return false
        }

        return true
    })
})

const displayedLogs = computed(() => {
    const startIndex = Math.max(0, filteredLogs.value.length - DISPLAY_WINDOW_SIZE)
    return filteredLogs.value.slice(startIndex)
})

const escapeHtml = (unsafe: string): string => {
    return unsafe
        .replace(/&/g, '&amp;')
        .replace(/</g, '&lt;')
        .replace(/>/g, '&gt;')
        .replace(/"/g, '&quot;')
        .replace(/'/g, '&#039;')
}

const formatLogMessage = (message: string): string => {
    let formattedMessage = escapeHtml(message)

    formattedMessage = formattedMessage
        .replace(/\|Green\|([^|]*)\|\/Green\|/g, '<span class="text-success">$1</span>')
        .replace(/\|Red\|([^|]*)\|\/Red\|/g, '<span class="text-danger">$1</span>')
        .replace(/\|Orange\|([^|]*)\|\/Orange\|/g, '<span class="text-warning">$1</span>')

    formattedMessage = formattedMessage.replace(
        /&#039;([A-Z_]+)&#039;/g,
        '<span class="text-accent">\'$1\'</span>'
    )

    return formattedMessage
}

const buildLogFingerprint = (log: ILogEntry): string => {
    return [
        log.timestamp ?? '',
        log.formattedDate ?? '',
        log.formattedTime ?? '',
        log.logLevel ?? '',
        log.category ?? '',
        log.message ?? ''
    ].join('|')
}

const buildSnapshotLogKey = (log: ILogEntry, occurrences: Map<string, number>): string => {
    const fingerprint = buildLogFingerprint(log)
    const occurrence = (occurrences.get(fingerprint) ?? 0) + 1
    occurrences.set(fingerprint, occurrence)
    return `${fingerprint}|${occurrence}`
}

const buildNextLogKey = (log: ILogEntry): string => {
    return buildSnapshotLogKey(log, logOccurrences)
}

const buildNormalizedLogEntry = (log: ILogEntry, uniqueId: string): ILogEntryNormalized => {
    const message = log.message || ''
    const source = log.formattedSource || ''
    const category = log.category || ''
    const level = log.logLevel || 'Information'

    return {
        ...log,
        logLevel: level,
        uniqueId,
        searchText: `${message} ${source} ${category} ${level}`.toLowerCase(),
        formattedMessageHtml: formatLogMessage(message),
        logLevelNormalized: level.toLowerCase()
    }
}

const buildNormalizedSnapshot = (recentLogs: ILogEntry[]): ILogEntryNormalized[] => {
    logOccurrences.clear()
    return recentLogs.map((log) => buildNormalizedLogEntry(log, buildNextLogKey(log)))
}

const getLogLevelBadgeClass = (level: string): string => {
    const levelLower = level.toLowerCase()
    if (levelLower.includes('error')) return 'bg-danger-soft text-danger'
    if (levelLower.includes('warning')) return 'bg-warning-soft text-warning'
    if (levelLower.includes('information')) return 'bg-success-soft text-success'
    return 'bg-info-soft text-info'
}

const scrollToBottom = async () => {
    if (autoScroll.value && logContainer.value && !isPaused.value) {
        await nextTick()
        logContainer.value.scrollTop = logContainer.value.scrollHeight
    }
}

const appendLogs = (currentLogs: ILogEntryNormalized[], newLogs: ILogEntryNormalized[]) => {
    const merged = [...currentLogs, ...newLogs]
    if (merged.length > maxLogs.value) {
        return merged.slice(merged.length - maxLogs.value)
    }

    return merged
}

const pruneClearedLogKeys = (snapshotLogs: ILogEntryNormalized[]) => {
    const snapshotKeys = new Set(snapshotLogs.map((log) => log.uniqueId))
    for (const key of clearedLogKeys) {
        if (!snapshotKeys.has(key)) {
            clearedLogKeys.delete(key)
        }
    }
}

const applySnapshotLogs = (snapshotLogs: ILogEntryNormalized[]) => {
    pruneClearedLogKeys(snapshotLogs)
    const visibleLogs = snapshotLogs.filter((log) => !clearedLogKeys.has(log.uniqueId))

    if (isPaused.value) {
        pendingLogs.value = visibleLogs
        return
    }

    logs.value = visibleLogs
    void scrollToBottom()
}

const flushIncomingLogs = () => {
    logFlushTimer = null

    if (incomingLogBuffer.length === 0) {
        return
    }

    const normalizedLogs = incomingLogBuffer
        .splice(0)
        .map((log) => buildNormalizedLogEntry(log, buildNextLogKey(log)))
        .filter((log) => !clearedLogKeys.has(log.uniqueId))

    if (normalizedLogs.length === 0) {
        return
    }

    if (isPaused.value) {
        pendingLogs.value = appendLogs(pendingLogs.value, normalizedLogs)
        return
    }

    logs.value = appendLogs(logs.value, normalizedLogs)
    void scrollToBottom()
}

const appendIncomingLog = (log: ILogEntry) => {
    incomingLogBuffer.push(log)

    if (logFlushTimer) {
        return
    }

    logFlushTimer = setTimeout(flushIncomingLogs, LOG_FLUSH_DELAY_MS)
}

const loadInitialLogs = async () => {
    const recentLogs = await services.logs.getRecent<ILogEntry[]>(maxLogs.value)
    applySnapshotLogs(buildNormalizedSnapshot(recentLogs))
}

const startLogStream = () => {
    if (logStream) {
        logStream.close()
    }

    logStream = services.logs.getStream(false)
    logStream.onmessage = (event) => {
        try {
            const log = JSON.parse(event.data) as ILogEntry
            appendIncomingLog(log)
        } catch (error) {
            console.error('Failed to parse log stream entry:', error)
        }
    }

    logStream.onerror = (error) => {
        console.warn('Log stream connection issue, waiting for browser reconnect:', error)
    }
}

const togglePause = () => {
    isPaused.value = !isPaused.value
    if (!isPaused.value && pendingLogs.value.length > 0) {
        logs.value = pendingLogs.value
        pendingLogs.value = []
        void scrollToBottom()
    }
}

const clearLogs = () => {
    for (const log of [...logs.value, ...pendingLogs.value]) {
        clearedLogKeys.add(log.uniqueId)
    }
    logs.value = []
    pendingLogs.value = []
}

const exportLogs = () => {
    const timestamp = new Date().toISOString().replace(/[:.]/g, '-')
    const filename = `system-logs-${timestamp}.txt`

    let exportContent = 'System Logs Export\n'
    exportContent += `Generated: ${new Date().toLocaleString()}\n`
    exportContent += `Total Entries: ${filteredLogs.value.length}\n`
    exportContent += `${'='.repeat(80)}\n\n`

    filteredLogs.value.forEach((log) => {
        exportContent += `[${log.formattedDate} ${log.formattedTime}] [${log.logLevel}] [${log.category}] ${log.message}\n`

        if (log.stackTrace) {
            exportContent += `Stack Trace:\n${log.stackTrace}\n`
        }

        exportContent += '\n'
    })

    const blob = new Blob([exportContent], { type: 'text/plain' })
    const url = window.URL.createObjectURL(blob)
    const link = document.createElement('a')
    link.href = url
    link.download = filename
    document.body.appendChild(link)
    link.click()
    document.body.removeChild(link)
    window.URL.revokeObjectURL(url)
}

watch(
    filterOptions,
    () => {
        void scrollToBottom()
    },
    { deep: true }
)

watch(maxLogs, (newValue) => {
    if (logs.value.length > newValue) {
        logs.value = logs.value.slice(logs.value.length - newValue)
    }

    if (pendingLogs.value.length > newValue) {
        pendingLogs.value = pendingLogs.value.slice(pendingLogs.value.length - newValue)
    }
})

onMounted(async () => {
    await loadInitialLogs()
    startLogStream()
})

onUnmounted(() => {
    if (logFlushTimer) {
        clearTimeout(logFlushTimer)
        logFlushTimer = null
    }
    incomingLogBuffer.splice(0)

    if (logStream) {
        logStream.close()
        logStream = null
    }
})
</script>
