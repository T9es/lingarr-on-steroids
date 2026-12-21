<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from 'vue'
import { useI18n } from '@/plugins/i18n'
import services from '@/services'
import { ApiUsage, ApiUsageTotals } from '@/ts'
import { getProviderMeta } from '@/utils/providerMetadata'
import RefreshIcon from '@/components/icons/RefreshIcon.vue'

const REFRESH_INTERVAL_MS = 60000

const { translate, locale } = useI18n()

const usage = ref<ApiUsage | null>(null)
const isLoading = ref(false)
const loadFailed = ref(false)
const pickedDate = ref<string | null>(null)
let refreshTimer: number | undefined

const fetchUsage = async () => {
    if (isLoading.value) return

    isLoading.value = true
    try {
        usage.value = await services.dashboard.getApiUsage<ApiUsage>()
        loadFailed.value = false
    } catch (error) {
        console.error('Failed to fetch API usage:', error)
        loadFailed.value = true
    } finally {
        isLoading.value = false
    }
}

const formats = computed(() => {
    const language = locale.value
    const unit = (name: string, decimals: number) =>
        new Intl.NumberFormat(language, {
            style: 'unit',
            unit: name,
            maximumFractionDigits: decimals
        })

    return {
        count: new Intl.NumberFormat(language),
        compact: new Intl.NumberFormat(language, {
            notation: 'compact',
            maximumFractionDigits: 1
        }),
        percent: new Intl.NumberFormat(language, { style: 'percent' }),
        milliseconds: unit('millisecond', 0),
        seconds: unit('second', 1),
        weekday: new Intl.DateTimeFormat(language, { weekday: 'short', timeZone: 'UTC' }),
        date: new Intl.DateTimeFormat(language, {
            weekday: 'short',
            day: 'numeric',
            month: 'short',
            timeZone: 'UTC'
        })
    }
})

const formatDuration = (ms: number) =>
    ms < 1000 ? formats.value.milliseconds.format(ms) : formats.value.seconds.format(ms / 1000)

// Floored, so that 100% only shows when nothing failed.
const succeededPercent = ({ totalCalls, failedCount }: ApiUsageTotals) =>
    Math.floor((100 * (totalCalls - failedCount)) / totalCalls)

const formatPercent = (percent: number) => formats.value.percent.format(percent / 100)

const callsText = (count: number) =>
    count === 1
        ? translate('statistics.oneCall')
        : translate('statistics.callCount', { count: formats.value.count.format(count) })

const failedText = (count: number) =>
    translate('statistics.failedCount', { count: formats.value.count.format(count) })

const days = computed(() => {
    const week = usage.value?.days ?? []
    const busiest = Math.max(1, ...week.map((day) => day.callCount))

    const heightOf = (count: number) => `${(100 * count) / busiest}%`

    return week.map(({ date, callCount, failedCount }, index) => {
        const day = new Date(date)
        const succeeded = callCount - failedCount
        const counts = [callsText(callCount)]
        if (failedCount) counts.push(failedText(failedCount))

        return {
            date,
            weekday: formats.value.weekday.format(day),
            isToday: index === week.length - 1,
            description: `${formats.value.date.format(day)}: ${counts.join(', ')}`,
            failed: failedCount,
            succeeded,
            failedHeight: heightOf(failedCount),
            succeededHeight: heightOf(succeeded)
        }
    })
})

const pickedDay = computed(() => days.value.find((day) => day.date === pickedDate.value))

const providers = computed(() =>
    Object.entries(usage.value?.byService ?? {})
        .map(([service, totals]) => ({
            ...totals,
            service,
            label: getProviderMeta(service).label,
            succeeded: succeededPercent(totals)
        }))
        .sort((a, b) => b.totalCalls - a.totalCalls || a.label.localeCompare(b.label))
)

onMounted(() => {
    fetchUsage()
    refreshTimer = window.setInterval(fetchUsage, REFRESH_INTERVAL_MS)
})

onUnmounted(() => window.clearInterval(refreshTimer))
</script>

