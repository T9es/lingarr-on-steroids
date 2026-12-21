<template>
    <span
        :class="TONE_CLASSES[presentation.tone]"
        :title="tooltip"
        :role="showLabel ? undefined : 'img'"
        :aria-label="showLabel ? undefined : label"
        class="inline-flex items-center gap-1 rounded border px-2 py-0.5 text-xs font-medium whitespace-nowrap">
        <component
            :is="presentation.icon"
            class="h-3 w-3 shrink-0"
            :class="{ 'animate-spin': presentation.spins }" />
        <span v-if="showLabel">{{ label }}</span>
    </span>
</template>

<script setup lang="ts">
import { computed, type Component } from 'vue'
import { normalizeTranslationState, TRANSLATION_STATE, TranslationStateValue } from '@/ts'
import { useI18n } from '@/plugins/i18n'
import { stateHintKey, stateLabelKey } from '@/utils/translationState'
import CheckMarkCicleIcon from '@/components/icons/CheckMarkCicleIcon.vue'
import LoaderCircleIcon from '@/components/icons/LoaderCircleIcon.vue'
import ClockIcon from '@/components/icons/ClockIcon.vue'
import RefreshIcon from '@/components/icons/RefreshIcon.vue'
import QuestionMarkCircleIcon from '@/components/icons/QuestionMarkCircleIcon.vue'
import TimesCircleIcon from '@/components/icons/TimesCircleIcon.vue'
import ExclamationIcon from '@/components/icons/ExclamationIcon.vue'

type Tone = 'success' | 'info' | 'warning' | 'danger' | 'neutral'

interface Presentation {
    tone: Tone
    icon: Component
    spins?: boolean
}

// Green is done, blue is on its way, amber needs a look, red failed, grey needs nothing.
const TONE_CLASSES: Record<Tone, string> = {
    success: 'bg-success-soft text-success border-success/40',
    info: 'bg-info-soft text-info border-info/40',
    warning: 'bg-warning-soft text-warning border-warning/40',
    danger: 'bg-danger-soft text-danger border-danger/40',
    neutral: 'bg-secondary text-secondary-content border-secondary-content/30'
}

const UNKNOWN: Presentation = { tone: 'neutral', icon: QuestionMarkCircleIcon }

const PRESENTATIONS: Record<number, Presentation> = {
    [TRANSLATION_STATE.UNKNOWN]: UNKNOWN,
    [TRANSLATION_STATE.NOT_APPLICABLE]: {
        tone: 'neutral',
        icon: TimesCircleIcon
    },
    [TRANSLATION_STATE.PENDING]: { tone: 'info', icon: ClockIcon },
    [TRANSLATION_STATE.IN_PROGRESS]: {
        tone: 'info',
        icon: LoaderCircleIcon,
        spins: true
    },
    [TRANSLATION_STATE.COMPLETE]: { tone: 'success', icon: CheckMarkCicleIcon },
    [TRANSLATION_STATE.STALE]: { tone: 'warning', icon: RefreshIcon },
    [TRANSLATION_STATE.NO_SUITABLE_SUBTITLES]: {
        tone: 'warning',
        icon: ExclamationIcon
    },
    [TRANSLATION_STATE.FAILED]: { tone: 'danger', icon: ExclamationIcon },
    [TRANSLATION_STATE.AWAITING_SOURCE]: {
        tone: 'neutral',
        icon: ClockIcon
    },
    [TRANSLATION_STATE.OCR_PENDING]: {
        tone: 'info',
        icon: LoaderCircleIcon,
        spins: true
    },
    [TRANSLATION_STATE.OCR_BLOCKED]: { tone: 'danger', icon: ExclamationIcon }
}

const { translate } = useI18n()

const props = withDefaults(
    defineProps<{
        state: TranslationStateValue
        showLabel?: boolean
    }>(),
    {
        showLabel: false
    }
)

/**
 * The API serializes the enum as its name while local stores keep numeric
 * values; normalize so the badge works for both.
 */
const presentation = computed(
    () => PRESENTATIONS[normalizeTranslationState(props.state)] ?? UNKNOWN
)

const label = computed(() => translate(stateLabelKey(props.state)))
const tooltip = computed(() => translate(stateHintKey(props.state)))
</script>
