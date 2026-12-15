<script setup lang="ts">
import { computed, nextTick, onMounted, onUnmounted, ref, watch } from 'vue'
import { useI18n } from '@/plugins/i18n'
import { useInstanceStore } from '@/store/instance'
import services from '@/services'
import TrendUpIcon from '@/components/icons/TrendUpIcon.vue'
import TrendDownIcon from '@/components/icons/TrendDownIcon.vue'
import TrendFlatIcon from '@/components/icons/TrendFlatIcon.vue'
import LoaderCircleIcon from '@/components/icons/LoaderCircleIcon.vue'
import CompletedTranslationCompareModal from '@/components/features/translation-compare/CompletedTranslationCompareModal.vue'
import {
    nonLibraryWorkloadLabel,
    workloadSourceLabel
} from '@/components/features/translations/workload'
import type { ITranslationRequest } from '@/ts'
import type { DailyStatistic, FilteredStatistics } from '@/ts/statistics'
import {
    Chart as ChartJS,
    CategoryScale,
    LinearScale,
    BarElement,
    Title,
    Tooltip
} from 'chart.js/auto'
import type { TooltipItem } from 'chart.js'
import { Bar } from 'vue-chartjs'
import { VueDatePicker } from '@vuepic/vue-datepicker'
import '@vuepic/vue-datepicker/dist/main.css'

ChartJS.register(CategoryScale, LinearScale, BarElement, Title, Tooltip)

const { translate, locale } = useI18n()
const instanceStore = useInstanceStore()

const props = defineProps<{
    dailyStatistics: DailyStatistic[]
    statistics?: {
        totalLinesTranslated: number
        totalFilesTranslated: number
        totalCharactersTranslated: number
    }
    refreshKey?: number | null
    isLoading?: boolean
}>()

interface RecentTranslation {
    id: number
    title: string
    sourceLanguage: string
    targetLanguage: string
    completedAt: string | null
    mediaType: string
    workloadKind?: string
    workloadItemKey?: string
    workloadSourceLabel?: string
}

interface RecentTranslationRaw {
    id?: number
    Id?: number
    title?: string
    Title?: string
    sourceLanguage?: string
    SourceLanguage?: string
    targetLanguage?: string
    TargetLanguage?: string
    completedAt?: string | null
    CompletedAt?: string | null
    mediaType?: string
    MediaType?: string
    workloadKind?: string
    WorkloadKind?: string
    workloadItemKey?: string
    WorkloadItemKey?: string
    workloadSourceLabel?: string
    WorkloadSourceLabel?: string
}

interface RecentTranslationsResponseRaw {
    items?: RecentTranslationRaw[]
    Items?: RecentTranslationRaw[]
    totalCount?: number
    TotalCount?: number
    hasMore?: boolean
    HasMore?: boolean
}

interface HourlyStatistic {
    hour: number
    translationCount: number
}

type TimeFilter = '24h' | '7d' | '30d' | '1y' | 'custom' | 'all'
type ChartLabelContext = TooltipItem<'bar'>

const recentTranslations = ref<RecentTranslation[]>([])
const recentLoading = ref(false)
const recentLoadingMore = ref(false)
const recentHasMore = ref(true)
const recentPageSize = 10
const recentScrollContainer = ref<HTMLElement | null>(null)
const recentSentinel = ref<HTMLElement | null>(null)
let recentObserver: IntersectionObserver | null = null
const selectedCompareRequestId = ref<number | null>(null)
const compareModalOpen = ref(false)
const chartKey = ref(0)
const selectedFilter = ref<TimeFilter>('30d')
const customDateRange = ref<Date[]>([])
const hourlyStatistics = ref<HourlyStatistic[]>([])
const hourlyLoading = ref(false)
const filteredStats = ref<FilteredStatistics | null>(null)
const filteredLoading = ref(false)

watch(
    () => instanceStore.getTheme,
    () => {
        chartKey.value++
    }
)

watch(selectedFilter, async (newFilter) => {
    if (newFilter === '24h') {
        await fetchHourlyStatistics()
    }
    await fetchFilteredStatistics()
    chartKey.value++
})

