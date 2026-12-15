<script setup lang="ts">
import { ref, computed, onMounted, onUnmounted } from 'vue'
import { useI18n } from '@/plugins/i18n'
import CheckMarkCicleIcon from '@/components/icons/CheckMarkCicleIcon.vue'
import ExclamationIcon from '@/components/icons/ExclamationIcon.vue'
import RefreshIcon from '@/components/icons/RefreshIcon.vue'
import TriggerJob from '@/components/common/TriggerJob.vue'
import { useScheduleStore } from '@/store/schedule'
import services from '@/services'

const { translate } = useI18n()
const scheduleStore = useScheduleStore()

interface JobInfo {
    id: string
    name: string
    jobName?: string
    state: string
    progress?: number
    cron?: string
    lastExecution?: string
    nextExecution?: string
    scheduledAt?: string
    startedAt?: string
    failedAt?: string
    completedAt?: string
    error?: string
    queue?: string
}

interface RawJobInfo {
    Id?: string
    id?: string
    Name?: string
    name?: string
    JobName?: string
    jobName?: string
    State?: string
    state?: string
    Progress?: number
    progress?: number
    Cron?: string
    cron?: string
    LastExecution?: string
    lastExecution?: string
    NextExecution?: string
    nextExecution?: string
    ScheduledAt?: string
    scheduledAt?: string
    StartedAt?: string
    startedAt?: string
    FailedAt?: string
    failedAt?: string
    CompletedAt?: string
    completedAt?: string
    ErrorMessage?: string
    errorMessage?: string
    error?: string
    Queue?: string
    queue?: string
}

interface JobListResponse {
    jobs?: RawJobInfo[]
    Jobs?: RawJobInfo[]
}

const jobs = ref<JobInfo[]>([])
const failedJobsList = ref<JobInfo[]>([])
const failedJobsTotal = ref(0)
const failedJobsOffset = ref(0)
const hasMoreFailedJobs = ref(false)
const isLoading = ref(false)
const localLoading = ref(false)
const isClearingFailed = ref(false)
const isLoadingMoreFailed = ref(false)
const error = ref<string | null>(null)
const now = ref(Date.now())

const fetchJobs = async () => {
    isLoading.value = true
    localLoading.value = true
    error.value = null

    try {
        const data = await services.dashboard.getJobs<JobListResponse | RawJobInfo[]>()
        const rawJobs = Array.isArray(data) ? data : data.jobs || data.Jobs || []

        jobs.value = rawJobs.map((job) => ({
            id: job.Id || job.id || '',
            name: job.Name || job.name || '',
            jobName: job.JobName || job.jobName,
            state: (job.State || job.state || '').toLowerCase(),
            progress: job.Progress || job.progress,
            cron: job.Cron || job.cron,
            startedAt: job.StartedAt || job.startedAt,
            lastExecution: job.LastExecution || job.lastExecution,
            nextExecution: job.NextExecution || job.nextExecution,
            scheduledAt: job.ScheduledAt || job.scheduledAt,
            failedAt: job.FailedAt || job.failedAt,
            completedAt: job.CompletedAt || job.completedAt,
            error: job.ErrorMessage || job.error,
            queue: job.Queue || job.queue
        }))

        await fetchFailedJobs(0, 10)
    } catch (e) {
        error.value = translate('statistics.fetchFailed')
        console.error('Failed to fetch job queue:', e)
    } finally {
        isLoading.value = false
        setTimeout(() => {
            localLoading.value = false
        }, 500)
    }
}

const fetchFailedJobs = async (offset: number, limit: number) => {
    try {
        const response = await services.dashboard.getFailedJobs(offset, limit)
        const normalizedJobs = response.jobs.map((job) => {
            const failedJob = job as RawJobInfo
            return {
                id: failedJob.Id || failedJob.id || '',
                name: failedJob.Name || failedJob.name || '',
                jobName: failedJob.JobName || failedJob.jobName,
                state: 'failed',
                failedAt: failedJob.FailedAt || failedJob.failedAt,
                error: failedJob.ErrorMessage || failedJob.errorMessage || failedJob.error
            }
        })

        if (offset === 0) {
            failedJobsList.value = normalizedJobs
        } else {
            failedJobsList.value = [...failedJobsList.value, ...normalizedJobs]
        }

        failedJobsTotal.value = response.totalCount
        failedJobsOffset.value = offset + limit
        hasMoreFailedJobs.value = response.hasMore
    } catch (e) {
        console.error('Failed to fetch failed jobs:', e)
    }
}

