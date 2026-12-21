<template>
    <li class="border-field border-t py-3">
        <div class="flex flex-wrap items-center gap-2">
            <p class="text-primary-content min-w-0 flex-1 truncate text-sm font-medium">
                <span :title="file.originalFileName">{{ file.originalFileName }}</span>
                <span class="text-secondary-content/70 ml-2 text-xs font-normal">
                    {{ formatBytes(file.fileSizeBytes) }}
                </span>
            </p>
            <BadgeComponent :variant="status.variant">{{ translate(status.label) }}</BadgeComponent>
        </div>

        <p
            v-if="problem"
            class="mt-1 text-xs"
            :class="file.status === STATUS.FAILED ? 'text-danger' : 'text-warning'">
            {{ translate(problem) }}
        </p>
        <p v-if="detail" class="text-secondary-content/70 mt-1 text-xs break-words">
            {{ detail }}
        </p>

        <div
            v-if="isEditable && (file.status !== STATUS.COMPLETED || isOptionsOpen)"
            class="mt-2 flex flex-wrap items-center gap-x-4 gap-y-2 text-xs">
            <label v-if="isMedia && isUsable" class="flex items-center gap-2">
                {{ translate('upload.subtitleTrack') }}
                <select
                    :class="selectClass"
                    :disabled="isSaving"
                    :value="file.selectedEmbeddedStreamIndex ?? ''"
                    @change="selectStream">
                    <option value="">{{ translate('upload.noTrack') }}</option>
                    <option
                        v-for="stream in textStreams"
                        :key="stream.id"
                        :value="stream.streamIndex">
                        #{{ stream.streamIndex }} {{ stream.language?.toUpperCase() ?? '?' }}
                        {{ stream.title || stream.codecName }}
                    </option>
                </select>
            </label>
            <label v-if="isUsable" class="flex items-center gap-2">
                {{ translate('upload.fileLanguage') }}
                <select
                    :class="selectClass"
                    :disabled="isSaving"
                    :value="file.selectedSourceLanguage ?? ''"
                    @change="selectLanguage">
                    <option value="">{{ translate('upload.notDetected') }}</option>
                    <option
                        v-for="language in sourceOptions"
                        :key="language.code"
                        :value="language.code">
                        {{ language.name }}
                    </option>
                </select>
            </label>
            <label v-if="isMedia && isUsable" class="flex cursor-pointer items-center gap-2">
                <input
                    type="checkbox"
                    :disabled="isSaving"
                    :checked="file.embedTranslatedSubtitle"
                    @change="save({ embedTranslatedSubtitle: !file.embedTranslatedSubtitle })" />
                {{ translate('upload.embed') }}
            </label>
            <label class="flex cursor-pointer items-center gap-2">
                <input
                    type="checkbox"
                    :disabled="isSaving"
                    :checked="file.excludeFromTranslation"
                    @change="save({ excludeFromTranslation: !file.excludeFromTranslation })" />
                {{ translate('upload.skip') }}
            </label>
            <button
                v-if="problem"
                type="button"
                class="cursor-pointer underline"
                :disabled="isSaving"
                @click="reprobe">
                {{ translate('upload.checkAgain') }}
            </button>
        </div>

        <div class="mt-2 flex flex-wrap items-center gap-2 text-xs">
            <span
                v-for="artifact in outputs"
                :key="artifact.id"
                class="border-field inline-flex max-w-full items-center rounded-md border">
                <button
                    type="button"
                    class="hover:bg-primary cursor-pointer truncate px-3 py-1"
                    :title="translate('upload.download')"
                    @click="download(artifact)">
                    ↓
                    <template v-if="isOriginal(artifact)">
                        {{ translate('upload.original') }} ·
                    </template>
                    {{ artifact.fileName }}
                </button>
                <button
                    type="button"
                    class="border-field hover:bg-primary cursor-pointer border-l px-2 py-1"
                    :aria-label="translate('common.delete') + ' ' + artifact.fileName"
                    @click="remove(artifact)">
                    ✕
                </button>
            </span>
            <button
                v-if="file.status === STATUS.COMPLETED"
                type="button"
                class="cursor-pointer underline"
                :aria-expanded="isOptionsOpen"
                @click="isOptionsOpen = !isOptionsOpen">
                {{ translate('upload.options') }}
            </button>
        </div>
    </li>
</template>

<script setup lang="ts">
import { computed, ref } from 'vue'
import services from '@/services'
import {
    UPLOAD_ARTIFACT_KIND,
    UPLOAD_BATCH_FILE_KIND,
    UPLOAD_BATCH_FILE_STATUS as STATUS,
    type ILanguage,
    type IUpdateUploadBatchFileRequest,
    type IUploadArtifact,
    type IUploadBatchFile,
    type UploadBatchFileStatus
} from '@/ts'
import BadgeComponent from '@/components/common/BadgeComponent.vue'
import { useI18n } from '@/plugins/i18n'
import { apiErrorMessage } from '@/utils/apiError'
import { formatBytes } from '@/utils/bytes'

const props = defineProps<{
    batchId: number
    file: IUploadBatchFile
    targetLanguage: string
    languages: ILanguage[]
}>()

const emit = defineEmits<{
    (e: 'changed'): void
    (e: 'error', message: string): void
}>()

const { translate } = useI18n()