watch(customDateRange, async () => {
    if (selectedFilter.value === 'custom' && customDateRange.value?.length === 2) {
        await fetchFilteredStatistics()
        chartKey.value++
    }
})

watch(
    () => props.refreshKey,
    async (requestId, previousRequestId) => {
        if (!requestId || requestId === previousRequestId) {
            return
        }

        await fetchRecentTranslations(true)
        if (selectedFilter.value === '24h') {
            await fetchHourlyStatistics()
        }
        await fetchFilteredStatistics()
        chartKey.value++
    }
)

watch(
    () => [props.isLoading, hourlyLoading.value, filteredLoading.value],
    async ([isPageLoading, isHourlyLoading, isFilteredLoading]) => {
        if (!isPageLoading && !isHourlyLoading && !isFilteredLoading) {
            await nextTick()
            setupRecentObserver()
        }
    }
)

onMounted(async () => {
    await fetchRecentTranslations(true)
    await fetchFilteredStatistics()
    await nextTick()
    setupRecentObserver()
})

onUnmounted(() => {
    if (recentObserver) {
        recentObserver.disconnect()
    }
})

const fetchRecentTranslations = async (reset = false) => {
    if (reset) {
        recentLoading.value = true
        recentTranslations.value = []
        recentHasMore.value = true
    } else if (recentLoading.value || recentLoadingMore.value || !recentHasMore.value) {
        return
    } else {
        recentLoadingMore.value = true
    }

    try {
        const offset = reset ? 0 : recentTranslations.value.length
        const response =
            await services.translationRequest.getRecentCompleted<RecentTranslationsResponseRaw>(
                offset,
                recentPageSize
            )
        const rawItems = response?.items || response?.Items || []
        const mappedItems = rawItems.map((item) => ({
            id: item.id || item.Id || 0,
            title: item.title || item.Title || translate('common.unknownLanguage'),
            sourceLanguage: item.sourceLanguage || item.SourceLanguage || '',
            targetLanguage: item.targetLanguage || item.TargetLanguage || '',
            completedAt: item.completedAt || item.CompletedAt || null,
            mediaType: item.mediaType || item.MediaType || 'Movie',
            workloadKind: item.workloadKind || item.WorkloadKind || 'Library',
            workloadItemKey: item.workloadItemKey || item.WorkloadItemKey || undefined,
            workloadSourceLabel: item.workloadSourceLabel || item.WorkloadSourceLabel || undefined
        }))

        recentTranslations.value = reset
            ? mappedItems
            : [...recentTranslations.value, ...mappedItems]

        recentHasMore.value =
            response?.hasMore ?? response?.HasMore ?? mappedItems.length === recentPageSize
    } catch (error) {
        console.warn('Failed to fetch recent translations:', error)
    } finally {
        recentLoading.value = false
        recentLoadingMore.value = false
    }
}

const loadMoreRecentTranslations = async () => {
    if (recentLoading.value || recentLoadingMore.value || !recentHasMore.value) {
        return
    }

    await fetchRecentTranslations(false)
}

const setupRecentObserver = () => {
    if (recentObserver) {
        recentObserver.disconnect()
    }

    recentObserver = new IntersectionObserver(
        (entries) => {
            if (
                entries[0].isIntersecting &&
                recentHasMore.value &&
                !recentLoading.value &&
                !recentLoadingMore.value
            ) {
                loadMoreRecentTranslations()
            }
        },
        { root: recentScrollContainer.value, threshold: 0.1 }
    )

    if (recentSentinel.value) {
        recentObserver.observe(recentSentinel.value)
    }
}

const openCompareModal = (requestId: number) => {
    selectedCompareRequestId.value = requestId
    compareModalOpen.value = true
}

const closeCompareModal = () => {
    compareModalOpen.value = false
    selectedCompareRequestId.value = null
}

const fetchHourlyStatistics = async () => {
    hourlyLoading.value = true
    try {
        const response = await fetch('/api/statistics/hourly')
        if (response.ok) {
            hourlyStatistics.value = await response.json()
        }
    } catch (error) {
        console.warn('Failed to fetch hourly statistics:', error)
    } finally {
        hourlyLoading.value = false
    }
}

