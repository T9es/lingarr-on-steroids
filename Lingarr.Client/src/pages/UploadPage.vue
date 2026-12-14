<template>
    <PageLayout>
        <div
            class="w-full space-y-4 p-4"
            @dragenter.prevent="isDragging = true"
            @dragover.prevent="isDragging = true"
            @dragleave.prevent="handleDragLeave"
            @drop.prevent="handleDrop">
            <div class="flex items-center justify-between gap-2">
                <h1 class="text-primary-content text-xl font-semibold">
                    {{ translate('navigation.upload') }}
                </h1>
                <button
                    type="button"
                    class="border-field hover:bg-secondary flex cursor-pointer items-center gap-2 rounded-md border px-3 py-1.5 text-sm transition-colors"
                    :aria-expanded="isSettingsOpen"
                    @click="isSettingsOpen = !isSettingsOpen">
                    <SettingIcon class="h-4 w-4" />
                    {{ translate('upload.settings') }}
                </button>
            </div>

            <UploadSettingsPanel v-if="isSettingsOpen" />

            <section
                class="flex flex-col items-center gap-3 rounded-lg border-2 border-dashed px-4 py-10 text-center transition-colors"
                :class="isDragging ? 'border-accent bg-secondary' : 'border-field'">
                <UploadIcon class="text-secondary-content h-8 w-8" />
                <p class="text-primary-content font-semibold">
                    {{ translate('upload.dropTitle') }}
                </p>

                <div class="flex flex-wrap items-center justify-center gap-x-4 gap-y-2 text-sm">
                    <label class="flex items-center gap-2">
                        {{ translate('upload.translateInto') }}
                        <select
                            v-model="targetLanguage"
                            class="bg-primary border-field focus:ring-accent text-primary-content rounded-md border px-2 py-1 outline-hidden focus:ring-2">
                            <option value="" disabled>
                                {{ translate('upload.chooseLanguage') }}
                            </option>
                            <option
                                v-for="language in languages"
                                :key="language.code"
                                :value="language.code">
                                {{ language.name }}
                            </option>
                        </select>
                    </label>
                    <label class="flex cursor-pointer items-center gap-2">
                        <input v-model="embedInVideos" type="checkbox" />
                        {{ translate('upload.embed') }}
                    </label>
                </div>

                <button
                    type="button"
                    class="bg-accent text-accent-content cursor-pointer rounded-md px-4 py-2 text-sm font-semibold transition-opacity hover:opacity-90 disabled:cursor-not-allowed disabled:opacity-50"
                    :disabled="uploader.isUploading.value || !targetLanguage"
                    @click="fileInput?.click()">
                    {{ translate('upload.chooseFiles') }}
                </button>
                <p class="text-secondary-content/70 text-xs">
                    SRT · ASS · SSA · VTT · MKV · MP4 · AVI · M4V · WEBM · MOV · WMV
                </p>
                <input ref="fileInput" class="hidden" type="file" multiple @change="handlePicker" />
            </section>

            <p v-if="errorMessage" class="text-sm text-red-500" role="alert">{{ errorMessage }}</p>

            <section v-if="uploader.queue.value.length > 0" class="space-y-2" aria-live="polite">
                <p v-if="uploader.isUploading.value" class="text-sm">
                    {{ uploader.percent.value }}% ·
                    {{ formatBytes(uploader.bytesPerSecond.value) }}/s
                </p>
                <div
                    v-for="item in uploader.queue.value"
                    :key="item.id"
                    class="bg-secondary border-field rounded-md border px-3 py-2 text-sm">
                    <p class="truncate">{{ item.name }}</p>
                    <p v-if="item.error" class="mt-1 text-xs text-red-500">{{ item.error }}</p>
                    <div v-else class="bg-primary mt-2 h-1.5 rounded">
                        <div
                            class="bg-accent h-1.5 rounded transition-all"
                            :style="{
                                width: `${item.totalBytes ? (item.loadedBytes / item.totalBytes) * 100 : 0}%`
                            }"></div>
                    </div>
                </div>
            </section>

            <UploadBatchCard
                v-for="batch in batches"
                :key="batch.id"
                :batch="batch"
                :languages="languages"
                @changed="load" />
        </div>
    </PageLayout>
</template>

