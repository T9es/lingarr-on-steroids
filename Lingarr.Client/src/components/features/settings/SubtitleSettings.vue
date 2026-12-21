<template>
    <div class="flex flex-col gap-4">
        <CardComponent :title="translate('settings.subtitle.title')">
            <template #content>
                <SaveNotification ref="saveNotification" />

                <div class="flex flex-col gap-4 md:flex-row md:gap-6">
                    <nav
                        class="flex shrink-0 flex-wrap gap-1.5 md:w-44 md:flex-col md:flex-nowrap md:gap-1"
                        :aria-label="translate('settings.subtitle.title')">
                        <button
                            v-for="name in SECTIONS"
                            :key="name"
                            type="button"
                            class="cursor-pointer rounded-md px-3 py-2 text-left text-sm whitespace-nowrap transition-colors"
                            :class="
                                section === name
                                    ? 'bg-accent/20 text-primary-content font-semibold'
                                    : 'text-secondary-content hover:bg-accent/10'
                            "
                            :aria-current="section === name ? 'page' : undefined"
                            @click="section = name">
                            {{ translate(`settings.subtitle.section.${name}.name`) }}
                        </button>
                    </nav>

                    <div class="min-w-0 flex-1">
                        <h3 class="text-primary-content font-semibold">
                            {{ translate(`settings.subtitle.section.${section}.question`) }}
                        </h3>

                        <div v-if="section === 'output'">
                            <SettingRow
                                :label="translate('settings.subtitle.option.embed.label')"
                                :hint="translate('settings.subtitle.option.embed.hint')"
                                :details="translate('settings.subtitle.embedModeDescription')">
                                <SelectComponent
                                    v-model:selected="embedMode"
                                    class="w-80 max-w-full"
                                    :options="embedOptions" />
                            </SettingRow>
                        </div>

                        <SettingRow
                            v-for="option in toggles[section].main"
                            :key="option.id"
                            :label="translate(`settings.subtitle.option.${option.id}.label`)"
                            :hint="translate(`settings.subtitle.option.${option.id}.hint`)"
                            :details="translate(option.details)">
                            <ToggleButton
                                v-model="option.model.value"
                                :aria-label="
                                    translate(`settings.subtitle.option.${option.id}.label`)
                                " />
                        </SettingRow>

                        <template v-if="section === 'output'">
                            <SettingRow
                                v-if="useSubtitleTagging === 'true'"
                                :label="translate('settings.subtitle.subtitleTag')"
                                nested>
                                <div class="w-48">
                                    <InputComponent
                                        v-model="subtitleTag"
                                        validation-type="string"
                                        :aria-label="translate('settings.subtitle.subtitleTag')" />
                                </div>
                            </SettingRow>
                            <p
                                v-if="
                                    cleanupOrphanedSubtitles === 'true' &&
                                    useSubtitleTagging !== 'true'
                                "
                                class="border-warning/40 bg-warning-soft text-warning mt-2 rounded-md border p-3 text-sm">
                                {{ translate('settings.subtitle.cleanupRequiresTagging') }}
                            </p>
                        </template>

                        <template v-if="section === 'checks' && validationEnabled === 'true'">
                            <SettingRow
                                v-for="limit in limits"
                                :key="limit.id"
                                :label="translate(`settings.subtitle.limit.${limit.id}.label`)"
                                :hint="
                                    translate(`settings.subtitle.limit.${limit.id}.hint`).format({
                                        size: maxFileSize
                                    })
                                "
                                nested>
                                <div class="w-28">
                                    <InputComponent
                                        v-model="limit.model.value"
                                        validation-type="number"
                                        :aria-label="
                                            translate(`settings.subtitle.limit.${limit.id}.label`)
                                        " />
                                </div>
                            </SettingRow>
                        </template>

                        <details v-if="section !== 'checks'" :key="section" class="mt-3">
                            <summary
                                class="text-secondary-content hover:text-primary-content w-fit cursor-pointer text-sm select-none">
                                {{ translate('settings.subtitle.advanced') }}
                            </summary>

                            <SettingRow
                                v-for="option in toggles[section].advanced"
                                :key="option.id"
                                :label="translate(`settings.subtitle.option.${option.id}.label`)"
                                :hint="translate(`settings.subtitle.option.${option.id}.hint`)"
                                :details="translate(option.details)">
                                <ToggleButton
                                    v-model="option.model.value"
                                    :aria-label="
                                        translate(`settings.subtitle.option.${option.id}.label`)
                                    " />
                            </SettingRow>

                            <SettingRow
                                v-if="section === 'source' && stripAssDrawingCommands === 'true'"
                                :label="translate('settings.subtitle.option.cleanSource.label')"
                                :hint="translate('settings.subtitle.option.cleanSource.hint')"
                                :details="
                                    translate('settings.subtitle.cleanSourceAssDrawingsDescription')
                                "
                                nested>
                                <ToggleButton
                                    v-model="cleanSourceAssDrawings"
                                    :aria-label="
                                        translate('settings.subtitle.option.cleanSource.label')
                                    " />
                            </SettingRow>

                            <template v-if="section === 'ocr'">
                                <SettingRow
                                    :label="translate('settings.subtitle.ocrMinQualityScore')"
                                    :hint="translate('settings.subtitle.ocrMinQualityScoreHint')"
                                    :details="
                                        translate('settings.subtitle.ocrMinQualityScoreDescription')
                                    ">
                                    <div class="w-28">
                                        <InputComponent
                                            v-model="ocrMinQualityScore"
                                            validation-type="number"
                                            :aria-label="
                                                translate('settings.subtitle.ocrMinQualityScore')
                                            " />
                                    </div>
                                </SettingRow>
                                <SettingRow
                                    :label="translate('settings.subtitle.ocrLanguages')"
                                    :hint="translate('settings.subtitle.ocrLanguagesHint')"
                                    :details="
                                        translate('settings.subtitle.ocrLanguagesDescription')
                                    ">
                                    <div class="w-28">
                                        <InputComponent
                                            v-model="ocrLanguages"
                                            validation-type="string"
                                            :aria-label="
                                                translate('settings.subtitle.ocrLanguages')
                                            " />
                                    </div>
                                </SettingRow>
                            </template>

                            <SettingRow
                                v-if="section === 'output'"
                                :label="translate('settings.subtitle.subtitleTagShort')"
                                :details="
                                    translate('settings.subtitle.subtitleTagShortDescription')
                                ">
                                <div class="w-48">
                                    <InputComponent
                                        v-model="subtitleTagShort"
                                        validation-type="string"
                                        :aria-label="
                                            translate('settings.subtitle.subtitleTagShort')
                                        " />
                                </div>
                            </SettingRow>
                        </details>
                    </div>
                </div>
            </template>
        </CardComponent>

        <SubtitleMaintenance />
    </div>
