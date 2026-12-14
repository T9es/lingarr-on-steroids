<template>
    <article class="bg-secondary border-field w-full rounded-lg border p-4 sm:w-[340px]">
        <header class="mb-3 flex items-start gap-3">
            <FoldersIcon class="mt-1 h-5 w-5 shrink-0" />
            <div class="min-w-0 flex-1">
                <h3 class="text-primary-content truncate font-semibold">
                    {{ source?.name || translate('folders.newFolder') }}
                </h3>
                <p class="text-secondary-content/70 text-xs">
                    {{ translate('folders.folder') }} · {{ kindLabel }}
                </p>
            </div>
        </header>

        <form v-if="isEditing" class="space-y-3" @submit.prevent="save">
            <label class="block text-sm">
                {{ translate('folders.name') }}
                <input v-model.trim="form.name" required :class="fieldClass" />
            </label>
            <label class="block text-sm">
                {{ translate('folders.contains') }}
                <select v-model="form.sourceType" :class="fieldClass">
                    <option value="MovieRoot">{{ translate('folders.kindMovies') }}</option>
                    <option value="ShowRoot">{{ translate('folders.kindShows') }}</option>
                </select>
            </label>
            <label class="block text-sm">
                {{ translate('folders.path') }}
                <span class="flex gap-2">
                    <input v-model.trim="form.rootPath" required :class="fieldClass" />
                    <button type="button" :class="buttonClass" @click="isBrowsing = true">
                        {{ translate('folders.browse') }}
                    </button>
                </span>
            </label>
            <label v-for="option in options" :key="option.key" class="flex gap-2 text-sm">
                <input v-model="form[option.key]" type="checkbox" class="accent-accent mt-1" />
                {{ translate(option.label) }}
            </label>
            <p v-if="errorMessage" class="text-sm text-red-500" role="alert">{{ errorMessage }}</p>
            <div class="flex gap-2">
                <button type="submit" :class="buttonClass" :disabled="isSaving">
                    {{ translate(isSaving ? 'common.saving' : 'common.saveChanges') }}
                </button>
                <button type="button" :class="buttonClass" @click="cancel">
                    {{ translate('common.cancel') }}
                </button>
            </div>
        </form>

        <template v-else-if="source">
            <p class="text-primary-content mb-2 flex items-center gap-2 text-sm" role="status">
                <span class="h-2 w-2 shrink-0 rounded-full" :class="status.dot"></span>
                <span class="min-w-0 break-words">{{ status.text }}</span>
            </p>
            <p
                class="bg-primary/70 text-primary-content truncate rounded-md px-3 py-2 font-mono text-xs"
                :title="source.rootPath">
                {{ source.rootPath }}
            </p>
            <p class="text-secondary-content/70 mt-2 text-xs">{{ lastScanText }}</p>
            <p class="text-secondary-content/70 text-xs">
                {{
                    translate(
                        source.includeInAutomation
                            ? 'folders.automationOn'
                            : 'folders.automationOff'
                    )
                }}
            </p>
            <footer class="mt-4 flex flex-wrap gap-2">
                <button type="button" :class="buttonClass" :disabled="isScanning" @click="scan">
                    {{ translate(isScanning ? 'folders.scanning' : 'folders.scanNow') }}
                </button>
                <button type="button" :class="buttonClass" @click="edit">
                    {{ translate('onboarding.instanceCard.edit') }}
                </button>
                <button type="button" :class="buttonClass" @click="remove">
                    {{ translate('common.delete') }}
                </button>
            </footer>
        </template>
    </article>

    <DirectoryModal :is-open="isBrowsing" @close="isBrowsing = false" @select="choosePath" />
</template>

<script setup lang="ts">
import { computed, onMounted, onUnmounted, reactive, ref } from 'vue'
import services from '@/services'
import { normalizeTranslationState, TRANSLATION_STATE, type ICustomSource } from '@/ts'
import FoldersIcon from '@/components/icons/FoldersIcon.vue'
import DirectoryModal from '@/components/features/settings/DirectoryModal.vue'
import { useI18n } from '@/plugins/i18n'
import { formatRelativeTime } from '@/utils/date'

const props = defineProps<{
    /** Omitted for a folder that has not been created yet. */
    source?: ICustomSource
}>()

const emit = defineEmits<{
    (e: 'changed'): void
    (e: 'cancel'): void
}>()

const { translate, locale } = useI18n()

const fieldClass =
    'bg-primary border-field focus:ring-accent text-primary-content mt-1 w-full rounded-md border px-3 py-1.5 text-sm outline-hidden focus:ring-2'