const loadMoreFailedJobs = async () => {
    if (isLoadingMoreFailed.value || !hasMoreFailedJobs.value) return
    isLoadingMoreFailed.value = true
    try {
        await fetchFailedJobs(failedJobsOffset.value, 10)
    } finally {
        isLoadingMoreFailed.value = false
    }
}

const clearFailedJobs = async () => {
    isClearingFailed.value = true
    try {
        await services.dashboard.clearFailedJobs()
        failedJobsList.value = []
        failedJobsTotal.value = 0
        hasMoreFailedJobs.value = false
        await fetchJobs()
    } catch (e) {
        console.error('Failed to clear failed jobs:', e)
    } finally {
        isClearingFailed.value = false
    }
}

const refreshInterval = ref<number | null>(null)
const countdownInterval = ref<number | null>(null)
const refreshJobs = () => {
    if (!isLoading.value) {
        void fetchJobs()
    }
}

onMounted(() => {
    fetchJobs()
    refreshInterval.value = window.setInterval(refreshJobs, 10000)
    countdownInterval.value = window.setInterval(() => {
        now.value = Date.now()
    }, 1000)
})

onUnmounted(() => {
    if (refreshInterval.value) {
        clearInterval(refreshInterval.value)
    }
    if (countdownInterval.value) {
        clearInterval(countdownInterval.value)
    }
})

const runningJobs = computed(() => jobs.value.filter((j) => j.state === 'running'))

const jobDisplayNames: Record<string, string> = {
    AutomatedTranslationJob: 'schedule.jobDisplay.automatedTranslation',
    CustomSourceScanJob: 'schedule.jobDisplay.customSources',
    SyncMovieJob: 'schedule.jobDisplay.syncMovies',
    SyncShowJob: 'schedule.jobDisplay.syncShows',
    CleanupJob: 'schedule.jobDisplay.cleanup',
    UploadWorkspaceCleanupJob: 'schedule.jobDisplay.uploadCleanup',
    StatisticsJob: 'schedule.jobDisplay.statistics',
    RetryFailedRequestsJob: 'schedule.jobDisplay.retryFailed',
    UnknownLanguageDetectionJob: 'schedule.jobDisplay.languageDetection',
    SubtitleOcrJob: 'schedule.jobDisplay.subtitleOcr',
    LibraryCheckJob: 'schedule.jobDisplay.libraryCheck',
    SubtitleLanguageContradictionJob: 'schedule.jobDisplay.subtitleLanguageCheck',
    VerifyAssIntegrityJob: 'schedule.jobDisplay.verifyAssIntegrity',
    WebhookJob: 'schedule.jobDisplay.webhook'
}

const humanizeJobName = (raw: string): string => {
    const withoutSuffix = raw.replace(/Job$/, '')
    return withoutSuffix.replace(/([a-z0-9])([A-Z])/g, '$1 $2').trim() || raw
}

const jobPriority = (jobName: string): number => {
    if (jobName === 'SyncShowJob') return 1
    if (jobName === 'SyncMovieJob') return 2
    if (jobName === 'AutomatedTranslationJob') return 3
    if (jobName === 'CustomSourceScanJob') return 4
    if (jobName === 'CleanupJob') return 5
    if (jobName === 'UploadWorkspaceCleanupJob') return 6
    if (jobName === 'StatisticsJob') return 7
    if (jobName === 'RetryFailedRequestsJob') return 8
    if (jobName === 'UnknownLanguageDetectionJob') return 9
    return 99
}

const scheduledJobs = computed(() => {
    return jobs.value
        .filter((j) => j.state === 'scheduled' && j.jobName)
        .sort((a, b) => {
            const timeA = a.nextExecution ? new Date(a.nextExecution).getTime() : Infinity
            const timeB = b.nextExecution ? new Date(b.nextExecution).getTime() : Infinity
            if (timeA !== timeB) return timeA - timeB
            return jobPriority(a.jobName || '') - jobPriority(b.jobName || '')
        })
})