const getDateRange = (): { startDate?: Date; endDate?: Date } => {
    const now = new Date()

    switch (selectedFilter.value) {
        case '24h': {
            const start = new Date(now)
            start.setHours(0, 0, 0, 0)
            return { startDate: start, endDate: now }
        }
        case '7d': {
            const start = new Date(now)
            start.setDate(start.getDate() - 7)
            return { startDate: start, endDate: now }
        }
        case '30d': {
            const start = new Date(now)
            start.setDate(start.getDate() - 30)
            return { startDate: start, endDate: now }
        }
        case '1y': {
            const start = new Date(now)
            start.setFullYear(start.getFullYear() - 1)
            return { startDate: start, endDate: now }
        }
        case 'custom':
            if (customDateRange.value?.length === 2) {
                return { startDate: customDateRange.value[0], endDate: customDateRange.value[1] }
            }
            return {}
        case 'all':
        default:
            return {}
    }
}

const fetchFilteredStatistics = async () => {
    const { startDate, endDate } = getDateRange()

    if (selectedFilter.value === 'all') {
        filteredStats.value = null
        return
    }

    filteredLoading.value = true
    try {
        const stats = await services.statistics.getFilteredStatistics<FilteredStatistics>(
            startDate,
            endDate
        )
        filteredStats.value = stats
    } catch (error) {
        console.warn('Failed to fetch filtered statistics:', error)
    } finally {
        filteredLoading.value = false
    }
}

const filteredCount = computed(() => {
    const daily = props.dailyStatistics || []

    switch (selectedFilter.value) {
        case '24h':
            return hourlyStatistics.value.reduce((acc, h) => acc + h.translationCount, 0)
        case '7d': {
            const weekAgo = new Date()
            weekAgo.setDate(weekAgo.getDate() - 7)
            return daily
                .filter((s) => new Date(s.date) >= weekAgo)
                .reduce((acc, s) => acc + (s.translationCount || 0), 0)
        }
        case '30d': {
            const monthAgo = new Date()
            monthAgo.setDate(monthAgo.getDate() - 30)
            return daily
                .filter((s) => new Date(s.date) >= monthAgo)
                .reduce((acc, s) => acc + (s.translationCount || 0), 0)
        }
        case '1y': {
            const yearAgo = new Date()
            yearAgo.setFullYear(yearAgo.getFullYear() - 1)
            return daily
                .filter((s) => new Date(s.date) >= yearAgo)
                .reduce((acc, s) => acc + (s.translationCount || 0), 0)
        }
        case 'custom':
            if (customDateRange.value?.length === 2) {
                const [start, end] = customDateRange.value
                return daily
                    .filter((s) => {
                        const d = new Date(s.date)
                        return d >= start && d <= end
                    })
                    .reduce((acc, s) => acc + (s.translationCount || 0), 0)
            }
            return 0
        case 'all':
        default:
            return daily.reduce((acc, s) => acc + (s.translationCount || 0), 0)
    }
})

const linesCount = computed(
    () => filteredStats.value?.linesCount ?? props.statistics?.totalLinesTranslated ?? 0
)

const filesCount = computed(
    () => filteredStats.value?.filesCount ?? props.statistics?.totalFilesTranslated ?? 0
)

