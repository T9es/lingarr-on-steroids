<template>
    <Teleport to="body">
        <div
            class="fixed inset-0 z-40 flex justify-end bg-black/50"
            @click.self="closeUnlessRunning">
            <aside
                ref="panel"
                role="dialog"
                aria-modal="true"
                aria-labelledby="try-it-title"
                tabindex="-1"
                class="bg-primary border-secondary flex h-full w-full max-w-3xl flex-col border-l outline-hidden"
                @keydown.esc="closeUnlessRunning">
                <header
                    class="border-secondary flex items-start justify-between gap-4 border-b p-4">
                    <div>
                        <h2 id="try-it-title" class="text-primary-content text-lg font-semibold">
                            {{ translate('tryIt.title') }}
                        </h2>
                        <p class="text-secondary-content text-sm">
                            {{ translate('tryIt.description') }}
                        </p>
                    </div>
                    <button type="button" :class="buttonClass" @click="emit('close')">
                        {{ translate('common.close') }}
                    </button>
                </header>

                <div class="min-h-0 flex-1 space-y-5 overflow-y-auto p-4">
                    <TryItSubtitle
                        v-model:source="source"
                        v-model:choice="choice"
                        :preferred="sourceCodes" />

                    <template v-if="source">
                        <div class="grid gap-3 sm:grid-cols-2">
                            <label class="text-secondary-content text-xs">
                                {{ translate('tryIt.from') }}
                                <select v-model="sourceLanguage" :class="inputClass">
                                    <option
                                        v-for="language in languages"
                                        :key="language.code"
                                        :value="language.code">
                                        {{ language.name }}
                                    </option>
                                </select>
                            </label>
                            <label class="text-secondary-content text-xs">
                                {{ translate('tryIt.to') }}
                                <select v-model="targetLanguage" :class="inputClass">
                                    <option
                                        v-for="language in languages"
                                        :key="language.code"
                                        :value="language.code">
                                        {{ language.name }}
                                    </option>
                                </select>
                            </label>
                        </div>

                        <fieldset class="flex flex-wrap items-center gap-x-5 gap-y-2 text-sm">
                            <legend class="text-secondary-content mb-1 text-xs">
                                {{ translate('tryIt.lines') }}
                            </legend>
                            <label class="text-primary-content flex items-center gap-2">
                                <input v-model="lineMode" type="radio" value="first" />
                                {{ translate('tryIt.firstLines') }}
                                <input
                                    v-model.number="lineCount"
                                    type="number"
                                    min="1"
                                    class="bg-primary border-field w-20 rounded-md border px-2 py-1"
                                    :aria-label="translate('tryIt.lines')"
                                    @focus="lineMode = 'first'" />
                            </label>
                            <label class="text-primary-content flex items-center gap-2">
                                <input v-model="lineMode" type="radio" value="all" />
                                {{ translate('tryIt.allLines') }}
                            </label>
                            <span v-if="canChooseLines" class="flex items-center gap-2">
                                <button type="button" :class="buttonClass" @click="picking = true">
                                    {{ translate('tryIt.chooseLines') }}
                                </button>
                                <span v-if="lineMode === 'chosen'" class="text-primary-content">
                                    {{ translate('tryIt.chosen', { count: positions.length }) }}
                                </span>
                            </span>
                        </fieldset>

                        <button v-if="running" type="button" :class="buttonClass" @click="stopRun">
                            {{ translate('tryIt.stop') }}
                        </button>
                        <button
                            v-else
                            type="button"
                            class="bg-accent text-accent-content cursor-pointer rounded-md px-5 py-2 text-sm font-medium hover:brightness-110 disabled:cursor-not-allowed disabled:opacity-60"
                            :disabled="!sourceLanguage || !targetLanguage"
                            @click="start">
                            {{ translate('tryIt.translate') }}
                        </button>
                    </template>

                    <TryItResult :running="running" :logs="logs" :result="result" :error="error" />

                    <details
                        class="border-secondary/40 border-t pt-3"
                        @toggle="showHistory = ($event.target as HTMLDetailsElement).open">
                        <summary
                            class="text-primary-content cursor-pointer text-sm font-semibold select-none">
                            {{ translate('tryIt.history') }}
                        </summary>
                        <TestHistoryList
                            v-if="showHistory"
                            ref="historyList"
                            class="mt-3"
                            @select="show" />
                    </details>
                </div>
            </aside>
        </div>
    </Teleport>

    <VisualLinePickerModal
        v-if="picking && choice"
        :subtitle-path="choice.path ?? ''"
        :selected-positions="positions"
        :media-id="source?.mediaId"
        :media-type="source?.mediaType"
        :stream-index="choice.streamIndex"
        :language="choice.language"
        @select="choosePositions"
        @close="picking = false" />
</template>