</template>

<script setup lang="ts">
import { computed, ref, WritableComputedRef } from 'vue'
import { ISettings, SETTINGS } from '@/ts'
import { useSettingStore } from '@/store/setting'
import { useI18n } from '@/plugins/i18n'
import { formatBytes } from '@/utils/bytes'

import CardComponent from '@/components/common/CardComponent.vue'
import SaveNotification from '@/components/common/SaveNotification.vue'
import ToggleButton from '@/components/common/ToggleButton.vue'
import InputComponent from '@/components/common/InputComponent.vue'
import SelectComponent from '@/components/common/SelectComponent.vue'
import SettingRow from '@/components/common/SettingRow.vue'
import SubtitleMaintenance from '@/components/features/settings/SubtitleMaintenance.vue'

const SECTIONS = ['source', 'ocr', 'output', 'checks'] as const

interface Toggle {
    id: string
    model: WritableComputedRef<string>
    details: string
}

const { translate } = useI18n()
const settingsStore = useSettingStore()
const saveNotification = ref<InstanceType<typeof SaveNotification> | null>(null)
const section = ref<(typeof SECTIONS)[number]>('source')

const read = (key: keyof ISettings, fallback: string): string =>
    (settingsStore.getSetting(key) as string) ?? fallback

const save = (key: keyof ISettings, value: string) => {
    settingsStore.updateSetting(key, value, true)
    saveNotification.value?.show()
}