const trend = computed(() => {
    const daily = props.dailyStatistics || []
    const now = new Date()
    let periodDays = 7

    switch (selectedFilter.value) {
        case '24h':
            periodDays = 1
            break
        case '7d':
            periodDays = 7
            break
        case '30d':
            periodDays = 30
            break
        case '1y':
            periodDays = 365
            break
        case 'custom':
            if (customDateRange.value?.length === 2) {
                const [start, end] = customDateRange.value
                periodDays = Math.ceil((end.getTime() - start.getTime()) / 86400000) || 1
            }
            break
        case 'all':
            return { direction: 'flat' as const, percentage: 0 }
    }

    const currentStart = new Date(now)
    currentStart.setDate(currentStart.getDate() - periodDays)
    const prevStart = new Date(currentStart)
    prevStart.setDate(prevStart.getDate() - periodDays)

    const currentPeriod = daily
        .filter((s) => {
            const d = new Date(s.date)
            return d >= currentStart && d <= now
        })
        .reduce((acc, s) => acc + (s.translationCount || 0), 0)

    const prevPeriod = daily
        .filter((s) => {
            const d = new Date(s.date)
            return d >= prevStart && d < currentStart
        })
        .reduce((acc, s) => acc + (s.translationCount || 0), 0)

    if (prevPeriod === 0) return { direction: 'none' as const, percentage: 0 }
    const percentage = Math.round(((currentPeriod - prevPeriod) / prevPeriod) * 100)
    return {
        direction:
            percentage > 5
                ? ('up' as const)
                : percentage < -5
                  ? ('down' as const)
                  : ('flat' as const),
        percentage: Math.abs(percentage)
    }
})

const isDarkTheme = computed(() => instanceStore.getTheme !== 'solarized-light')

const readCssVar = (name: string, fallback: string): string => {
    const el = document.documentElement
    const value = getComputedStyle(el).getPropertyValue(name).trim()
    return value || fallback
}

const withHexAlpha = (color: string, hexAlpha: string): string =>
    /^#[0-9a-f]{6}$/i.test(color) ? `${color}${hexAlpha}` : color

const chartData = computed(() => {
    const daily = props.dailyStatistics || []
    const accent = readCssVar('--accent', '#466e8c')

    if (selectedFilter.value === '24h') {
        if (!hourlyStatistics.value.length) return null
        return {
            labels: hourlyStatistics.value.map((h) => `${h.hour.toString().padStart(2, '0')}:00`),
            datasets: [
                {
                    label: translate('statistics.translations'),
                    data: hourlyStatistics.value.map((h) => h.translationCount),
                    backgroundColor: withHexAlpha(accent, 'b3'),
                    borderColor: accent,
                    borderRadius: 3,
                    barThickness: 8
                }
            ]
        }
    }

    let data = daily
    let maxItems = 14

    switch (selectedFilter.value) {
        case '7d':
            maxItems = 7
            break
        case '30d':
            maxItems = 30
            break
        case '1y':
            maxItems = 52
            break
        case 'custom':
            if (customDateRange.value?.length === 2) {
                const [start, end] = customDateRange.value
                data = daily.filter((s) => {
                    const d = new Date(s.date)
                    return d >= start && d <= end
                })
            }
            maxItems = data.length
            break
        case 'all':
            maxItems = daily.length
            break
    }

    const sliced = data.slice(-maxItems)
    if (!sliced.length) return null

    const dateFmt = new Intl.DateTimeFormat(locale.value, { month: 'short', day: 'numeric' })

    return {
        labels: sliced.map((s) => dateFmt.format(new Date(s.date))),
        datasets: [
            {
                label: translate('statistics.translations'),
                data: sliced.map((s) => s.translationCount),
                backgroundColor: withHexAlpha(accent, 'b3'),
                borderColor: accent,
                borderRadius: 3,
                barThickness: 8
            }
        ]
    }
})

const chartOptions = computed(() => {
    void chartKey.value
    const primaryContent = readCssVar('--primary-content', '#c0c8d2')
    const secondaryContent = readCssVar('--secondary-content', '#9ca3af')
    const primaryBg = readCssVar('--primary', '#1a202c')

    return {
        responsive: true,
        maintainAspectRatio: false,
        plugins: {
            legend: { display: false },
            tooltip: {
                backgroundColor: primaryBg,
                titleColor: primaryContent,
                bodyColor: primaryContent,
                borderColor: withHexAlpha(secondaryContent, '40'),
                borderWidth: 1,
                padding: 8,
                displayColors: false,
                callbacks: {
                    label: (context: ChartLabelContext) =>
                        `${context.parsed.y ?? 0} ${translate('statistics.translations').toLowerCase()}`
                }
            }
        },
        scales: {
            x: {
                display: true,
                grid: { display: false },
                ticks: {
                    color: secondaryContent,
                    font: { size: 10 },
                    maxRotation: 45,
                    maxTicksLimit: selectedFilter.value === '24h' ? 12 : 7
                },
                border: { display: false }
            },
            y: {
                display: true,
                beginAtZero: true,
                grid: { color: withHexAlpha(secondaryContent, '24') },
                ticks: {
                    color: secondaryContent,
                    font: { size: 10 },
                    maxTicksLimit: 4,
                    precision: 0
                },
                border: { display: false }
            }
        }
    }
})

