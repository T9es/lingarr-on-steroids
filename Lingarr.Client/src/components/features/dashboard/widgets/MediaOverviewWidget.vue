<template>
    <div class="flex h-full flex-col">
        <div class="mb-3 flex items-center justify-between gap-2">
            <h3 class="text-primary-content/70 truncate text-sm font-medium">
                {{ translate('statistics.mediaOverview') }}
            </h3>
        </div>

        <div v-if="loading" class="flex flex-1 items-center justify-center">
            <LoaderCircleIcon class="text-accent size-5 animate-spin" />
        </div>

        <div v-else-if="error" class="text-danger flex flex-1 items-center justify-center text-sm">
            {{ error }}
        </div>

        <div
            v-else-if="!statistics"
            class="text-secondary-content flex flex-1 items-center justify-center text-sm">
            {{ translate('statistics.notAvailable') }}
        </div>

        <div v-else class="grid min-h-0 flex-1 grid-cols-2 gap-2.5 sm:gap-3">
            <router-link
                v-for="item in items"
                :key="item.to"
                :to="item.to"
                class="border-field bg-primary/60 hover:bg-primary hover:border-accent/50 focus-visible:ring-accent group flex min-w-0 flex-col justify-between rounded-md border p-2.5 transition-colors focus-visible:ring-2 focus-visible:outline-hidden sm:p-3">
                <div class="flex items-center justify-between gap-2">
                    <span
                        class="text-secondary-content flex min-w-0 items-center gap-1 truncate text-xs font-medium">
                        <span class="truncate">{{ item.label }}</span>
                        <CaretRightIcon
                            class="size-3 shrink-0 opacity-50 transition-transform group-hover:translate-x-0.5 group-hover:opacity-100"
                            aria-hidden="true" />
                    </span>
                    <span class="text-secondary-content text-xs tabular-nums">
                        {{ item.percent }}%
                    </span>
                </div>

                <div class="mt-1.5 flex flex-wrap items-baseline gap-x-1.5">
                    <span class="text-primary-content text-xl font-semibold tabular-nums">
                        {{ formatNumber(item.translated) }}
                    </span>
                    <span class="text-secondary-content text-xs tabular-nums">
                        / {{ formatNumber(item.total) }} {{ translate('statistics.translated') }}
                    </span>
                </div>

                <div
                    role="progressbar"
                    :aria-valuenow="item.percent"
                    aria-valuemin="0"
                    aria-valuemax="100"
                    :aria-label="`${item.label} ${translate('statistics.translated')}`"
                    class="border-field bg-secondary mt-2 h-1.5 w-full overflow-hidden rounded-full border">
                    <div
                        class="h-full rounded-full transition-all duration-500"
                        :class="item.percent >= 100 ? 'bg-success' : 'bg-accent'"
                        :style="{ width: `${item.percent}%` }" />
                </div>
            </router-link>
        </div>
    </div>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import { MEDIA_TYPE, Statistics } from '@/ts'
import { useI18n } from '@/plugins/i18n'
import CaretRightIcon from '@/components/icons/CaretRightIcon.vue'
import LoaderCircleIcon from '@/components/icons/LoaderCircleIcon.vue'

const props = defineProps<{
    loading: boolean
    error?: string
    statistics?: Statistics
}>()

const { translate, locale } = useI18n()

const formatNumber = (num: number): string => new Intl.NumberFormat(locale.value).format(num)

const toPercent = (translated: number, total: number): number => {
    if (total <= 0) return 0
    return Math.min(100, Math.round((translated / total) * 100))
}

const items = computed(() => {
    if (!props.statistics) return []
    const moviesTranslated = props.statistics.translationsByMediaType?.[MEDIA_TYPE.MOVIE] ?? 0
    const episodesTranslated = props.statistics.translationsByMediaType?.[MEDIA_TYPE.EPISODE] ?? 0
    const totalMovies = props.statistics.totalMovies ?? 0
    const totalEpisodes = props.statistics.totalEpisodes ?? 0

    return [
        {
            to: '/movies',
            label: translate('statistics.movies'),
            translated: moviesTranslated,
            total: totalMovies,
            percent: toPercent(moviesTranslated, totalMovies)
        },
        {
            to: '/shows',
            label: translate('tvShows.episodes'),
            translated: episodesTranslated,
            total: totalEpisodes,
            percent: toPercent(episodesTranslated, totalEpisodes)
        }
    ]
})
</script>