<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, useTemplateRef, watch } from 'vue'
import { useRoute } from 'vue-router'
import { useI18n } from '@/plugins/i18n'
import { useSettingStore } from '@/store/setting'
import { useTranslateStore } from '@/store/translate'
import { useTestRun } from '@/composables/useTestRun'
import { type ILanguage, SETTINGS } from '@/ts'
import TestHistoryList from './TestHistoryList.vue'
import VisualLinePickerModal from './VisualLinePickerModal.vue'
import TryItSubtitle from './TryItSubtitle.vue'
import TryItResult from './TryItResult.vue'
import { fileChoice, fileNameOf, type SubtitleChoice, type TrySource } from './trySource'

const emit = defineEmits<{ close: [] }>()

const buttonClass =
    'border-field text-primary-content hover:bg-accent/20 cursor-pointer rounded-md border px-3 py-1.5 text-sm'
const inputClass =
    'bg-primary border-field text-primary-content mt-1 w-full rounded-md border px-2 py-2 text-sm'

const { translate } = useI18n()
const route = useRoute()
const settingStore = useSettingStore()
const translateStore = useTranslateStore()

const panel = useTemplateRef<HTMLElement>('panel')
const historyList = useTemplateRef<InstanceType<typeof TestHistoryList>>('historyList')
const {
    running,
    logs,
    result,
    error,
    start: startRun,
    stop: stopRun,
    show
} = useTestRun(() => historyList.value?.loadHistory())

const source = ref<TrySource | null>(null)
const choice = ref<SubtitleChoice | null>(null)
const sourceLanguage = ref('')
const targetLanguage = ref('')
const lineMode = ref<'first' | 'all' | 'chosen'>('first')
const lineCount = ref(20)
const positions = ref<number[]>([])
const picking = ref(false)
const showHistory = ref(false)

const configuredLanguages = (
    key: typeof SETTINGS.SOURCE_LANGUAGES | typeof SETTINGS.TARGET_LANGUAGES
) => (settingStore.getSetting(key) as ILanguage[] | undefined) ?? []

// The configured languages are offered even while the service cannot list its own.
const languages = computed(() => {
    const all = [
        ...translateStore.getLanguages,
        ...configuredLanguages(SETTINGS.SOURCE_LANGUAGES),
        ...configuredLanguages(SETTINGS.TARGET_LANGUAGES)
    ]
    const byCode = new Map(all.map((language) => [language.code, language]))
    return [...byCode.values()].sort((a, b) => a.name.localeCompare(b.name))
})

const sourceCodes = computed(() =>
    configuredLanguages(SETTINGS.SOURCE_LANGUAGES).map((language) => language.code)
)

// Lines can only be shown beforehand for a file or a known track.
const canChooseLines = computed(
    () => !!choice.value && (!!choice.value.path || choice.value.streamIndex !== undefined)
)

watch(choice, (picked) => {
    positions.value = []
    if (lineMode.value === 'chosen') lineMode.value = 'first'
    const code = picked?.language
    if (code && languages.value.some((language) => language.code === code)) {
        sourceLanguage.value = code
    }
})

/** A stray click or key press must not end a run. The Close button still does. */
const closeUnlessRunning = () => {
    if (!running.value) emit('close')
}

const choosePositions = (selected: number[]) => {
    positions.value = selected
    lineMode.value = selected.length ? 'chosen' : 'first'
    picking.value = false
}

const start = () =>
    startRun({
        subtitlePath: choice.value?.path ?? null,
        sourceLanguage: sourceLanguage.value,
        targetLanguage: targetLanguage.value,
        maxLines: lineMode.value === 'first' ? lineCount.value || 20 : undefined,
        mediaId: source.value?.mediaId,
        mediaType: source.value?.mediaType,
        embeddedStreamIndex: choice.value?.streamIndex,
        selectedLinePositions: lineMode.value === 'chosen' ? positions.value : undefined
    })

/** "Test" on a translation passes that request along. */
const applyRoute = () => {
    const query = route.query as Record<string, string | undefined>
    const { subtitlePath, mediaId, mediaType, title } = query
    if (subtitlePath || (mediaId && mediaType)) {
        const choices = subtitlePath ? [fileChoice({ path: subtitlePath })] : []
        source.value = {
            label: title || fileNameOf(subtitlePath ?? ''),
            mediaId: mediaId ? Number(mediaId) : undefined,
            mediaType: mediaType as TrySource['mediaType'],
            choices
        }
        choice.value = choices[0] ?? null
    }
    sourceLanguage.value =
        query.sourceLanguage || configuredLanguages(SETTINGS.SOURCE_LANGUAGES)[0]?.code || ''
    targetLanguage.value =
        query.targetLanguage || configuredLanguages(SETTINGS.TARGET_LANGUAGES)[0]?.code || ''
}

onMounted(() => {
    translateStore.setLanguages()
    applyRoute()
    panel.value?.focus()
})

onBeforeUnmount(() => {
    if (running.value) stopRun()
})
</script>