const compactNumber = (num: number): string =>
    new Intl.NumberFormat(locale.value, {
        notation: num >= 10000 ? 'compact' : 'standard',
        maximumFractionDigits: 1
    }).format(num)

const formatRelativeTime = (dateStr: string | null): string => {
    if (!dateStr) return ''
    const diff = Date.now() - new Date(dateStr).getTime()
    const minutes = Math.max(0, Math.floor(diff / 60000))
    const hours = Math.floor(diff / 3600000)
    const days = Math.floor(diff / 86400000)

    if (minutes < 1) return translate('statistics.justStarted')
    if (minutes < 60) return `${minutes}m ${translate('statistics.ago')}`
    if (hours < 24) return `${hours}h ${translate('statistics.ago')}`
    if (days < 7) return `${days}d ${translate('statistics.ago')}`
    return new Date(dateStr).toLocaleDateString(locale.value)
}

const extraWorkloadTag = (item: RecentTranslation): string | null =>
    nonLibraryWorkloadLabel(item.workloadKind, translate)

const sourceTag = (item: RecentTranslation): string | null =>
    workloadSourceLabel(item as unknown as ITranslationRequest, translate)

const timeFilterOptions = computed<{ value: TimeFilter; label: string }[]>(() => [
    { value: '24h', label: translate('statistics.range24h') },
    { value: '7d', label: translate('statistics.range7d') },
    { value: '30d', label: translate('statistics.range30d') },
    { value: '1y', label: translate('statistics.range1y') },
    { value: 'custom', label: translate('statistics.rangeCustom') },
    { value: 'all', label: translate('statistics.rangeAll') }
])
</script>

