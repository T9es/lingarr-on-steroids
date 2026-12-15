<template>
    <LibraryDrawer :is-open="!!request" :label="request?.title ?? ''" wide @close="$emit('close')">
        <template #title>{{ request?.title }}</template>
        <div v-if="request" class="flex flex-col gap-6">
            <div class="flex flex-col gap-3">
                <div class="flex flex-wrap items-center gap-2">
                    <TranslationRequestStatusBadge :status="request.status" />
                    <span
                        class="border-field bg-secondary text-secondary-content rounded border px-2 py-0.5 text-xs font-medium tabular-nums">
                        {{ languagePair }}
                    </span>
                    <span
                        v-if="mediaTypeLabel"
                        class="border-field text-secondary-content rounded border px-2 py-0.5 text-xs">
                        {{ mediaTypeLabel }}
                    </span>
                    <span
                        v-if="request.isPriority"
                        class="border-accent/50 bg-accent/15 text-primary-content rounded border px-2 py-0.5 text-xs">
                        {{ translate('translations.priority') }}
                    </span>
                </div>

                <div
                    v-if="request.status === TRANSLATION_STATUS.INPROGRESS"
                    class="flex items-center gap-3">
                    <TranslationProgress
                        :progress="request.progress ?? 0"
                        :aria-label="`${request.title}: ${request.progress ?? 0}%`" />
                    <span class="text-secondary-content shrink-0 text-sm tabular-nums">
                        {{ request.progress ?? 0 }}%
                    </span>
                </div>

                <div
                    v-if="
                        request.status === TRANSLATION_STATUS.PAUSED &&
                        (request.pauseReason || formattedNextRetry)
                    "
                    class="border-warning/40 bg-warning-soft text-warning rounded-md border px-3 py-2 text-sm">
                    <p v-if="request.pauseReason" class="[overflow-wrap:anywhere]">
                        {{ request.pauseReason }}
                    </p>
                    <p v-if="formattedNextRetry" class="mt-1 text-xs opacity-90">
                        {{ translate('translations.nextRetryAt', { time: formattedNextRetry }) }}
                    </p>
                </div>

                <div
                    v-if="isFailureState && request.latestFailureMessage"
                    class="border-danger/40 bg-danger-soft text-danger rounded-md border px-3 py-2 text-sm">
                    <div class="text-xs font-semibold uppercase opacity-80">
                        {{ translate('translations.failureReason') }}
                    </div>
                    <p class="mt-1 [overflow-wrap:anywhere]">
                        {{ request.latestFailureMessage }}
                    </p>
                </div>
            </div>

            <section class="flex flex-wrap gap-2">
                <button
                    v-if="canRetry"
                    type="button"
                    :disabled="busy"
                    :class="PRIMARY_BUTTON"
                    @click="$emit('action', request, TRANSLATION_ACTIONS.RETRY)">
                    <LoaderCircleIcon v-if="busy" class="mr-1.5 size-4 animate-spin" />
                    <RetryIcon v-else class="mr-1.5 size-4" />
                    {{ translate('common.retry') }}
                </button>

                <button
                    v-if="request.status === TRANSLATION_STATUS.FAILED"
                    type="button"
                    :disabled="busy"
                    :class="BUTTON"
                    @click="$emit('review-missing', request)">
                    {{ translate('translations.reviewMissing') }}
                </button>

                <button
                    v-if="canRunTest"
                    type="button"
                    :disabled="busy"
                    :class="BUTTON"
                    @click="$emit('run-test', request)">
                    <TestIcon class="mr-1.5 size-4" />
                    {{ translate('translations.runTest') }}
                </button>

                <button
                    v-if="canCancel"
                    type="button"
                    :disabled="busy"
                    :class="DANGER_BUTTON"
                    @click="$emit('action', request, TRANSLATION_ACTIONS.CANCEL)">
                    <LoaderCircleIcon v-if="busy" class="mr-1.5 size-4 animate-spin" />
                    <TimesIcon v-else class="mr-1.5 size-4" />
                    {{ translate('translations.cancel') }}
                </button>

                <button
                    v-if="canRemove"
                    type="button"
                    :disabled="busy"
                    :class="DANGER_BUTTON"
                    @click="$emit('action', request, TRANSLATION_ACTIONS.REMOVE)">
                    <LoaderCircleIcon v-if="busy" class="mr-1.5 size-4 animate-spin" />
                    <TrashIcon v-else class="mr-1.5 size-4" />
                    {{ translate('translations.delete') }}
                </button>
            </section>

            <section>
                <h3 class="mb-2 text-sm font-semibold">{{ translate('common.details') }}</h3>
                <dl class="border-field divide-field divide-y rounded-md border text-sm">
                    <div class="flex justify-between gap-4 px-3 py-2">
                        <dt class="text-secondary-content shrink-0">
                            {{ translate('translations.workload') }}
                        </dt>
                        <dd class="min-w-0 text-right [overflow-wrap:anywhere]">
                            {{ workloadDisplay }}
                        </dd>
                    </div>
                    <div class="flex justify-between gap-4 px-3 py-2">
                        <dt class="text-secondary-content shrink-0">
                            {{ translate('translations.languages') }}
                        </dt>
                        <dd class="tabular-nums">{{ languagePair }}</dd>
                    </div>
                    <div
                        v-if="request.subtitleToTranslate"
                        class="flex justify-between gap-4 px-3 py-2">
                        <dt class="text-secondary-content shrink-0">
                            {{ translate('translations.subtitleFile') }}
                        </dt>
                        <dd class="min-w-0 text-right font-mono text-xs [overflow-wrap:anywhere]">
                            {{ request.subtitleToTranslate }}
                        </dd>
                    </div>
                    <div v-if="formattedStarted" class="flex justify-between gap-4 px-3 py-2">
                        <dt class="text-secondary-content shrink-0">
                            {{ translate('translations.started') }}
                        </dt>
                        <dd class="text-right tabular-nums">{{ formattedStarted }}</dd>
                    </div>
                    <div v-if="formattedCompleted" class="flex justify-between gap-4 px-3 py-2">
                        <dt class="text-secondary-content shrink-0">
                            {{ translate('translations.completed') }}
                        </dt>
                        <dd class="text-right tabular-nums">{{ formattedCompleted }}</dd>
                    </div>
                    <div v-if="request.pauseReason" class="flex justify-between gap-4 px-3 py-2">
                        <dt class="text-secondary-content shrink-0">
                            {{ translate('translations.pauseReason') }}
                        </dt>
                        <dd class="min-w-0 text-right [overflow-wrap:anywhere]">
                            {{ request.pauseReason }}
                        </dd>
                    </div>
                    <div v-if="formattedNextRetry" class="flex justify-between gap-4 px-3 py-2">
                        <dt class="text-secondary-content shrink-0">
                            {{ translate('translations.nextRetryLabel') }}
                        </dt>
                        <dd class="text-right tabular-nums">{{ formattedNextRetry }}</dd>
                    </div>
                </dl>
            </section>

            <section v-if="isFailureState" class="flex flex-col gap-2">
                <div class="flex items-center justify-between gap-2">
                    <h3 class="text-sm font-semibold">{{ translate('translations.logs') }}</h3>
                    <button
                        type="button"
                        :disabled="logsLoading"
                        :class="SMALL_BUTTON"
                        @click="loadLogs">
                        <ReloadIcon
                            class="mr-1.5 size-3.5"
                            :class="{ 'animate-spin': logsLoading }" />
                        {{ translate('common.refresh') }}
                    </button>
                </div>

                <div
                    class="border-field bg-secondary max-h-96 overflow-y-auto rounded-md border p-3 font-mono text-xs">
                    <div
                        v-if="logsLoading"
                        class="text-secondary-content flex items-center justify-center gap-2 py-8">
                        <LoaderCircleIcon class="size-4 animate-spin" />
                        <span>{{ translate('translations.loadingLogs') }}</span>
                    </div>
                    <div
                        v-else-if="logsError"
                        class="text-danger flex flex-wrap items-center justify-between gap-2 py-4">
                        <span>{{ logsError }}</span>
                        <button type="button" class="cursor-pointer underline" @click="loadLogs">
                            {{ translate('common.retry') }}
                        </button>
                    </div>
                    <div
                        v-else-if="logs.length === 0"
                        class="text-secondary-content py-8 text-center">
                        {{ translate('translations.noLogs') }}
                    </div>
                    <div v-else class="divide-field divide-y">
                        <div v-for="log in logs" :key="log.id" class="py-2 first:pt-0 last:pb-0">
                            <div class="flex flex-wrap items-baseline gap-x-2 gap-y-0.5">
                                <span class="text-secondary-content shrink-0 tabular-nums">
                                    {{ new Date(log.createdAt).toLocaleTimeString() }}
                                </span>
                                <span
                                    class="shrink-0 font-semibold"
                                    :class="logLevelClass(log.level)">
                                    [{{ log.level }}]
                                </span>
                                <span class="min-w-0 [overflow-wrap:anywhere]">
                                    {{ log.message }}
                                </span>
                            </div>
                            <div
                                v-if="log.details"
                                class="text-secondary-content mt-1 pl-4 text-[0.7rem] [overflow-wrap:anywhere] whitespace-pre-wrap">
                                {{ log.details }}
                            </div>
                        </div>
                    </div>
                </div>
            </section>
        </div>
    </LibraryDrawer>