<template>
    <div class="@container flex h-full flex-col">
        <div class="mb-3 flex items-center justify-between gap-2">
            <h3 class="text-primary-content/70 truncate text-sm font-medium">
                {{ translate('statistics.apiUsage') }}
                <span class="text-primary-content/45 font-normal">
                    · {{ translate('statistics.apiUsageWindow') }}
                </span>
            </h3>
            <button
                type="button"
                class="text-primary-content/50 hover:text-primary-content cursor-pointer p-1 transition-colors"
                :disabled="isLoading"
                :aria-label="translate('statistics.refresh')"
                :title="translate('statistics.refresh')"
                @click="fetchUsage">
                <RefreshIcon class="h-4 w-4" :class="{ 'animate-spin': isLoading }" />
            </button>
        </div>

        <p v-if="loadFailed" class="text-danger mb-2 text-xs">
            {{ translate('statistics.apiUsageFailed') }}
        </p>

        <div
            v-if="usage && usage.total.totalCalls === 0"
            class="text-primary-content/50 flex flex-1 items-center justify-center text-sm">
            {{ translate('statistics.noApiUsage') }}
        </div>

        <div v-else-if="usage" class="min-h-0 flex-1 space-y-3 overflow-y-auto pr-1">
            <!-- The week's totals or the picked day. They share a cell, so the chart stays put. -->
            <div class="text-secondary-content grid text-sm">
                <p
                    class="col-start-1 row-start-1 flex flex-wrap items-center gap-x-3"
                    :class="{ invisible: pickedDay }">
                    <span class="text-primary-content font-semibold">
                        {{ callsText(usage.total.totalCalls) }}
                    </span>
                    <span>
                        {{
                            translate('statistics.succeededShare', {
                                percent: formatPercent(succeededPercent(usage.total))
                            })
                        }}
                    </span>
                    <span v-if="usage.total.failedCount" class="flex items-center gap-1.5">
                        <span class="bg-danger h-2 w-2 rounded-xs"></span>
                        {{ failedText(usage.total.failedCount) }}
                    </span>
                    <span>
                        {{
                            translate('statistics.averageDuration', {
                                duration: formatDuration(usage.total.averageResponseTime)
                            })
                        }}
                    </span>
                </p>
                <p v-if="pickedDay" class="col-start-1 row-start-1">{{ pickedDay.description }}</p>
            </div>

            <div @mouseleave="pickedDate = null">
                <div class="border-secondary-content/20 flex h-20 gap-1 border-b">
                    <button
                        v-for="day in days"
                        :key="day.date"
                        type="button"
                        class="hover:bg-secondary-content/10 focus-visible:ring-accent flex flex-1 justify-center rounded-t-sm outline-none focus-visible:ring-1"
                        :aria-label="day.description"
                        @mouseenter="pickedDate = day.date"
                        @focus="pickedDate = day.date"
                        @blur="pickedDate = null">
                        <span class="flex w-full max-w-6 flex-col justify-end gap-0.5">
                            <span
                                v-if="day.failed"
                                class="bg-danger min-h-0.5 rounded-t-sm"
                                :style="{ height: day.failedHeight }"></span>
                            <span
                                v-if="day.succeeded"
                                class="bg-secondary-content/50 min-h-0.5"
                                :class="{ 'rounded-t-sm': !day.failed }"
                                :style="{ height: day.succeededHeight }"></span>
                        </span>
                    </button>
                </div>
                <div class="text-primary-content/50 mt-1 flex gap-1 text-xs" aria-hidden="true">
                    <span v-for="day in days" :key="day.date" class="flex-1 truncate text-center">
                        <!-- "Today" needs room in some languages; a narrow panel names the day. -->
                        <template v-if="day.isToday">
                            <span class="@max-lg:hidden">{{ translate('statistics.today') }}</span>
                            <span class="@lg:hidden">{{ day.weekday }}</span>
                        </template>
                        <template v-else>{{ day.weekday }}</template>
                    </span>
                </div>
            </div>

            <table class="w-full text-xs tabular-nums">
                <thead class="text-primary-content/50 text-right">
                    <tr>
                        <th class="pb-1 text-left font-medium">
                            {{ translate('statistics.provider') }}
                        </th>
                        <th class="pb-1 pl-3 font-medium">{{ translate('statistics.calls') }}</th>
                        <th class="pb-1 pl-3 font-medium">
                            {{ translate('statistics.succeeded') }}
                        </th>
                        <th class="pb-1 pl-3 font-medium @max-sm:hidden">
                            {{ translate('statistics.average') }}
                        </th>
                        <th class="pb-1 pl-3 font-medium @max-sm:hidden">
                            {{ translate('statistics.tokens') }}
                        </th>
                    </tr>
                </thead>
                <tbody class="text-secondary-content text-right">
                    <tr
                        v-for="provider in providers"
                        :key="provider.service"
                        class="border-secondary-content/10 border-t">
                        <td class="text-primary-content py-1.5 text-left">{{ provider.label }}</td>
                        <td class="pl-3">{{ formats.count.format(provider.totalCalls) }}</td>
                        <td class="pl-3" :class="{ 'text-danger': provider.succeeded < 80 }">
                            {{ formatPercent(provider.succeeded) }}
                        </td>
                        <td class="pl-3 @max-sm:hidden">
                            {{ formatDuration(provider.averageResponseTime) }}
                        </td>
                        <td class="pl-3 @max-sm:hidden">
                            {{
                                provider.totalTokens
                                    ? formats.compact.format(provider.totalTokens)
                                    : '—'
                            }}
                        </td>
                    </tr>
                </tbody>
            </table>
        </div>
    </div>
</template>
