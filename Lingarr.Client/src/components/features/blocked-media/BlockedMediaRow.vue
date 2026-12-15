<template>
    <div
        class="border-field hover:bg-secondary/50 flex items-center gap-2 border-b pr-3 pl-4 transition-colors">
        <button
            type="button"
            class="focus-visible:ring-accent flex min-w-0 flex-1 cursor-pointer items-center gap-3 py-2.5 text-left focus-visible:ring-2 focus-visible:outline-hidden focus-visible:ring-inset"
            :aria-label="translate('library.row.open').format({ title: item.title })"
            @click="$emit('open')">
            <div class="min-w-0 flex-1 md:flex md:items-center md:gap-4">
                <div class="flex min-w-0 items-center justify-between gap-2 md:flex-1">
                    <span class="min-w-0 truncate font-medium" :title="item.title">
                        {{ item.title }}
                    </span>
                    <span
                        class="border-field text-secondary-content shrink-0 rounded border px-1.5 py-0.5 text-xs md:hidden">
                        {{ mediaTypeLabel }}
                    </span>
                </div>

                <div class="hidden md:flex md:w-20 md:shrink-0 md:justify-center">
                    <span
                        class="border-field text-secondary-content rounded border px-1.5 py-0.5 text-xs">
                        {{ mediaTypeLabel }}
                    </span>
                </div>

                <div
                    class="mt-1.5 flex min-w-0 flex-wrap items-center gap-x-2.5 gap-y-1 md:mt-0 md:w-88 md:shrink-0 md:flex-nowrap">
                    <TranslationStateBadge
                        :state="item.translationState"
                        show-label
                        class="shrink-0" />
                    <span
                        v-if="summary"
                        class="text-secondary-content min-w-0 truncate text-sm"
                        :title="summary">
                        {{ summary }}
                    </span>
                </div>
            </div>
        </button>

        <div class="flex shrink-0 justify-end md:w-28">
            <button
                type="button"
                :disabled="busy || disabled"
                :aria-label="`${actionLabel}: ${item.title}`"
                :title="actionLabel"
                class="border-accent bg-accent/20 text-primary-content hover:bg-accent/35 focus-visible:ring-accent inline-flex shrink-0 cursor-pointer items-center rounded-md border px-2 py-1 text-sm transition-colors focus-visible:ring-2 focus-visible:outline-hidden disabled:cursor-not-allowed disabled:opacity-60 sm:px-3"
                @click="$emit('action')">
                <LoaderCircleIcon v-if="busy" class="size-4 animate-spin" />
                <RefreshIcon v-else class="size-4" />
                <span class="ml-1.5 hidden sm:inline">{{ actionLabel }}</span>
            </button>
        </div>

        <CaretRightIcon class="text-secondary-content size-4 shrink-0" aria-hidden="true" />
    </div>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import { IBlockedMediaItem, normalizeTranslationState, TRANSLATION_STATE } from '@/ts'
import { useI18n } from '@/plugins/i18n'
import { formatTimestamp } from '@/components/features/translations/workload'
import TranslationStateBadge from '@/components/common/TranslationStateBadge.vue'
import CaretRightIcon from '@/components/icons/CaretRightIcon.vue'
import LoaderCircleIcon from '@/components/icons/LoaderCircleIcon.vue'
import RefreshIcon from '@/components/icons/RefreshIcon.vue'

const props = defineProps<{
    item: IBlockedMediaItem
    actionLabel: string
    busy?: boolean
    disabled?: boolean
}>()

defineEmits<{
    (e: 'open'): void
    (e: 'action'): void
}>()

const { translate } = useI18n()

const state = computed(() => normalizeTranslationState(props.item.translationState))

const mediaTypeLabel = computed(() =>
    props.item.mediaType === 'episode'
        ? translate('translations.mediaTypeEpisode')
        : translate('translations.mediaTypeMovie')
)

const summary = computed(() => {
    if (state.value === TRANSLATION_STATE.OCR_BLOCKED) {
        if (props.item.ocrQualityScore != null && props.item.ocrMinimumQualityScore != null) {
            return translate('translations.ocrScoreSummary', {
                score: props.item.ocrQualityScore,
                min: props.item.ocrMinimumQualityScore
            })
        }
        if (props.item.ocrIssueSummary) {
            return props.item.ocrIssueSummary
        }
    }

    if (state.value === TRANSLATION_STATE.FAILED && props.item.failureMessage) {
        return props.item.failureMessage
    }

    return formatTimestamp(props.item.lastEvaluatedAt) ?? ''
})
</script>