const buttonClass =
    'border-field text-primary-content hover:bg-primary shrink-0 cursor-pointer rounded-md border px-3 py-1 text-sm transition-colors disabled:cursor-not-allowed disabled:opacity-50'

const options = [
    { key: 'recursive', label: 'folders.recursive' },
    { key: 'includeInAutomation', label: 'folders.includeInAutomation' },
    { key: 'enabled', label: 'folders.enabled' }
] as const

const formFrom = (source?: ICustomSource) => ({
    name: source?.name ?? '',
    sourceType: source?.sourceType ?? ('MovieRoot' as ICustomSource['sourceType']),
    rootPath: source?.rootPath ?? '',
    recursive: source?.recursive ?? true,
    enabled: source?.enabled ?? true,
    includeInAutomation: source?.includeInAutomation ?? true
})

const form = reactive(formFrom(props.source))
const isEditing = ref(!props.source)
const isSaving = ref(false)
const isScanning = ref(false)
const isBrowsing = ref(false)
const errorMessage = ref('')
let pollTimer: ReturnType<typeof setTimeout> | undefined

const kindLabel = computed(() =>
    translate(
        (props.source?.sourceType ?? form.sourceType) === 'MovieRoot'
            ? 'folders.kindMovies'
            : 'folders.kindShows'
    )
)

const countInState = (state: number) =>
    props.source?.items?.filter(
        (item) => normalizeTranslationState(item.translationState) === state
    ).length ?? 0

const status = computed(() => {
    if (isScanning.value) {
        return { dot: 'bg-secondary-content/50 animate-pulse', text: translate('folders.scanning') }
    }
    if (props.source?.lastScanError) {
        return { dot: 'bg-red-500', text: props.source.lastScanError }
    }
    if (!props.source?.lastScannedAt) {
        return { dot: 'bg-secondary-content/50', text: translate('folders.notScanned') }
    }

    const failed = countInState(TRANSLATION_STATE.FAILED)
    const parts = [
        translate('folders.videoCount', { count: props.source.items?.length ?? 0 }),
        translate('folders.translatedCount', { count: countInState(TRANSLATION_STATE.COMPLETE) })
    ]
    if (failed > 0) parts.push(translate('folders.failedCount', { count: failed }))
    return { dot: failed > 0 ? 'bg-amber-500' : 'bg-green-500', text: parts.join(' · ') }
})

const lastScanText = computed(() =>
    props.source?.lastScannedAt
        ? translate('folders.lastScan', {
              time: formatRelativeTime(props.source.lastScannedAt, locale.value)
          })
        : ''
)

// The server scans in the background; follow it until the scan time moves.
const followScan = (id: number, previous: string | null | undefined, attempts = 0) => {
    isScanning.value = true
    pollTimer = setTimeout(async () => {
        const current = (await services.customSources.getSources()).find((item) => item.id === id)
        if (current && current.lastScannedAt === previous && attempts < 150) {
            followScan(id, previous, attempts + 1)
            return
        }
        isScanning.value = false
        emit('changed')
    }, 2000)
}

const scan = async () => {
    if (!props.source) return
    await services.customSources.rescan(props.source.id)
    followScan(props.source.id, props.source.lastScannedAt)
}

const save = async () => {
    isSaving.value = true
    errorMessage.value = ''
    try {
        const saved = props.source
            ? await services.customSources.updateSource<ICustomSource>(props.source.id, form)
            : await services.customSources.createSource<ICustomSource>(form)
        isEditing.value = false
        if (props.source) {
            followScan(saved.id, props.source.lastScannedAt)
        }
        // A new folder is replaced by the card for the saved source, which follows the scan.
        emit('changed')
    } catch (error) {
        const reason = (error as { data?: unknown })?.data
        errorMessage.value = typeof reason === 'string' ? reason : translate('folders.saveFailed')
    } finally {
        isSaving.value = false
    }
}

const edit = () => {
    Object.assign(form, formFrom(props.source))
    errorMessage.value = ''
    isEditing.value = true
}

const cancel = () => {
    isEditing.value = false
    emit('cancel')
}

const remove = async () => {
    if (!props.source) return
    if (!window.confirm(translate('folders.deleteConfirm', { name: props.source.name }))) return
    await services.customSources.deleteSource(props.source.id)
    emit('changed')
}

const choosePath = (path: string) => {
    form.rootPath = path
    isBrowsing.value = false
}

onMounted(() => {
    // A source that was saved moments ago has not been scanned yet.
    if (props.source && !props.source.lastScannedAt) {
        followScan(props.source.id, props.source.lastScannedAt)
    }
})

onUnmounted(() => clearTimeout(pollTimer))
</script>
