<template>
    <article class="bg-secondary border-field rounded-lg border p-4">
        <header class="flex flex-wrap items-start justify-between gap-2">
            <div class="min-w-0">
                <h2 class="text-primary-content truncate font-semibold">{{ title }}</h2>
                <p class="text-secondary-content/70 text-xs">
                    {{ formatRelativeTime(batch.createdAt) }}
                    <template v-if="batch.expiresAt">
                        · {{ translate('upload.keptUntil', { date: formatDate(batch.expiresAt) }) }}
                    </template>
                </p>
            </div>
            <label class="flex items-center gap-2 text-xs">
                {{ translate('upload.translateInto') }}
                <select
                    v-if="!batch.startedAt"
                    class="bg-primary border-field focus:ring-accent text-primary-content rounded-md border px-2 py-1 outline-hidden focus:ring-2"
                    :value="batch.targetLanguage"
                    :disabled="isBusy"
                    @change="changeLanguage">
                    <option
                        v-for="language in languageOptions"
                        :key="language.code"
                        :value="language.code">
                        {{ language.name }}
                    </option>
                </select>
                <span v-else class="font-semibold">{{ languageName }}</span>
            </label>
        </header>

        <p v-if="errorMessage" class="mt-2 text-sm text-red-500" role="alert">
            {{ errorMessage }}
        </p>

        <ul class="mt-3">
            <UploadFileRow
                v-for="file in batch.files"
                :key="file.id"
                :batch-id="batch.id"
                :file="file"
                :target-language="batch.targetLanguage"
                :languages="languages"
                @changed="$emit('changed')"
                @error="errorMessage = $event" />
        </ul>

        <footer class="border-field flex flex-wrap items-center gap-2 border-t pt-3">
            <button
                v-if="isProcessing"
                type="button"
                :class="buttonClass"
                :disabled="isBusy"
                @click="cancel">
                {{ translate('common.cancel') }}
            </button>
            <button
                v-else-if="pendingCount > 0"
                type="button"
                class="bg-accent text-accent-content cursor-pointer rounded-md px-4 py-1.5 text-sm font-semibold transition-opacity hover:opacity-90 disabled:opacity-50"
                :disabled="isBusy"
                @click="start(true)">
                {{ translate('upload.translateFiles', { count: pendingCount }) }}
            </button>
            <button
                v-else-if="batch.completedFileCount > 0"
                type="button"
                :class="buttonClass"
                :disabled="isBusy"
                @click="start(false)">
                {{ translate('upload.translateAgain') }}
            </button>
            <button
                type="button"
                :class="[buttonClass, 'ml-auto']"
                :disabled="isBusy"
                @click="remove">
                {{ translate('common.delete') }}
            </button>
        </footer>
    </article>
</template>

<script setup lang="ts">
import { computed, ref } from 'vue'
import services from '@/services'
import {
    UPLOAD_BATCH_FILE_KIND,
    UPLOAD_BATCH_FILE_STATUS,
    UPLOAD_BATCH_STATUS,
    type ILanguage,
    type IUploadBatch,
    type IUploadBatchFile
} from '@/ts'
import UploadFileRow from '@/components/features/upload/UploadFileRow.vue'
import { useI18n } from '@/plugins/i18n'
import { apiErrorMessage } from '@/utils/apiError'
import { formatDate, formatRelativeTime } from '@/utils/date'

const props = defineProps<{
    batch: IUploadBatch
    languages: ILanguage[]
}>()

const emit = defineEmits<{
    (e: 'changed'): void
}>()

const { translate } = useI18n()

const buttonClass =
    'border-field text-primary-content hover:bg-primary cursor-pointer rounded-md border px-3 py-1.5 text-sm transition-colors disabled:cursor-not-allowed disabled:opacity-50'

const isBusy = ref(false)
const errorMessage = ref('')

const isProcessing = computed(() => props.batch.status === UPLOAD_BATCH_STATUS.PROCESSING)

const title = computed(() => {
    const [first, ...others] = props.batch.files
    if (!first) return props.batch.name
    if (others.length === 0) return first.originalFileName
    return translate('upload.andMore', { name: first.originalFileName, count: others.length })
})

const languageOptions = computed(() => {
    const target = props.batch.targetLanguage
    if (props.languages.some((language) => language.code === target)) return props.languages
    return [{ code: target, name: target.toUpperCase() }, ...props.languages]
})

const languageName = computed(
    () =>
        languageOptions.value.find((language) => language.code === props.batch.targetLanguage)?.name
)

/** Mirrors what the server queues when asked for unfinished files only. */
const isPending = (file: IUploadBatchFile) => {
    if (file.excludeFromTranslation) return false
    if (file.status === UPLOAD_BATCH_FILE_STATUS.FAILED) {
        const hasTrack =
            file.fileKind !== UPLOAD_BATCH_FILE_KIND.MEDIA ||
            file.selectedEmbeddedStreamIndex !== null
        return hasTrack && Boolean(file.selectedSourceLanguage ?? file.detectedSourceLanguage)
    }
    return (
        file.status === UPLOAD_BATCH_FILE_STATUS.READY ||
        file.status === UPLOAD_BATCH_FILE_STATUS.CANCELLED
    )
}

const pendingCount = computed(() => props.batch.files.filter(isPending).length)

const run = async (action: () => Promise<unknown>) => {
    isBusy.value = true
    errorMessage.value = ''
    try {
        await action()
    } catch (error) {
        errorMessage.value = apiErrorMessage(error, translate('upload.actionFailed'))
    } finally {
        isBusy.value = false
    }
    emit('changed')
}

const changeLanguage = (event: Event) => {
    const targetLanguage = (event.target as HTMLSelectElement).value
    run(() =>
        services.uploadWorkspace.updateBatch(props.batch.id, {
            name: props.batch.name,
            targetLanguage,
            defaultRemuxEnabled: props.batch.defaultRemuxEnabled
        })
    )
}

const start = (onlyUnfinished: boolean) =>
    run(() => services.uploadWorkspace.startBatch(props.batch.id, onlyUnfinished))

const cancel = () => run(() => services.uploadWorkspace.cancelBatch(props.batch.id))

const remove = () => {
    if (window.confirm(translate('upload.deleteConfirm', { name: title.value }))) {
        run(() => services.uploadWorkspace.deleteBatch(props.batch.id))
    }
}
</script>