</template>

<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import {
    ITranslationRequest,
    ITranslationRequestLog,
    MEDIA_TYPE,
    TRANSLATION_ACTIONS,
    TRANSLATION_STATUS
} from '@/ts'
import { useI18n } from '@/plugins/i18n'
import { useTranslationRequestStore } from '@/store/translationRequest'
import LibraryDrawer from '@/components/features/library/LibraryDrawer.vue'
import TranslationProgress from '@/components/common/TranslationProgress.vue'
import TranslationRequestStatusBadge from '@/components/features/translations/TranslationRequestStatusBadge.vue'
import {
    formatTimestamp,
    workloadLabel,
    workloadSourceLabel
} from '@/components/features/translations/workload'
import LoaderCircleIcon from '@/components/icons/LoaderCircleIcon.vue'
import ReloadIcon from '@/components/icons/ReloadIcon.vue'
import RetryIcon from '@/components/icons/RetryIcon.vue'
import TestIcon from '@/components/icons/TestIcon.vue'
import TimesIcon from '@/components/icons/TimesIcon.vue'
import TrashIcon from '@/components/icons/TrashIcon.vue'

const props = defineProps<{
    request: ITranslationRequest | null
    busy?: boolean
}>()

defineEmits<{
    (e: 'close'): void
    (e: 'action', request: ITranslationRequest, action: TRANSLATION_ACTIONS): void
    (e: 'review-missing', request: ITranslationRequest): void
    (e: 'run-test', request: ITranslationRequest): void
}>()

