<template>
    <span
        :class="TONE_CLASSES[presentation.tone]"
        class="inline-flex items-center gap-1 rounded border px-2 py-0.5 text-xs font-medium whitespace-nowrap">
        <component
            :is="presentation.icon"
            class="h-3 w-3 shrink-0"
            :class="{ 'animate-spin': presentation.spins }"
            aria-hidden="true" />
        <span>{{ translate(`common.status${status}`) }}</span>
    </span>
</template>

<script setup lang="ts">
import { computed, type Component } from 'vue'
import { TRANSLATION_STATUS, TranslationStatus } from '@/ts'
import { useI18n } from '@/plugins/i18n'
import CheckMarkCicleIcon from '@/components/icons/CheckMarkCicleIcon.vue'
import ClockIcon from '@/components/icons/ClockIcon.vue'
import ExclamationIcon from '@/components/icons/ExclamationIcon.vue'
import LoaderCircleIcon from '@/components/icons/LoaderCircleIcon.vue'
import TimesCircleIcon from '@/components/icons/TimesCircleIcon.vue'

type Tone = 'success' | 'info' | 'warning' | 'danger' | 'neutral'

interface Presentation {
    tone: Tone
    icon: Component
    spins?: boolean
}

const TONE_CLASSES: Record<Tone, string> = {
    success: 'bg-success-soft text-success border-success/40',
    info: 'bg-info-soft text-info border-info/40',
    warning: 'bg-warning-soft text-warning border-warning/40',
    danger: 'bg-danger-soft text-danger border-danger/40',
    neutral: 'bg-secondary text-secondary-content border-secondary-content/30'
}

const PRESENTATIONS: Record<TranslationStatus, Presentation> = {
    [TRANSLATION_STATUS.INPROGRESS]: {
        tone: 'info',
        icon: LoaderCircleIcon,
        spins: true
    },
    [TRANSLATION_STATUS.PAUSED]: {
        tone: 'warning',
        icon: ClockIcon
    },
    [TRANSLATION_STATUS.PENDING]: {
        tone: 'info',
        icon: ClockIcon
    },
    [TRANSLATION_STATUS.COMPLETED]: {
        tone: 'success',
        icon: CheckMarkCicleIcon
    },
    [TRANSLATION_STATUS.FAILED]: {
        tone: 'danger',
        icon: ExclamationIcon
    },
    [TRANSLATION_STATUS.INTERRUPTED]: {
        tone: 'warning',
        icon: ExclamationIcon
    },
    [TRANSLATION_STATUS.CANCELLED]: {
        tone: 'neutral',
        icon: TimesCircleIcon
    }
}

const props = defineProps<{
    status: TranslationStatus
}>()

const { translate } = useI18n()

const presentation = computed<Presentation>(
    () => PRESENTATIONS[props.status] ?? { tone: 'neutral', icon: ClockIcon }
)
</script>