const setting = (key: keyof ISettings, fallback = '') =>
    computed({
        get: () => read(key, fallback),
        set: (value: string) => save(key, value)
    })

// Half-typed numbers stay in the field but are not saved.
const numberSetting = (key: keyof ISettings, fallback = '') =>
    computed({
        get: () => read(key, fallback),
        set: (value: string) => {
            const isNumber = value.trim() !== '' && !Number.isNaN(Number(value))
            settingsStore.updateSetting(key, value, isNumber)
            if (isNumber) saveNotification.value?.show()
        }
    })

const skipWhenTargetEmbedded = setting(SETTINGS.SKIP_WHEN_TARGET_EMBEDDED)
const ignoreCaptions = setting(SETTINGS.IGNORE_CAPTIONS)
const translateSupplemental = setting(SETTINGS.TRANSLATE_SUPPLEMENTAL_SUBTITLES, 'false')
const detectUnknownLanguages = setting(SETTINGS.DETECT_UNKNOWN_LANGUAGES)
const cleanSourceAssDrawings = setting(SETTINGS.CLEAN_SOURCE_ASS_DRAWINGS, 'true')
const ocrEnabled = setting(SETTINGS.SUBTITLE_OCR_ENABLED, 'true')
const ocrAutoQueue = setting(SETTINGS.SUBTITLE_OCR_AUTO_QUEUE, 'true')
const ocrPrompt = setting(SETTINGS.SUBTITLE_OCR_TRANSLATION_PROMPT_ENABLED, 'true')
const ocrMinQualityScore = numberSetting(SETTINGS.SUBTITLE_OCR_MIN_QUALITY_SCORE, '70')
const fixOverlappingSubtitles = setting(SETTINGS.FIX_OVERLAPPING_SUBTITLES)
const stripSubtitleFormatting = setting(SETTINGS.STRIP_SUBTITLE_FORMATTING)
const addTranslatorInfo = setting(SETTINGS.ADD_TRANSLATOR_INFO)
const removeLanguageTag = setting(SETTINGS.REMOVE_LANGUAGE_TAG)
const useSubtitleTagging = setting(SETTINGS.USE_SUBTITLE_TAGGING)
const subtitleTag = setting(SETTINGS.SUBTITLE_TAG)
const subtitleTagShort = setting(SETTINGS.SUBTITLE_TAG_SHORT)
const cleanupOrphanedSubtitles = setting(SETTINGS.CLEANUP_ORPHANED_SUBTITLES)
const qualityGate = setting(SETTINGS.ENABLE_POST_TRANSLATION_QUALITY_GATE, 'false')
const validationEnabled = setting(SETTINGS.SUBTITLE_VALIDATION_ENABLED)

const ocrLanguages = computed({
    get: () => read(SETTINGS.SUBTITLE_OCR_LANGUAGES, 'auto'),
    set: (value: string) => save(SETTINGS.SUBTITLE_OCR_LANGUAGES, value || 'auto')
})

const plainSrtCopy = computed({
    get: () => (read(SETTINGS.SUBTITLE_OUTPUT_MODE, '') === 'both' ? 'true' : 'false'),
    set: (value: string) =>
        save(SETTINGS.SUBTITLE_OUTPUT_MODE, value === 'true' ? 'both' : 'match-source')
})

const stripAssDrawingCommands = computed({
    get: () => read(SETTINGS.STRIP_ASS_DRAWING_COMMANDS, 'true'),
    set: (value: string) => {
        save(SETTINGS.STRIP_ASS_DRAWING_COMMANDS, value)
        if (value === 'false') save(SETTINGS.CLEAN_SOURCE_ASS_DRAWINGS, 'false')
    }
})

