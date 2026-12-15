import { normalizeTranslationState, TRANSLATION_STATE, TranslationStateValue } from '@/ts'

const STATE_KEYS: Record<number, string> = {
    [TRANSLATION_STATE.UNKNOWN]: 'unknown',
    [TRANSLATION_STATE.NOT_APPLICABLE]: 'notApplicable',
    [TRANSLATION_STATE.PENDING]: 'pending',
    [TRANSLATION_STATE.IN_PROGRESS]: 'inProgress',
    [TRANSLATION_STATE.COMPLETE]: 'complete',
    [TRANSLATION_STATE.STALE]: 'stale',
    [TRANSLATION_STATE.NO_SUITABLE_SUBTITLES]: 'noSuitableSubtitles',
    [TRANSLATION_STATE.FAILED]: 'failed',
    [TRANSLATION_STATE.AWAITING_SOURCE]: 'awaitingSource',
    [TRANSLATION_STATE.OCR_PENDING]: 'ocrPending',
    [TRANSLATION_STATE.OCR_BLOCKED]: 'ocrBlocked'
}

const keyOf = (state: TranslationStateValue): string =>
    STATE_KEYS[normalizeTranslationState(state)] ?? STATE_KEYS[TRANSLATION_STATE.UNKNOWN]

/** The translation key of a state's short name, such as "Translated". */
export const stateLabelKey = (state: TranslationStateValue): string =>
    `translationState.${keyOf(state)}`

/** The translation key of a state's explanation, such as "All translations complete". */
export const stateHintKey = (state: TranslationStateValue): string => {
    const key = keyOf(state)
    return `translationState.tooltip${key.charAt(0).toUpperCase()}${key.slice(1)}`
}