const getCountdown = (dateStr?: string): { text: string; seconds: number } => {
    if (!dateStr) return { text: '', seconds: 0 }
    const target = new Date(dateStr).getTime()
    const diff = target - now.value
    const seconds = Math.floor(diff / 1000)

    if (diff <= 0) return { text: translate('statistics.now'), seconds: 0 }

    const mins = Math.floor(seconds / 60)
    const secs = seconds % 60
    const hours = Math.floor(mins / 60)
    const days = Math.floor(hours / 24)

    if (days > 0) {
        const remainingHours = hours % 24
        if (remainingHours > 0) return { text: `${days}d ${remainingHours}h`, seconds }
        return { text: `${days}d`, seconds }
    }
    if (hours > 0) {
        const remainingMins = mins % 60
        if (remainingMins > 0) return { text: `${hours}h ${remainingMins}m`, seconds }
        return { text: `${hours}h`, seconds }
    }
    if (mins > 0) return { text: `${mins}m ${secs}s`, seconds }
    return { text: `${secs}s`, seconds }
}

const formatDuration = (dateStr?: string): string => {
    if (!dateStr) return ''
    const diff = Date.now() - new Date(dateStr).getTime()
    const minutes = Math.max(0, Math.floor(diff / 60000))
    const hours = Math.floor(diff / 3600000)

    if (minutes < 1) return translate('statistics.justStarted')
    if (minutes < 60) return `${minutes}m`
    return `${hours}h ${minutes % 60}m`
}

const formatCron = (cron?: string): string => {
    if (!cron) return ''
    const parts = cron.trim().split(/\s+/)
    if (parts.length === 5) {
        const [min, hour, dom, month, dow] = parts
        const everyMin = /^\*\/(\d+)$/.exec(min)
        if (everyMin && hour === '*' && dom === '*' && month === '*' && dow === '*') {
            return `${everyMin[1]}m`
        }
        const everyHour = /^\*\/(\d+)$/.exec(hour)
        if (min === '0' && everyHour && dom === '*' && month === '*' && dow === '*') {
            return `${everyHour[1]}h`
        }
        if (min === '0' && hour === '*' && dom === '*' && month === '*' && dow === '*') {
            return '1h'
        }
        if (/^\d+$/.test(min) && /^\d+$/.test(hour) && dom === '*' && month === '*') {
            const hh = hour.padStart(2, '0')
            const mm = min.padStart(2, '0')
            if (dow === '*') return `${hh}:${mm}`
            if (dow === '0') return '1w'
        }
    }
    return cron
}

const getJobDisplayName = (job: JobInfo): string => {
    const id = job.jobName || job.name
    const key = jobDisplayNames[id]
    return key ? translate(key) : humanizeJobName(id)
}

const triggerJob = async (jobName: string) => {
    await scheduleStore.startJob(jobName)
    setTimeout(fetchJobs, 1000)
}
</script>