const embedMode = computed({
    get: () => {
        if (read(SETTINGS.EMBED_IN_CONTAINER, '') === 'true') return 'always'
        if (read(SETTINGS.EMBED_WHEN_PATH_TOO_LONG, '') === 'true') return 'when_too_long'
        return 'never'
    },
    set: (value: string) => {
        save(SETTINGS.EMBED_IN_CONTAINER, value === 'always' ? 'true' : 'false')
        save(SETTINGS.EMBED_WHEN_PATH_TOO_LONG, value === 'when_too_long' ? 'true' : 'false')
    }
})
const embedOptions = computed(() => [
    { value: 'always', label: translate('settings.subtitle.embedModeAlways') },
    { value: 'when_too_long', label: translate('settings.subtitle.embedModeWhenTooLong') },
    { value: 'never', label: translate('settings.subtitle.embedModeNever') }
])

const toggle = (id: string, model: WritableComputedRef<string>, details: string): Toggle => ({
    id,
    model,
    details
})

const toggles = {
    source: {
        main: [
            toggle(
                'skipTarget',
                skipWhenTargetEmbedded,
                'settings.subtitle.skipWhenTargetEmbeddedDescription'
            ),
            toggle('skipCaptioned', ignoreCaptions, 'settings.subtitle.ignoreCaptionsDescription'),
            toggle(
                'supplemental',
                translateSupplemental,
                'settings.subtitle.translateSupplementalSubtitlesDescription'
            ),
            toggle(
                'detectLanguage',
                detectUnknownLanguages,
                'settings.subtitle.detectUnknownLanguagesDescription'
            )
        ],
        advanced: [
            toggle(
                'stripDrawings',
                stripAssDrawingCommands,
                'settings.subtitle.stripAssDrawingCommandsDescription'
            )
        ]
    },
    ocr: {
        main: [
            toggle('ocr', ocrEnabled, 'settings.subtitle.ocrEnabledDescription'),
            toggle('ocrAuto', ocrAutoQueue, 'settings.subtitle.ocrAutoQueueDescription'),
            toggle('ocrPrompt', ocrPrompt, 'settings.subtitle.ocrTranslationPromptDescription')
        ],
        advanced: []
    },
    output: {
        main: [
            toggle('plainSrt', plainSrtCopy, 'settings.subtitle.keepAssSsaWithSrtDescription'),
            toggle(
                'stripFormatting',
                stripSubtitleFormatting,
                'settings.subtitle.stripSubtitleFormattingDescription'
            ),
            toggle(
                'cleanupOrphans',
                cleanupOrphanedSubtitles,
                'settings.subtitle.cleanupOrphanedSubtitlesDescription'
            ),
            toggle('tagging', useSubtitleTagging, 'settings.subtitle.useSubtitleTaggingDescription')
        ],
        advanced: [
            toggle(
                'fixOverlaps',
                fixOverlappingSubtitles,
                'settings.subtitle.fixOverlappingSubtitlesDescription'
            ),
            toggle(
                'translatorInfo',
                addTranslatorInfo,
                'settings.subtitle.addTranslatorInfoDescription'
            ),
            toggle(
                'removeLanguageTag',
                removeLanguageTag,
                'settings.subtitle.removeLanguageTagDescription'
            )
        ]
    },
    checks: {
        main: [
            toggle(
                'qualityGate',
                qualityGate,
                'settings.translation.enablePostTranslationQualityGateDescription'
            ),
            toggle('validation', validationEnabled, 'settings.validation.description')
        ],
        advanced: []
    }
}

const limit = (id: string, key: keyof ISettings) => ({ id, model: numberSetting(key) })

const limits = [
    limit('minDuration', SETTINGS.SUBTITLE_VALIDATION_MINDURATIONMS),
    limit('maxDuration', SETTINGS.SUBTITLE_VALIDATION_MAXDURATIONSECS),
    limit('minLength', SETTINGS.SUBTITLE_VALIDATION_MINSUBTITLELENGTH),
    limit('maxLength', SETTINGS.SUBTITLE_VALIDATION_MAXSUBTITLELENGTH),
    limit('maxFileSize', SETTINGS.SUBTITLE_VALIDATION_MAXFILESIZEBYTES)
]

// Only the file size hint has a {size} to fill.
const maxFileSize = computed(() =>
    formatBytes(Number(read(SETTINGS.SUBTITLE_VALIDATION_MAXFILESIZEBYTES, '')))
)
</script>
