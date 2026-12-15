<template>
    <LibraryDrawer :is-open="!!item" :label="item?.title ?? ''" @close="$emit('close')">
        <template #title>{{ item?.title }}</template>
        <div v-if="item" class="flex flex-col gap-6">
            <div class="flex flex-col gap-2">
                <div class="flex flex-wrap items-center gap-2">
                    <TranslationStateBadge :state="item.translationState" show-label />
                    <span
                        class="border-field text-secondary-content rounded border px-2 py-0.5 text-xs">
                        {{ mediaTypeLabel }}
                    </span>
                </div>
                <p class="text-secondary-content text-sm leading-snug">
                    {{ stateExplanation }}
                </p>
            </div>

            <div
                v-if="isOcrBlocked && item.ocrIssueSummary"
                class="rounded-md border px-3 py-2 text-sm"
                :class="
                    item.ocrPassesCurrentThreshold
                        ? 'border-info/40 bg-info-soft text-info'
                        : 'border-danger/40 bg-danger-soft text-danger'
                ">
                <div class="text-xs font-semibold uppercase opacity-80">
                    {{ translate('translations.ocrIssueSummary') }}
                </div>
                <p class="mt-1 [overflow-wrap:anywhere]">{{ item.ocrIssueSummary }}</p>
            </div>

            <div
                v-else-if="isFailed && item.failureMessage"
                class="border-danger/40 bg-danger-soft text-danger rounded-md border px-3 py-2 text-sm">
                <div class="text-xs font-semibold uppercase opacity-80">
                    {{ translate('translations.failureReason') }}
                </div>
                <p class="mt-1 [overflow-wrap:anywhere]">{{ item.failureMessage }}</p>
            </div>

            <section class="flex flex-col gap-2">
                <div class="flex flex-wrap gap-2">
                    <button
                        type="button"
                        :disabled="busy || disabled"
                        :class="PRIMARY_BUTTON"
                        @click="$emit('action', item)">
                        <LoaderCircleIcon v-if="busy" class="mr-1.5 size-4 animate-spin" />
                        <RefreshIcon v-else class="mr-1.5 size-4" />
                        {{ actionLabel }}
                    </button>
                </div>
                <p
                    v-if="feedback"
                    role="status"
                    class="text-sm"
                    :class="feedback.ok ? 'text-success' : 'text-danger'">
                    {{ feedback.message }}
                </p>
            </section>

            <section>
                <h3 class="mb-2 text-sm font-semibold">{{ translate('common.details') }}</h3>
                <dl class="border-field divide-field divide-y rounded-md border text-sm">
                    <div class="flex justify-between gap-4 px-3 py-2">
                        <dt class="text-secondary-content shrink-0">
                            {{ translate('translations.mediaType') }}
                        </dt>
                        <dd class="text-right">{{ mediaTypeLabel }}</dd>
                    </div>
                    <div class="flex justify-between gap-4 px-3 py-2">
                        <dt class="text-secondary-content shrink-0">
                            {{ translate('translations.lastEvaluated') }}
                        </dt>
                        <dd class="text-right tabular-nums">
                            {{ formattedEvaluated ?? '-' }}
                        </dd>
                    </div>
                    <div
                        v-if="
                            formattedSubtitleCheck && formattedSubtitleCheck !== formattedEvaluated
                        "
                        class="flex justify-between gap-4 px-3 py-2">
                        <dt class="text-secondary-content shrink-0">
                            {{ translate('translations.lastSubtitleCheck') }}
                        </dt>
                        <dd class="text-right tabular-nums">{{ formattedSubtitleCheck }}</dd>
                    </div>
                    <template v-if="isOcrBlocked">
                        <div class="flex justify-between gap-4 px-3 py-2">
                            <dt class="text-secondary-content shrink-0">
                                {{ translate('translations.streamIndex') }}
                            </dt>
                            <dd class="text-right tabular-nums">{{ streamLabel }}</dd>
                        </div>
                        <div
                            v-if="item.ocrQualityScore != null"
                            class="flex justify-between gap-4 px-3 py-2">
                            <dt class="text-secondary-content shrink-0">
                                {{ translate('translations.ocrQualityScore') }}
                            </dt>
                            <dd class="text-right tabular-nums">{{ item.ocrQualityScore }}/100</dd>
                        </div>
                        <div
                            v-if="item.ocrMinimumQualityScore != null"
                            class="flex justify-between gap-4 px-3 py-2">
                            <dt class="text-secondary-content shrink-0">
                                {{ translate('translations.ocrMinimumScore') }}
                            </dt>
                            <dd class="text-right tabular-nums">
                                {{ item.ocrMinimumQualityScore }}
                            </dd>
                        </div>
                    </template>
                </dl>
            </section>
        </div>
    </LibraryDrawer>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import { IBlockedMediaItem, normalizeTranslationState, TRANSLATION_STATE } from '@/ts'
import { useI18n } from '@/plugins/i18n'
import { stateHintKey } from '@/utils/translationState'
import { formatTimestamp } from '@/components/features/translations/workload'
import LibraryDrawer from '@/components/features/library/LibraryDrawer.vue'
import TranslationStateBadge from '@/components/common/TranslationStateBadge.vue'
import LoaderCircleIcon from '@/components/icons/LoaderCircleIcon.vue'
import RefreshIcon from '@/components/icons/RefreshIcon.vue'

const props = defineProps<{
    item: IBlockedMediaItem | null
    actionLabel: string
    busy?: boolean
    disabled?: boolean
    feedback?: { ok: boolean; message: string } | null
}>()

defineEmits<{
    (e: 'close'): void
    (e: 'action', item: IBlockedMediaItem): void
}>()

const { translate } = useI18n()

const PRIMARY_BUTTON =
    'border-accent bg-accent/20 text-primary-content hover:bg-accent/35 focus-visible:ring-accent inline-flex cursor-pointer items-center rounded-md border px-3 py-1.5 text-sm transition-colors focus-visible:ring-2 focus-visible:outline-hidden disabled:cursor-not-allowed disabled:opacity-60'

const state = computed(() =>
    props.item ? normalizeTranslationState(props.item.translationState) : TRANSLATION_STATE.UNKNOWN
)
const isOcrBlocked = computed(() => state.value === TRANSLATION_STATE.OCR_BLOCKED)
const isFailed = computed(() => state.value === TRANSLATION_STATE.FAILED)

const mediaTypeLabel = computed(() =>
    props.item?.mediaType === 'episode'
        ? translate('translations.mediaTypeEpisode')
        : translate('translations.mediaTypeMovie')
)

const stateExplanation = computed(() =>
    props.item ? translate(stateHintKey(props.item.translationState)) : ''
)

const streamLabel = computed(() =>
    props.item?.streamIndex == null
        ? translate('translationState.unknown')
        : String(props.item.streamIndex)
)

const formattedEvaluated = computed(() => formatTimestamp(props.item?.lastEvaluatedAt))
const formattedSubtitleCheck = computed(() => formatTimestamp(props.item?.lastSubtitleCheckAt))
</script>
