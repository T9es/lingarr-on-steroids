<template>
    <div class="space-y-4">
        <div class="flex items-center justify-between gap-2">
            <h1 class="text-primary-content text-xl font-semibold">
                {{ translate('statistics.dashboard') }}
            </h1>
            <div class="flex items-center gap-2">
                <button
                    v-if="!isConfigMode && isFullGrid"
                    type="button"
                    class="border-field text-secondary-content hover:text-primary-content hover:bg-secondary focus-visible:ring-accent cursor-pointer rounded-md border px-3 py-1.5 text-sm transition-colors focus-visible:ring-2 focus-visible:outline-hidden"
                    @click="toggleConfigMode">
                    {{ translate('statistics.configure') }}
                </button>
                <template v-else-if="isConfigMode">
                    <button
                        type="button"
                        class="border-field text-secondary-content hover:text-primary-content hover:bg-secondary focus-visible:ring-accent cursor-pointer rounded-md border px-3 py-1.5 text-sm transition-colors focus-visible:ring-2 focus-visible:outline-hidden"
                        @click="showResetConfirmation = true">
                        {{ translate('statistics.resetLayout') }}
                    </button>
                    <button
                        type="button"
                        class="border-accent bg-accent/20 text-primary-content hover:bg-accent/35 focus-visible:ring-accent cursor-pointer rounded-md border px-3 py-1.5 text-sm font-medium transition-colors focus-visible:ring-2 focus-visible:outline-hidden"
                        @click="toggleConfigMode">
                        {{ translate('statistics.saveLayout') }}
                    </button>
                </template>
            </div>
        </div>

        <div
            v-if="isConfigMode"
            class="border-accent/40 bg-accent/10 text-primary-content rounded-md border px-3.5 py-2.5 text-sm">
            <span class="mr-1.5 font-medium">{{ translate('statistics.configMode') }}:</span>
            <span class="text-secondary-content">{{ translate('statistics.configModeHint') }}</span>
        </div>

        <div v-if="isLayoutLoading" class="flex min-h-[400px] items-center justify-center">
            <LoaderCircleIcon class="text-accent size-7 animate-spin" />
        </div>

        <div v-else class="-mx-4 md:mx-0">
            <GridLayout
                v-model:layout="currentLayout"
                :col-num="gridCols"
                :row-height="rowHeight"
                :margin="margin"
                :is-draggable="isConfigMode"
                :is-resizable="isConfigMode"
                :vertical-compact="true"
                :use-css-transforms="true"
                :responsive="true"
                :breakpoints="{ lg: 1200, md: 996, sm: 768, xs: 480, xxs: 0 }"
                :cols="{ lg: 12, md: 12, sm: 4, xs: 2, xxs: 1 }"
                class="min-h-[200px]"
                @breakpoint-changed="onBreakpointChange">
                <GridItem
                    v-for="item in renderLayout"
                    :key="item.i"
                    :i="item.i"
                    :x="item.x"
                    :y="item.y"
                    :w="item.w"
                    :h="item.h"
                    :min-w="item.minW"
                    :min-h="item.minH"
                    :max-w="item.maxW"
                    :max-h="item.maxH"
                    :is-draggable="isConfigMode"
                    :is-resizable="isConfigMode"
                    class="min-h-0 transition-shadow duration-200">
                    <DashboardWidget
                        :widget-id="item.i"
                        :label="widgetLabel(item.i)"
                        :is-config-mode="isConfigMode"
                        :is-visible="isWidgetVisible(item.i)"
                        @toggle-visibility="toggleWidgetVisibility(item.i)">
                        <ActiveTranslationsWidget
                            v-if="item.i === 'active-translations'"
                            :is-connected="realtimeState.isConnected"
                            :translations="activeTranslations" />

                        <MediaOverviewWidget
                            v-if="item.i === 'media-overview'"
                            :loading="loading"
                            :error="error ?? undefined"
                            :statistics="statistics" />

                        <TranslationHistoryWidget
                            v-if="item.i === 'translation-history'"
                            :daily-statistics="dailyStats || []"
                            :statistics="statistics"
                            :refresh-key="dashboardRefreshKey"
                            :is-loading="loading" />

                        <JobQueueWidget v-if="item.i === 'job-queue'" />

                        <ApiUsageWidget v-if="item.i === 'api-usage'" />

                        <ErrorLogWidget v-if="item.i === 'error-log'" />
                    </DashboardWidget>
                </GridItem>
            </GridLayout>
        </div>

        <Teleport to="body">
            <div
                v-if="showResetConfirmation"
                class="fixed inset-0 z-50 flex items-center justify-center bg-black/50 p-4"
                @click.self="showResetConfirmation = false">
                <div
                    role="dialog"
                    aria-modal="true"
                    :aria-label="translate('statistics.resetLayoutConfirmTitle')"
                    class="bg-primary border-field text-primary-content w-full max-w-sm rounded-lg border p-6 shadow-2xl">
                    <h3 class="mb-2 text-base font-semibold">
                        {{ translate('statistics.resetLayoutConfirmTitle') }}
                    </h3>
                    <p class="text-secondary-content mb-5 text-sm leading-relaxed">
                        {{ translate('statistics.resetLayoutConfirmMessage') }}
                    </p>
                    <div class="flex justify-end gap-2">
                        <button
                            type="button"
                            class="border-field text-secondary-content hover:bg-secondary hover:text-primary-content focus-visible:ring-accent cursor-pointer rounded-md border px-3 py-1.5 text-sm transition-colors focus-visible:ring-2 focus-visible:outline-hidden"
                            @click="showResetConfirmation = false">
                            {{ translate('common.cancel') }}
                        </button>
                        <button
                            type="button"
                            class="border-danger/40 bg-danger-soft text-danger hover:bg-danger/25 focus-visible:ring-accent cursor-pointer rounded-md border px-3 py-1.5 text-sm font-medium transition-colors focus-visible:ring-2 focus-visible:outline-hidden"
                            @click="confirmReset">
                            {{ translate('statistics.resetLayout') }}
                        </button>
                    </div>
                </div>
            </div>
        </Teleport>

        <div
            v-if="isConfigMode && hiddenWidgets.length > 0"
            class="border-field bg-secondary/50 mt-4 rounded-lg border border-dashed p-4">
            <h4 class="text-secondary-content mb-3 text-sm font-medium tabular-nums">
                {{ translate('statistics.hiddenWidgets') }} ({{ hiddenWidgets.length }})
            </h4>
            <div class="flex flex-wrap gap-3">
                <button
                    v-for="widget in hiddenWidgets"
                    :key="widget.id"
                    type="button"
                    class="border-field bg-primary hover:bg-tertiary focus-visible:ring-accent cursor-pointer rounded-md border p-3 text-left transition-colors focus-visible:ring-2 focus-visible:outline-hidden"
                    @click="showWidget(widget.id)">
                    <div class="text-primary-content text-sm font-medium">
                        {{ translate(widget.title) }}
                    </div>
                    <div class="text-secondary-content mt-1 text-xs">
                        {{ translate('statistics.clickToShow') }}
                    </div>
                </button>
            </div>
        </div>
    </div>