const selectClass =
    'bg-primary border-field focus:ring-accent text-primary-content max-w-56 rounded-md border px-2 py-1 outline-hidden focus:ring-2 disabled:opacity-50'

const STATUSES: Record<
    UploadBatchFileStatus,
    { label: string; variant: 'default' | 'success' | 'warning' | 'error' | 'info' }
> = {
    Uploaded: { label: 'upload.status.uploaded', variant: 'default' },
    NeedsConfiguration: { label: 'upload.status.needsChoice', variant: 'warning' },
    Ready: { label: 'upload.status.ready', variant: 'success' },
    Queued: { label: 'upload.status.queued', variant: 'info' },
    Processing: { label: 'upload.status.translating', variant: 'info' },
    Completed: { label: 'upload.status.done', variant: 'success' },
    Failed: { label: 'upload.status.failed', variant: 'error' },
    Cancelled: { label: 'upload.status.cancelled', variant: 'warning' }
}

const isSaving = ref(false)
const isOptionsOpen = ref(false)

const isMedia = computed(() => props.file.fileKind === UPLOAD_BATCH_FILE_KIND.MEDIA)
const isEditable = computed(
    () => props.file.status !== STATUS.QUEUED && props.file.status !== STATUS.PROCESSING
)
const textStreams = computed(() =>
    props.file.subtitleStreams.filter((stream) => stream.isTextBased)
)

const status = computed(() =>
    props.file.excludeFromTranslation
        ? { label: 'upload.status.skipped', variant: 'default' as const }
        : STATUSES[props.file.status]
)

/** Why the file cannot be translated as it is, as a translation key. */
const problem = computed((): string => {
    const file = props.file
    if (file.status === STATUS.COMPLETED && file.lastError) return 'upload.problem.embedFailed'
    if (file.excludeFromTranslation || file.status === STATUS.COMPLETED || !isEditable.value) {
        return ''
    }
    if (isMedia.value && textStreams.value.length === 0) return 'upload.problem.noTextTracks'
    if (file.selectedSourceLanguage === props.targetLanguage) return 'upload.problem.sameLanguage'
    if (isMedia.value && file.selectedEmbeddedStreamIndex === null) {
        return 'upload.problem.chooseTrack'
    }
    if (!file.selectedSourceLanguage && !file.detectedSourceLanguage) {
        return 'upload.problem.chooseLanguage'
    }
    return file.status === STATUS.FAILED ? 'upload.problem.failed' : ''
})

/** The server's own explanation, shown under a failure. */
const detail = computed(() =>
    props.file.status === STATUS.FAILED ? (props.file.lastError ?? props.file.probeError) : null
)

/** A video without a text track offers nothing to configure. */
const isUsable = computed(() => !isMedia.value || textStreams.value.length > 0)

const sourceOptions = computed(() => {
    const selected = props.file.selectedSourceLanguage
    if (!selected || props.languages.some((language) => language.code === selected)) {
        return props.languages
    }
    return [{ code: selected, name: selected.toUpperCase() }, ...props.languages]
})

const isOriginal = (artifact: IUploadArtifact) =>
    artifact.kind === UPLOAD_ARTIFACT_KIND.ORIGINAL_UPLOAD

/** Results are always listed; the uploaded file itself only with the options open. */
const outputs = computed(() =>
    props.file.artifacts.filter(
        (artifact) => artifact.isDownloadable && (isOptionsOpen.value || !isOriginal(artifact))
    )
)

const run = async (action: () => Promise<unknown>) => {
    isSaving.value = true
    try {
        await action()
    } catch (error) {
        emit('error', apiErrorMessage(error, translate('upload.actionFailed')))
    } finally {
        isSaving.value = false
    }
    emit('changed')
}

const save = (changes: Partial<IUpdateUploadBatchFileRequest>) =>
    run(() =>
        services.uploadWorkspace.updateFile(props.batchId, props.file.id, {
            selectedSourceLanguage: props.file.selectedSourceLanguage,
            excludeFromTranslation: props.file.excludeFromTranslation,
            embedTranslatedSubtitle: props.file.embedTranslatedSubtitle,
            selectedEmbeddedStreamIndex: props.file.selectedEmbeddedStreamIndex,
            ...changes
        })
    )

const selectStream = (event: Event) => {
    const value = (event.target as HTMLSelectElement).value
    save({
        selectedEmbeddedStreamIndex: value === '' ? null : Number(value),
        // Lets the server take the language of the newly chosen track.
        selectedSourceLanguage: null
    })
}

const selectLanguage = (event: Event) =>
    save({ selectedSourceLanguage: (event.target as HTMLSelectElement).value || null })

const reprobe = () => run(() => services.uploadWorkspace.reprobeFile(props.batchId, props.file.id))

const download = (artifact: IUploadArtifact) =>
    run(async () => {
        const blob = await services.uploadWorkspace.downloadArtifact(artifact.id)
        const url = URL.createObjectURL(blob)
        const anchor = document.createElement('a')
        anchor.href = url
        anchor.download = artifact.fileName
        anchor.click()
        URL.revokeObjectURL(url)
    })

const remove = (artifact: IUploadArtifact) => {
    if (window.confirm(translate('upload.deleteOutputConfirm', { name: artifact.fileName }))) {
        run(() => services.uploadWorkspace.deleteArtifact(artifact.id))
    }
}
</script>