<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref, watch } from 'vue'
import services from '@/services'
import {
    SETTINGS,
    UPLOAD_BATCH_FILE_STATUS,
    UPLOAD_BATCH_STATUS,
    type ILanguage,
    type IUploadBatch
} from '@/ts'
import PageLayout from '@/components/layout/PageLayout.vue'
import SettingIcon from '@/components/icons/SettingIcon.vue'
import UploadIcon from '@/components/icons/UploadIcon.vue'
import UploadBatchCard from '@/components/features/upload/UploadBatchCard.vue'
import UploadSettingsPanel from '@/components/features/upload/UploadSettingsPanel.vue'
import useChunkedUpload from '@/composables/useChunkedUpload'
import { useI18n } from '@/plugins/i18n'
import { useSettingStore } from '@/store/setting'
import { apiErrorMessage } from '@/utils/apiError'
import { formatBytes } from '@/utils/bytes'

const { translate } = useI18n()
const settingStore = useSettingStore()
const uploader = useChunkedUpload()

const batches = ref<IUploadBatch[]>([])
const allLanguages = ref<ILanguage[]>([])
const targetLanguage = ref('')
const embedInVideos = ref(true)
const errorMessage = ref('')
const isDragging = ref(false)
const isSettingsOpen = ref(false)
const fileInput = ref<HTMLInputElement | null>(null)
let refreshTimer: ReturnType<typeof setTimeout> | undefined
let isUnmounted = false

const configuredTargets = computed(
    () => (settingStore.getSetting(SETTINGS.TARGET_LANGUAGES) as ILanguage[] | undefined) ?? []
)
// Without a language list from the provider, the configured targets are still a usable choice.
const languages = computed(() =>
    allLanguages.value.length > 0 ? allLanguages.value : configuredTargets.value
)

watch(
    configuredTargets,
    (targets) => {
        targetLanguage.value ||= targets[0]?.code ?? ''
    },
    { immediate: true }
)

const isWorking = (batch: IUploadBatch) =>
    batch.status === UPLOAD_BATCH_STATUS.PROCESSING ||
    batch.files.some(
        (file) =>
            file.status === UPLOAD_BATCH_FILE_STATUS.QUEUED ||
            file.status === UPLOAD_BATCH_FILE_STATUS.PROCESSING
    )

const load = async () => {
    clearTimeout(refreshTimer)
    try {
        batches.value = await services.uploadWorkspace.listBatches()
    } catch (error) {
        errorMessage.value = apiErrorMessage(error, translate('upload.actionFailed'))
    }
    if (!isUnmounted && batches.value.some(isWorking)) {
        refreshTimer = setTimeout(load, 3000)
    }
}

/** Each drop becomes its own batch, so that a running one never blocks new files. */
const addFiles = async (files: File[]) => {
    if (files.length === 0 || uploader.isUploading.value) return
    if (!targetLanguage.value) {
        errorMessage.value = translate('upload.chooseLanguage')
        return
    }
    errorMessage.value = ''

    try {
        const batch = await services.uploadWorkspace.createBatch({
            name: null,
            targetLanguage: targetLanguage.value,
            defaultRemuxEnabled: embedInVideos.value
        })
        await uploader.upload(files, batch.id)
        if (uploader.queue.value.length === files.length) {
            // Nothing arrived, so there is nothing to keep the batch for.
            await services.uploadWorkspace.deleteBatch(batch.id)
        }
    } catch (error) {
        errorMessage.value = apiErrorMessage(error, translate('upload.uploadFailed'))
    }
    await load()
}

const handleDragLeave = (event: DragEvent) => {
    const container = event.currentTarget as HTMLElement
    if (!container.contains(event.relatedTarget as Node | null)) {
        isDragging.value = false
    }
}

const handleDrop = (event: DragEvent) => {
    isDragging.value = false
    addFiles([...(event.dataTransfer?.files ?? [])])
}

const handlePicker = (event: Event) => {
    const input = event.target as HTMLInputElement
    const files = [...(input.files ?? [])]
    input.value = ''
    addFiles(files)
}

onMounted(async () => {
    load()
    try {
        allLanguages.value = await services.translate.getLanguages<ILanguage[]>()
    } catch {
        allLanguages.value = []
    }
})

onUnmounted(() => {
    isUnmounted = true
    clearTimeout(refreshTimer)
})
</script>