</template>

<script setup lang="ts">
import { ref, computed, onMounted, onUnmounted, watch } from 'vue'
import { GridLayout, GridItem } from 'grid-layout-plus'
import { DailyStatistic, Statistics } from '@/ts'
import { useI18n } from '@/plugins/i18n'
import services from '@/services'
import LoaderCircleIcon from '@/components/icons/LoaderCircleIcon.vue'
import DashboardWidget from './DashboardWidget.vue'
import ActiveTranslationsWidget from './widgets/ActiveTranslationsWidget.vue'
import MediaOverviewWidget from './widgets/MediaOverviewWidget.vue'
import TranslationHistoryWidget from './widgets/TranslationHistoryWidget.vue'
import JobQueueWidget from './widgets/JobQueueWidget.vue'
import ApiUsageWidget from './widgets/ApiUsageWidget.vue'
import ErrorLogWidget from './widgets/ErrorLogWidget.vue'
import { useDashboardSignalR } from '@/composables/useDashboardSignalR'
import { useDashboardLayout, type LayoutItem } from '@/composables/useDashboardLayout'

const COMPLETION_REFRESH_DELAY_MS = 1000
const FULL_GRID_BREAKPOINTS = ['lg', 'md']

const { translate } = useI18n()
const {
    state: realtimeState,
    connect: connectSignalR,
    disconnect: disconnectSignalR,
    getActiveTranslations,
    loadInitialTranslations
} = useDashboardSignalR()
const {
    visibleLayout,
    hiddenWidgets,
    isConfigMode,
    isLoading: isLayoutLoading,
    toggleConfigMode,
    isWidgetVisible,
    toggleWidgetVisibility,
    showWidget,
    exitConfigMode,
    resetLayout,
    updateLayout,
    getWidgetMeta,
    gridCols,
    rowHeight,
    margin
} = useDashboardLayout()

const showResetConfirmation = ref(false)
const isFullGrid = ref(false)

const widgetLabel = (id: string): string => {
    const meta = getWidgetMeta(id)
    return meta ? translate(meta.title) : id
}

const onBreakpointChange = (breakpoint: string) => {
    isFullGrid.value = FULL_GRID_BREAKPOINTS.includes(breakpoint)
    if (!isFullGrid.value) exitConfigMode()
}

const confirmReset = async () => {
    showResetConfirmation.value = false
    await resetLayout()
}

const currentLayout = ref<LayoutItem[]>([])
const renderLayout = computed(() => currentLayout.value.filter((item) => isWidgetVisible(item.i)))

watch(
    visibleLayout,
    (newLayout) => {
        const currentStr = JSON.stringify(currentLayout.value)
        const newStr = JSON.stringify(newLayout)
        if (currentStr !== newStr) {
            currentLayout.value = JSON.parse(newStr)
        }
    },
    { immediate: true, deep: true }
)

