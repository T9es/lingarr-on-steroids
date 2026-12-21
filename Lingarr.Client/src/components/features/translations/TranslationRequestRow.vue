<template>
    <div
        class="border-field hover:bg-secondary/50 flex items-center gap-2 border-b pr-3 pl-4 transition-colors">
        <CheckboxComponent
            v-if="selectable"
            :model-value="selected"
            @change="$emit('toggle-select')" />

        <button
            type="button"
            class="focus-visible:ring-accent flex min-w-0 flex-1 cursor-pointer items-center gap-3 py-2.5 text-left focus-visible:ring-2 focus-visible:outline-hidden focus-visible:ring-inset"
            :aria-label="translate('library.row.open').format({ title: item.title })"
            @click="$emit('open')">
            <div class="min-w-0 flex-1 md:flex md:items-center md:gap-4">
                <div class="min-w-0 md:flex-1">
                    <div class="flex min-w-0 items-center justify-between gap-2">
                        <span
                            v-if="item.mediaType === MEDIA_TYPE.EPISODE"
                            v-show-title
                            class="min-w-0 truncate font-medium"
                            :title="item.title">
                            {{ item.title }}
                        </span>
                        <span v-else class="min-w-0 truncate font-medium" :title="item.title">
                            {{ item.title }}
                        </span>
                        <span
                            class="border-field bg-secondary text-secondary-content w-16 shrink-0 rounded border px-1.5 py-0.5 text-center text-xs tabular-nums md:hidden">
                            {{ languagePair }}
                        </span>
                    </div>
                    <div
                        v-if="item.isPriority || extraWorkloadTag || sourceLabel"
                        class="text-secondary-content mt-0.5 flex flex-wrap items-center gap-1.5 text-xs">
                        <span
                            v-if="item.isPriority"
                            class="border-accent/50 bg-accent/15 text-primary-content rounded border px-1.5 py-0.25 text-[11px]">
                            {{ translate('translations.priority') }}
                        </span>
                        <span
                            v-if="extraWorkloadTag"
                            class="border-field text-secondary-content rounded border px-1.5 py-0.25 text-[11px]">
                            {{ extraWorkloadTag }}
                        </span>
                        <span v-if="sourceLabel" class="truncate" :title="sourceLabel">
                            {{ sourceLabel }}
                        </span>
                    </div>
                </div>

                <div class="hidden md:flex md:w-20 md:shrink-0 md:justify-center">
                    <span
                        class="border-field bg-secondary text-secondary-content w-16 rounded border px-1.5 py-0.5 text-center text-xs tabular-nums">
                        {{ languagePair }}
                    </span>
                </div>

                <div
                    class="mt-1.5 flex min-w-0 flex-wrap items-center gap-x-2.5 gap-y-1 md:mt-0 md:w-96 md:shrink-0 md:flex-nowrap">
                    <div class="shrink-0 md:w-28">
                        <TranslationRequestStatusBadge :status="item.status" />
                    </div>
                    <template v-if="item.status === TRANSLATION_STATUS.INPROGRESS">
                        <TranslationProgress
                            :progress="item.progress ?? 0"
                            :aria-label="`${item.title}: ${item.progress ?? 0}%`"
                            class="min-w-[6rem]" />
                        <span
                            class="text-secondary-content w-10 shrink-0 text-right text-xs tabular-nums">
                            {{ item.progress ?? 0 }}%
                        </span>
                    </template>
                    <span
                        v-else-if="rowSummary"
                        class="text-secondary-content min-w-0 truncate text-sm"
                        :title="rowSummary">
                        {{ rowSummary }}
                    </span>
                </div>
            </div>
        </button>

        <div class="flex shrink-0 justify-end md:w-28">
            <button
                v-if="canRetry"
                type="button"
                :disabled="busy"
                :aria-label="`${translate('common.retry')}: ${item.title}`"
                :title="translate('common.retry')"
                class="border-accent bg-accent/20 text-primary-content hover:bg-accent/35 focus-visible:ring-accent inline-flex shrink-0 cursor-pointer items-center rounded-md border px-2 py-1 text-sm transition-colors focus-visible:ring-2 focus-visible:outline-hidden disabled:cursor-not-allowed disabled:opacity-60 sm:px-3"
                @click="$emit('action', TRANSLATION_ACTIONS.RETRY)">
                <LoaderCircleIcon v-if="busy" class="size-4 animate-spin" />
                <RetryIcon v-else class="size-4" />
                <span class="ml-1.5 hidden sm:inline">{{ translate('common.retry') }}</span>
            </button>
            <button
                v-else-if="canCancel"
                type="button"
                :disabled="busy"
                :aria-label="`${translate('translations.cancel')}: ${item.title}`"
                :title="translate('translations.cancel')"
                class="border-field text-secondary-content hover:bg-secondary hover:text-primary-content focus-visible:ring-accent inline-flex shrink-0 cursor-pointer items-center rounded-md border px-2 py-1 text-sm transition-colors focus-visible:ring-2 focus-visible:outline-hidden disabled:cursor-not-allowed disabled:opacity-60 sm:px-3"
                @click="$emit('action', TRANSLATION_ACTIONS.CANCEL)">
                <LoaderCircleIcon v-if="busy" class="size-4 animate-spin" />
                <TimesIcon v-else class="size-4" />
                <span class="ml-1.5 hidden sm:inline">{{ translate('translations.cancel') }}</span>
            </button>
        </div>

        <CaretRightIcon class="text-secondary-content size-4 shrink-0" aria-hidden="true" />
    </div>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import { ITranslationRequest, MEDIA_TYPE, TRANSLATION_ACTIONS, TRANSLATION_STATUS } from '@/ts'