const { translate } = useI18n()
const translationRequestStore = useTranslationRequestStore()

const BUTTON =
    'border-field hover:bg-secondary focus-visible:ring-accent inline-flex cursor-pointer items-center rounded-md border px-3 py-1.5 text-sm transition-colors focus-visible:ring-2 focus-visible:outline-hidden disabled:cursor-not-allowed disabled:opacity-60'
const PRIMARY_BUTTON =
    'border-accent bg-accent/20 text-primary-content hover:bg-accent/35 focus-visible:ring-accent inline-flex cursor-pointer items-center rounded-md border px-3 py-1.5 text-sm transition-colors focus-visible:ring-2 focus-visible:outline-hidden disabled:cursor-not-allowed disabled:opacity-60'
const DANGER_BUTTON =
    'border-danger/40 text-danger hover:bg-danger-soft focus-visible:ring-accent inline-flex cursor-pointer items-center rounded-md border px-3 py-1.5 text-sm transition-colors focus-visible:ring-2 focus-visible:outline-hidden disabled:cursor-not-allowed disabled:opacity-60'
const SMALL_BUTTON =
    'border-field text-secondary-content hover:bg-secondary hover:text-primary-content focus-visible:ring-accent inline-flex cursor-pointer items-center rounded-md border px-2.5 py-1 text-xs transition-colors focus-visible:ring-2 focus-visible:outline-hidden disabled:cursor-not-allowed disabled:opacity-60'