watch(
    currentLayout,
    (newLayout) => {
        if (!isConfigMode.value) return

        const visibleStr = JSON.stringify(visibleLayout.value)
        const newStr = JSON.stringify(newLayout)
        if (visibleStr !== newStr) {
            updateLayout(JSON.parse(newStr))
        }
    },
    { deep: true }
)

const loading = ref(true)
const error = ref<string | null>(null)
const statistics = ref<Statistics>()
const dailyStats = ref<DailyStatistic[]>()
const dashboardRefreshKey = ref<number | null>(null)

let completionRefreshTimer: ReturnType<typeof setTimeout> | null = null
let completionRefreshPending = false
let completionRefreshInFlight = false
let isUnmounted = false

const activeTranslations = computed(() => getActiveTranslations())

const fetchStatistics = async () => {
    try {
        error.value = null
        loading.value = true
        statistics.value = await services.statistics.getStatistics()
    } catch (err: unknown) {
        if (err instanceof Error) {
            error.value = err?.message || translate('statistics.failedFetch')
        }
        console.error('Error fetching statistics:', err)
    } finally {
        loading.value = false
    }
}

const fetchDailyStats = async () => {
    loading.value = true
    try {
        dailyStats.value = await services.statistics.getDailyStatistics<DailyStatistic[]>()
    } catch (err) {
        console.error('Error fetching daily statistics:', err)
    } finally {
        loading.value = false
    }
}

const queueCompletionRefresh = () => {
    if (isUnmounted || completionRefreshTimer || completionRefreshInFlight) {
        return
    }

    completionRefreshTimer = setTimeout(() => {
        completionRefreshTimer = null
        void refreshAfterCompletion()
    }, COMPLETION_REFRESH_DELAY_MS)
}

const refreshAfterCompletion = async () => {
    if (isUnmounted || !completionRefreshPending || completionRefreshInFlight) {
        return
    }

    completionRefreshPending = false
    completionRefreshInFlight = true

    try {
        await Promise.all([fetchDailyStats(), fetchStatistics()])
        if (!isUnmounted) {
            dashboardRefreshKey.value = realtimeState.value.lastCompletedRequestId
        }
    } finally {
        completionRefreshInFlight = false
        if (completionRefreshPending) {
            queueCompletionRefresh()
        }
    }
}

const handleResetEscape = (event: KeyboardEvent) => {
    if (event.key === 'Escape' && showResetConfirmation.value) {
        showResetConfirmation.value = false
    }
}

watch(
    () => realtimeState.value.lastCompletedRequestId,
    (requestId, previousRequestId) => {
        if (!requestId || requestId === previousRequestId) {
            return
        }

        completionRefreshPending = true
        queueCompletionRefresh()
    }
)

onMounted(async () => {
    document.addEventListener('keydown', handleResetEscape)
    await connectSignalR()
    await loadInitialTranslations()
    await fetchDailyStats()
    await fetchStatistics()
})

onUnmounted(() => {
    isUnmounted = true
    document.removeEventListener('keydown', handleResetEscape)
    if (completionRefreshTimer) {
        clearTimeout(completionRefreshTimer)
        completionRefreshTimer = null
    }
    disconnectSignalR()
})
</script>

<style>
.vgl-layout {
    min-height: 200px;
}

.vgl-item {
    min-height: 0;
    touch-action: none;
    transition: box-shadow 0.2s ease;
}

.vgl-item.vgl-item--placeholder {
    background: color-mix(in srgb, var(--accent) 15%, transparent);
    border: 2px dashed color-mix(in srgb, var(--accent) 50%, transparent);
    border-radius: 0.5rem;
    opacity: 0.85;
    transition: all 0.2s ease;
}

.vgl-item.vgl-item--dragging {
    opacity: 0.85;
    z-index: 3;
    box-shadow: 0 10px 25px -5px rgba(0, 0, 0, 0.3);
}

.vgl-item.vgl-item--resizing {
    opacity: 0.9;
    z-index: 3;
}

.vgl-item .vgl-item__resizer {
    width: 24px;
    height: 24px;
    bottom: 0;
    right: 0;
    background: color-mix(in srgb, var(--accent) 12%, transparent);
    border-radius: 6px 0 8px 0;
    cursor: se-resize;
    transition: background 0.2s ease;
}

.vgl-item .vgl-item__resizer:hover {
    background: color-mix(in srgb, var(--accent) 28%, transparent);
}

.vgl-item .vgl-item__resizer::after {
    content: '';
    position: absolute;
    right: 6px;
    bottom: 6px;
    width: 10px;
    height: 10px;
    border-right: 2px solid var(--accent);
    border-bottom: 2px solid var(--accent);
    border-radius: 0 0 2px 0;
}

@media (max-width: 768px) {
    .vgl-item {
        touch-action: auto;
    }
}
</style>