import { useI18n } from '@/plugins/i18n'
import CheckboxComponent from '@/components/common/CheckboxComponent.vue'
import TranslationProgress from '@/components/common/TranslationProgress.vue'
import TranslationRequestStatusBadge from '@/components/features/translations/TranslationRequestStatusBadge.vue'
import {
    formatTimestamp,
    nonLibraryWorkloadLabel,
    workloadSourceLabel
} from '@/components/features/translations/workload'
import CaretRightIcon from '@/components/icons/CaretRightIcon.vue'
import LoaderCircleIcon from '@/components/icons/LoaderCircleIcon.vue'
import RetryIcon from '@/components/icons/RetryIcon.vue'
import TimesIcon from '@/components/icons/TimesIcon.vue'

const props = defineProps<{
    item: ITranslationRequest
    selectable?: boolean
    selected?: boolean
    busy?: boolean
}>()

defineEmits<{
    (e: 'open'): void
    (e: 'action', action: TRANSLATION_ACTIONS): void
    (e: 'toggle-select'): void
}>()

const { translate } = useI18n()

const languagePair = computed(
    () => `${props.item.sourceLanguage.toUpperCase()} → ${props.item.targetLanguage.toUpperCase()}`
)

const extraWorkloadTag = computed(() => nonLibraryWorkloadLabel(props.item.workloadKind, translate))

const sourceLabel = computed(() => workloadSourceLabel(props.item, translate))

const canCancel = computed(
    () =>
        props.item.status === TRANSLATION_STATUS.INPROGRESS ||
        props.item.status === TRANSLATION_STATUS.PAUSED ||
        props.item.status === TRANSLATION_STATUS.PENDING
)

const canRetry = computed(
    () =>
        props.item.status === TRANSLATION_STATUS.FAILED ||
        props.item.status === TRANSLATION_STATUS.INTERRUPTED
)

const rowSummary = computed(() => {
    if (props.item.status === TRANSLATION_STATUS.PAUSED) {
        if (props.item.pauseReason) {
            return props.item.pauseReason
        }
        const retryAt = formatTimestamp(props.item.nextRetryAt)
        return retryAt ? translate('translations.nextRetryAt', { time: retryAt }) : ''
    }

    if (
        props.item.status === TRANSLATION_STATUS.FAILED ||
        props.item.status === TRANSLATION_STATUS.INTERRUPTED
    ) {
        if (props.item.latestFailureMessage) {
            return props.item.latestFailureMessage
        }
        return formatTimestamp(props.item.completedAt) ?? ''
    }

    if (props.item.status === TRANSLATION_STATUS.PENDING) {
        if (props.item.mediaType === MEDIA_TYPE.EPISODE) {
            return translate('translations.mediaTypeEpisode')
        }
        if (props.item.mediaType === MEDIA_TYPE.MOVIE) {
            return translate('translations.mediaTypeMovie')
        }
    }

    return formatTimestamp(props.item.completedAt) ?? ''
})
</script>
