<template>
    <ModalComponent :is-open="true" @close="$emit('close')">
        <template #header>{{ translate('subtitleSelector.title') }}</template>

        <p class="text-primary-content mb-3 font-medium">{{ finding.title }}</p>
        <p v-if="isLoading" class="text-secondary-content text-sm">
            {{ translate('common.loading') }}
        </p>
        <p v-else-if="error" role="alert" class="text-sm text-red-500">{{ error }}</p>
        <p v-else-if="tracks.length === 0" class="text-secondary-content text-sm">
            {{ translate('subtitleSelector.none') }}
        </p>
        <ul v-else class="space-y-2">
            <li v-for="track in tracks" :key="track.streamIndex">
                <label
                    class="flex cursor-pointer items-start gap-3 rounded-md border p-3"
                    :class="[
                        selected === track.streamIndex
                            ? 'border-accent bg-accent/10'
                            : 'border-field',
                        isUsable(track) ? '' : 'cursor-not-allowed opacity-60'
                    ]">
                    <input
                        v-model="selected"
                        type="radio"
                        class="accent-accent mt-1"
                        :value="track.streamIndex"
                        :disabled="!isUsable(track)" />
                    <span class="text-primary-content text-sm">
                        <span class="font-medium">
                            {{ languageName(track.language ?? null) }}
                        </span>
                        <span class="text-secondary-content">
                            {{ describe(track) }}
                        </span>
                        <span v-if="warning(track)" class="block text-xs text-yellow-500">
                            {{ warning(track) }}
                        </span>
                    </span>
                </label>
            </li>
        </ul>

        <template #footer>
            <button
                type="button"
                class="border-field text-primary-content hover:bg-accent/20 cursor-pointer rounded-md border px-4 py-1.5 text-sm"
                @click="$emit('close')">
                {{ translate('common.cancel') }}
            </button>
            <button
                type="button"
                class="bg-accent text-accent-content cursor-pointer rounded-md px-4 py-1.5 text-sm font-medium disabled:cursor-not-allowed disabled:opacity-60"
                :disabled="selected === null || isQueuing"
                @click="queue">
                {{ translate('subtitleSelector.use') }}
            </button>
        </template>
    </ModalComponent>
</template>

<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import axios from 'axios'
import { useI18n } from '@/plugins/i18n'
import { ILibraryCheckFinding } from '@/ts'
import { apiErrorMessage } from '@/utils/apiError'
import { languageNames } from '@/utils/languageName'
import ModalComponent from '@/components/common/ModalComponent.vue'

interface Track {
    streamIndex: number
    // The server leaves empty values out of its reply.
    language?: string
    title?: string
    codecName: string
    isTextBased: boolean
    isForced: boolean
    isSparse?: boolean
    isOcrUsable: boolean
    entryCount?: number
}

const props = defineProps<{
    finding: ILibraryCheckFinding
}>()

const emit = defineEmits<{
    (e: 'close'): void
    (e: 'queued', count: number): void
}>()

const { translate, locale } = useI18n()
const languageName = computed(() => languageNames(locale.value))
const tracks = ref<Track[]>([])
const selected = ref<number | null>(null)
const isLoading = ref(true)
const isQueuing = ref(false)
const error = ref('')

const isUsable = (track: Track) => track.isTextBased || track.isOcrUsable

const describe = (track: Track) =>
    [
        track.title,
        track.codecName,
        track.entryCount === undefined
            ? null
            : translate('subtitleSelector.lines', { count: track.entryCount })
    ]
        .filter(Boolean)
        .map((part) => ` · ${part}`)
        .join('')

const warning = (track: Track) => {
    if (!isUsable(track)) return translate('subtitleSelector.needsOcr')
    if (track.isForced) return translate('subtitleSelector.forced')
    if (track.isSparse) return translate('subtitleSelector.sparse')
    return ''
}

onMounted(async () => {
    const type = props.finding.mediaType.toLowerCase()
    try {
        const response = await axios.get(`/api/subtitle/available/${type}/${props.finding.mediaId}`)
        tracks.value = response.data
    } catch (failure) {
        error.value = apiErrorMessage(failure, translate('libraryCheck.failed'))
    } finally {
        isLoading.value = false
    }
})

const queue = async () => {
    const track = tracks.value.find((candidate) => candidate.streamIndex === selected.value)
    if (!track) return

    isQueuing.value = true
    error.value = ''
    try {
        const response = await axios.post('/api/translate/queue-with-subtitle', {
            mediaId: props.finding.mediaId,
            mediaType: props.finding.mediaType,
            streamIndex: track.streamIndex,
            sourceLanguage: track.language ?? props.finding.sourceLanguage ?? 'und',
            targetLanguage: props.finding.targetLanguage || null
        })
        emit('queued', response.data.translationsQueued)
    } catch (failure) {
        error.value = apiErrorMessage(failure, translate('libraryCheck.failed'))
    } finally {
        isQueuing.value = false
    }
}
</script>
