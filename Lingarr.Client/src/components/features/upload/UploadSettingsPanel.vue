<template>
    <section class="bg-secondary border-field rounded-lg border p-4">
        <h2 class="text-primary-content mb-3 font-semibold">{{ translate('upload.settings') }}</h2>

        <div class="grid gap-3 sm:grid-cols-2">
            <label class="text-sm sm:col-span-2">
                {{ translate('upload.storageRoot') }}
                <span class="mt-1 flex gap-2">
                    <input v-model="form.storageRoot" type="text" :class="inputClass" />
                    <button type="button" :class="buttonClass" @click="isBrowsing = true">
                        {{ translate('folders.browse') }}
                    </button>
                </span>
            </label>
            <label class="text-sm">
                {{ translate('upload.retentionDays') }}
                <input v-model="form.retentionDays" type="number" min="1" :class="inputClass" />
            </label>
            <label class="text-sm">
                {{ translate('upload.maxFiles') }}
                <input v-model="form.maxFiles" type="number" min="1" :class="inputClass" />
            </label>
            <label class="text-sm">
                {{ translate('upload.maxFileSize') }}
                <input
                    v-model="form.maxFileGigabytes"
                    type="number"
                    min="0.1"
                    step="0.1"
                    :class="inputClass" />
            </label>
            <label class="text-sm">
                {{ translate('upload.reservedWorkers') }}
                <input v-model="form.reservedWorkers" type="number" min="0" :class="inputClass" />
            </label>
        </div>

        <div class="mt-4 flex items-center gap-3">
            <button type="button" :class="buttonClass" :disabled="!isLoaded" @click="save">
                {{ translate('common.saveChanges') }}
            </button>
            <p class="text-sm" role="status">{{ message }}</p>
        </div>

        <DirectoryModal
            :is-open="isBrowsing"
            @close="isBrowsing = false"
            @select="selectDirectory" />
    </section>
</template>

<script setup lang="ts">
import { onMounted, reactive, ref } from 'vue'
import services from '@/services'
import DirectoryModal from '@/components/features/settings/DirectoryModal.vue'
import { useI18n } from '@/plugins/i18n'
import { apiErrorMessage } from '@/utils/apiError'

const { translate } = useI18n()

const inputClass =
    'bg-primary border-field focus:ring-accent text-primary-content mt-1 w-full min-w-0 rounded-md border px-3 py-1.5 outline-hidden focus:ring-2'
const buttonClass =
    'border-field text-primary-content hover:bg-primary mt-1 cursor-pointer rounded-md border px-3 py-1.5 text-sm transition-colors disabled:opacity-50'

const KEYS = {
    storageRoot: 'upload_workspace_storage_root',
    retentionDays: 'upload_workspace_retention_days',
    maxFiles: 'upload_workspace_max_batch_size',
    maxFileBytes: 'upload_workspace_max_file_size_bytes',
    reservedWorkers: 'upload_workspace_reserved_worker_slots'
} as const
const GIGABYTE = 1024 ** 3

const form = reactive({
    storageRoot: '',
    retentionDays: '',
    maxFiles: '',
    maxFileGigabytes: '',
    reservedWorkers: ''
})
const isLoaded = ref(false)
const isBrowsing = ref(false)
const message = ref('')

const selectDirectory = (path: string) => {
    form.storageRoot = path
    isBrowsing.value = false
}

const save = async () => {
    message.value = ''
    const values: [string, string][] = [
        [KEYS.storageRoot, form.storageRoot],
        [KEYS.retentionDays, String(form.retentionDays)],
        [KEYS.maxFiles, String(form.maxFiles)],
        [KEYS.maxFileBytes, String(Math.round(Number(form.maxFileGigabytes) * GIGABYTE))],
        [KEYS.reservedWorkers, String(form.reservedWorkers)]
    ]

    try {
        await Promise.all(values.map(([key, value]) => services.setting.setSetting(key, value)))
        message.value = translate('upload.saved')
    } catch (error) {
        message.value = apiErrorMessage(error, translate('upload.actionFailed'))
    }
}

onMounted(async () => {
    try {
        const settings = await services.setting.getSettings<Record<string, string>>(
            Object.values(KEYS)
        )
        form.storageRoot = settings[KEYS.storageRoot] ?? ''
        form.retentionDays = settings[KEYS.retentionDays] ?? ''
        form.maxFiles = settings[KEYS.maxFiles] ?? ''
        form.reservedWorkers = settings[KEYS.reservedWorkers] ?? ''
        const bytes = Number(settings[KEYS.maxFileBytes])
        form.maxFileGigabytes = bytes > 0 ? String(Number((bytes / GIGABYTE).toFixed(2))) : ''
        isLoaded.value = true
    } catch (error) {
        message.value = apiErrorMessage(error, translate('upload.actionFailed'))
    }
})
</script>