const logs = ref<ITranslationRequestLog[]>([])
const logsLoading = ref(false)
const logsError = ref<string | null>(null)

const isFailureState = computed(
    () =>
        props.request?.status === TRANSLATION_STATUS.FAILED ||
        props.request?.status === TRANSLATION_STATUS.INTERRUPTED
)

const canCancel = computed(
    () =>
        props.request?.status === TRANSLATION_STATUS.INPROGRESS ||
        props.request?.status === TRANSLATION_STATUS.PAUSED ||
        props.request?.status === TRANSLATION_STATUS.PENDING
)

const canRetry = computed(() => isFailureState.value)

const canRemove = computed(
    () =>
        props.request?.status === TRANSLATION_STATUS.FAILED ||
        props.request?.status === TRANSLATION_STATUS.INTERRUPTED ||
        props.request?.status === TRANSLATION_STATUS.COMPLETED ||
        props.request?.status === TRANSLATION_STATUS.CANCELLED
)

const canRunTest = computed(() => {
    if (!props.request) {
        return false
    }
    return Boolean(
        props.request.subtitleToTranslate || (props.request.mediaId && props.request.mediaType)
    )
})

const languagePair = computed(() =>
    props.request
        ? `${props.request.sourceLanguage.toUpperCase()} → ${props.request.targetLanguage.toUpperCase()}`
        : ''
)

const mediaTypeLabel = computed(() => {
    if (!props.request) {
        return ''
    }
    if (props.request.mediaType === MEDIA_TYPE.EPISODE) {
        return translate('translations.mediaTypeEpisode')
    }
    if (props.request.mediaType === MEDIA_TYPE.MOVIE) {
        return translate('translations.mediaTypeMovie')
    }
    return props.request.mediaType
})

const workloadDisplay = computed(() => {
    if (!props.request) {
        return ''
    }
    const kind = workloadLabel(props.request.workloadKind, translate)
    const source = workloadSourceLabel(props.request, translate)
    return source ? `${kind} · ${source}` : kind
})

const formattedStarted = computed(() => formatTimestamp(props.request?.startedAt))
const formattedCompleted = computed(() => formatTimestamp(props.request?.completedAt))
const formattedNextRetry = computed(() => formatTimestamp(props.request?.nextRetryAt))

const loadLogs = async () => {
    const request = props.request
    if (!request || !isFailureState.value) {
        logs.value = []
        logsError.value = null
        logsLoading.value = false
        return
    }

    const requestId = request.id
    logsLoading.value = true
    logsError.value = null
    try {
        const fetched = await translationRequestStore.getLogs(requestId)
        if (props.request?.id === requestId) {
            logs.value = fetched
        }
    } catch (error) {
        console.error('Failed to load translation request logs', error)
        if (props.request?.id === requestId) {
            logsError.value = translate('translations.loadLogsError')
        }
    } finally {
        if (props.request?.id === requestId) {
            logsLoading.value = false
        }
    }
}

watch(
    () => [props.request?.id, props.request?.status] as const,
    () => {
        logs.value = []
        if (props.request && isFailureState.value) {
            void loadLogs()
        }
    },
    { immediate: true }
)

const logLevelClass = (level: string): string => {
    switch (level.toUpperCase()) {
        case 'ERROR':
            return 'text-danger'
        case 'WARNING':
            return 'text-warning'
        case 'INFORMATION':
            return 'text-success'
        default:
            return 'text-info'
    }
}
</script>