<template>
    <div class="flex h-full flex-col">
        <div class="mb-3 flex items-center justify-between gap-2">
            <h3 class="text-primary-content/70 truncate text-sm font-medium">
                {{ translate('statistics.translationHistory') }}
            </h3>
            <div class="flex shrink-0 items-center gap-2">
                <select
                    v-model="selectedFilter"
                    :aria-label="translate('statistics.timeRange')"
                    class="border-field bg-primary text-primary-content focus-visible:ring-accent cursor-pointer rounded-md border px-2 py-1 text-xs outline-hidden focus-visible:ring-1">
                    <option v-for="opt in timeFilterOptions" :key="opt.value" :value="opt.value">
                        {{ opt.label }}
                    </option>
                </select>
            </div>
        </div>

        <div v-if="selectedFilter === 'custom'" class="mb-3">
            <VueDatePicker
                v-model="customDateRange"
                range
                :dark="isDarkTheme"
                :enable-time-picker="false"
                :placeholder="translate('statistics.selectDateRange')" />
        </div>

        <div
            v-if="isLoading || hourlyLoading || filteredLoading"
            class="flex flex-1 items-center justify-center">
            <LoaderCircleIcon class="text-accent size-5 animate-spin" />
        </div>

        <div v-else class="flex min-h-0 flex-1 flex-col gap-3">
            <p class="text-secondary-content flex flex-wrap items-center gap-x-4 gap-y-1 text-sm">
                <span class="tabular-nums">
                    <span class="text-primary-content font-semibold">
                        {{ compactNumber(filteredCount) }}
                    </span>
                    {{ translate('statistics.translations').toLowerCase() }}
                </span>
                <span class="tabular-nums">
                    <span class="text-primary-content font-semibold">
                        {{ compactNumber(linesCount) }}
                    </span>
                    {{ translate('statistics.linesTranslated').toLowerCase() }}
                </span>
                <span class="tabular-nums">
                    <span class="text-primary-content font-semibold">
                        {{ compactNumber(filesCount) }}
                    </span>
                    {{ translate('statistics.filesTranslated').toLowerCase() }}
                </span>
                <span
                    v-if="trend.direction === 'up' || trend.direction === 'down'"
                    class="inline-flex items-center gap-1 text-xs font-medium tabular-nums"
                    :class="trend.direction === 'up' ? 'text-success' : 'text-danger'">
                    <TrendUpIcon v-if="trend.direction === 'up'" class="size-3 shrink-0" />
                    <TrendDownIcon v-else class="size-3 shrink-0" />
                    <span>{{ trend.percentage }}%</span>
                </span>
                <span
                    v-else-if="trend.direction === 'flat' && selectedFilter !== 'all'"
                    class="text-secondary-content/70 inline-flex items-center gap-1 text-xs">
                    <TrendFlatIcon class="size-3 shrink-0" />
                    <span>{{ translate('statistics.stable') }}</span>
                </span>
            </p>

            <div v-if="chartData" class="h-24 shrink-0">
                <Bar
                    :key="chartKey"
                    :data="chartData"
                    :options="chartOptions"
                    class="h-full w-full" />
            </div>

            <div class="flex min-h-0 flex-1 flex-col overflow-hidden">
                <h4 class="text-secondary-content/80 mb-1.5 text-xs font-medium">
                    {{ translate('statistics.recentTranslations') }}
                </h4>
                <div
                    ref="recentScrollContainer"
                    class="divide-field min-h-0 flex-1 divide-y overflow-y-auto pr-1">
                    <div
                        v-if="recentLoading"
                        class="text-secondary-content py-4 text-center text-xs">
                        {{ translate('common.loading') }}
                    </div>
                    <div
                        v-else-if="recentTranslations.length === 0"
                        class="text-secondary-content py-4 text-center text-xs">
                        {{ translate('statistics.noRecentTranslations') }}
                    </div>
                    <button
                        v-for="item in recentTranslations"
                        :key="item.id"
                        type="button"
                        class="hover:bg-primary/50 focus-visible:ring-accent flex w-full cursor-pointer items-center justify-between gap-3 rounded px-1.5 py-2 text-left transition-colors focus-visible:ring-2 focus-visible:outline-hidden focus-visible:ring-inset"
                        @click="openCompareModal(item.id)">
                        <div class="min-w-0 flex-1">
                            <div class="flex min-w-0 items-center gap-2">
                                <span
                                    class="text-primary-content min-w-0 truncate text-xs font-medium"
                                    :title="item.title">
                                    {{ item.title }}
                                </span>
                                <span
                                    v-if="extraWorkloadTag(item)"
                                    class="border-field text-secondary-content shrink-0 rounded border px-1.5 py-0.5 text-[10px]">
                                    {{ extraWorkloadTag(item) }}
                                </span>
                            </div>
                            <div
                                v-if="sourceTag(item)"
                                class="text-secondary-content truncate text-[11px]">
                                {{ sourceTag(item) }}
                            </div>
                        </div>
                        <div class="flex shrink-0 items-center gap-2 text-xs tabular-nums">
                            <span
                                v-if="item.sourceLanguage && item.targetLanguage"
                                class="border-field bg-primary text-secondary-content w-16 rounded border px-1.5 py-0.5 text-center text-[11px]">
                                {{ item.sourceLanguage.toUpperCase() }} →
                                {{ item.targetLanguage.toUpperCase() }}
                            </span>
                            <span
                                v-if="item.completedAt"
                                class="text-secondary-content w-14 text-right text-[11px] sm:w-16 sm:text-xs">
                                {{ formatRelativeTime(item.completedAt) }}
                            </span>
                        </div>
                    </button>
                    <div ref="recentSentinel" class="h-1" />
                    <div
                        v-if="recentLoadingMore"
                        class="text-secondary-content py-1 text-center text-xs">
                        {{ translate('common.loading') }}
                    </div>
                </div>
            </div>
        </div>

        <CompletedTranslationCompareModal
            :is-open="compareModalOpen"
            :translation-request-id="selectedCompareRequestId"
            @close="closeCompareModal" />
    </div>
</template>