<template>
    <div class="flex h-full flex-col">
        <div class="mb-3 flex items-center justify-between gap-2">
            <h3 class="text-primary-content/70 truncate text-sm font-medium">
                {{ translate('statistics.jobQueue') }}
            </h3>
            <div class="flex shrink-0 items-center gap-2">
                <router-link
                    to="/settings/tasks"
                    class="text-secondary-content hover:text-primary-content text-xs transition-colors">
                    {{ translate('statistics.viewAll') }}
                </router-link>
                <button
                    type="button"
                    :disabled="isLoading"
                    class="text-secondary-content hover:text-primary-content cursor-pointer p-1 transition-colors"
                    :aria-label="translate('statistics.refresh')"
                    :title="translate('statistics.refresh')"
                    @click="fetchJobs">
                    <RefreshIcon
                        class="size-4"
                        :class="{ 'animate-spin': localLoading || isLoading }" />
                </button>
            </div>
        </div>

        <div v-if="error" class="text-danger py-4 text-center text-sm">
            {{ error }}
        </div>

        <div
            v-else-if="jobs.length === 0 && failedJobsList.length === 0"
            class="text-secondary-content flex flex-1 flex-col items-center justify-center gap-2 text-sm">
            <CheckMarkCicleIcon class="text-success size-5" aria-hidden="true" />
            <span>{{ translate('statistics.noJobs') }}</span>
        </div>

        <div v-else class="min-h-0 flex-1 space-y-4 overflow-y-auto pr-1">
            <div v-if="runningJobs.length > 0">
                <h4
                    class="text-success mb-1.5 flex items-center gap-1.5 text-xs font-medium tabular-nums">
                    <span class="bg-success size-1.5 animate-pulse rounded-full" />
                    {{ translate('statistics.running') }} ({{ runningJobs.length }})
                </h4>
                <div class="space-y-1.5">
                    <div
                        v-for="job in runningJobs"
                        :key="job.id"
                        class="border-success/40 bg-success-soft rounded-md border px-3 py-2">
                        <div class="text-primary-content truncate text-xs font-medium">
                            {{ getJobDisplayName(job) }}
                        </div>
                        <div class="text-secondary-content mt-0.5 text-xs tabular-nums">
                            {{ translate('statistics.runningFor') }}
                            {{ formatDuration(job.startedAt) }}
                        </div>
                    </div>
                </div>
            </div>

            <div v-if="failedJobsList.length > 0">
                <div class="mb-1.5 flex items-center justify-between gap-2">
                    <h4
                        class="text-danger flex items-center gap-1.5 text-xs font-medium tabular-nums">
                        <ExclamationIcon class="size-3.5 shrink-0" aria-hidden="true" />
                        {{ translate('statistics.failedJobs') }} ({{ failedJobsTotal }})
                    </h4>
                    <button
                        type="button"
                        :disabled="isClearingFailed"
                        class="text-danger cursor-pointer text-xs hover:underline disabled:opacity-50"
                        @click="clearFailedJobs">
                        {{
                            isClearingFailed
                                ? translate('statistics.clearing')
                                : translate('statistics.clearAll')
                        }}
                    </button>
                </div>
                <div class="space-y-1.5">
                    <div
                        v-for="job in failedJobsList"
                        :key="job.id"
                        class="border-danger/40 bg-danger-soft rounded-md border px-3 py-2">
                        <div class="text-primary-content truncate text-xs font-medium">
                            {{ getJobDisplayName(job) }}
                        </div>
                        <div
                            v-if="job.error"
                            class="text-danger mt-0.5 truncate text-xs"
                            :title="job.error">
                            {{ job.error }}
                        </div>
                        <div
                            v-if="job.failedAt"
                            class="text-secondary-content mt-0.5 text-xs tabular-nums">
                            {{ formatDuration(job.failedAt) }} {{ translate('statistics.ago') }}
                        </div>
                    </div>
                </div>
                <button
                    v-if="hasMoreFailedJobs"
                    type="button"
                    :disabled="isLoadingMoreFailed"
                    class="border-danger/40 text-danger hover:bg-danger-soft mt-2 w-full cursor-pointer rounded-md border py-1.5 text-xs transition-colors disabled:opacity-50"
                    @click="loadMoreFailedJobs">
                    {{
                        isLoadingMoreFailed
                            ? translate('statistics.loading')
                            : translate('statistics.showMore')
                    }}
                </button>
            </div>

            <div v-if="scheduledJobs.length > 0">
                <h4 class="text-secondary-content/80 mb-1 text-xs font-medium tabular-nums">
                    {{ translate('statistics.scheduled') }} ({{ scheduledJobs.length }})
                </h4>
                <div class="divide-field divide-y">
                    <div
                        v-for="job in scheduledJobs"
                        :key="job.id"
                        class="flex items-center justify-between gap-2 py-2 first:pt-1 last:pb-1">
                        <div class="min-w-0 flex-1">
                            <div class="text-primary-content truncate text-xs font-medium">
                                {{ getJobDisplayName(job) }}
                            </div>
                            <div class="text-secondary-content mt-0.5 text-xs tabular-nums">
                                <span
                                    v-if="job.nextExecution"
                                    class="text-primary-content/85 font-medium">
                                    {{ translate('statistics.inLabel') }}
                                    {{ getCountdown(job.nextExecution).text }}
                                </span>
                                <span v-else-if="job.lastExecution">
                                    {{ translate('statistics.lastLabel') }}
                                    {{ formatDuration(job.lastExecution) }}
                                    {{ translate('statistics.ago') }}
                                </span>
                            </div>
                        </div>
                        <div class="flex shrink-0 items-center gap-2">
                            <span
                                v-if="job.cron"
                                class="border-field bg-primary text-secondary-content rounded border px-1.5 py-0.5 font-mono text-[11px]">
                                {{ formatCron(job.cron) }}
                            </span>
                            <TriggerJob
                                class="shrink-0"
                                @toggle:trigger="triggerJob(job.jobName!)" />
                        </div>
                    </div>
                </div>
            </div>
        </div>
    </div>
</template>
