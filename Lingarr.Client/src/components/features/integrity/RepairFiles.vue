<template>
    <CardComponent :title="translate('libraryCheck.repair.title')">
        <template #content>
            <SettingRow
                :label="translate('libraryCheck.repair.label')"
                :hint="translate('libraryCheck.repair.hint')">
                <button
                    type="button"
                    class="border-field text-primary-content hover:bg-accent/20 cursor-pointer rounded-md border px-4 py-1.5 text-sm disabled:cursor-not-allowed disabled:opacity-60"
                    :disabled="running"
                    @click="start">
                    {{ translate('libraryCheck.repair.start') }}
                </button>
            </SettingRow>
            <p v-if="outcome" role="status" class="text-primary-content text-sm">{{ outcome }}</p>
            <details v-if="damaged.length" class="text-sm">
                <summary class="text-accent w-fit cursor-pointer select-none">
                    {{ translate('common.details') }}
                </summary>
                <ul class="mt-2 space-y-2">
                    <li v-for="item in damaged.slice(0, limit)" :key="item.subtitlePath">
                        <p class="text-primary-content font-medium">{{ item.mediaTitle }}</p>
                        <p
                            class="text-secondary-content truncate text-xs"
                            :title="item.subtitlePath">
                            {{ fileName(item.subtitlePath) }}
                        </p>
                        <p class="text-secondary-content text-xs">{{ item.issueSummary }}</p>
                    </li>
                </ul>
                <button
                    v-if="damaged.length > limit"
                    type="button"
                    class="text-accent cursor-pointer underline"
                    @click="limit += PAGE">
                    {{ translate('common.showMore') }}
                </button>
            </details>
        </template>
    </CardComponent>
</template>

<script setup lang="ts">
import { onMounted, onUnmounted, ref } from 'vue'
import axios from 'axios'
import services from '@/services'
import { useI18n } from '@/plugins/i18n'
import { apiErrorMessage } from '@/utils/apiError'
import { fileName } from '@/utils/fileName'
import CardComponent from '@/components/common/CardComponent.vue'
import SettingRow from '@/components/common/SettingRow.vue'

const POLL_MS = 1500
const PAGE = 50
const LAST_RUN = 'subtitle_ass_verification_last_result'

interface DamagedFile {
    mediaTitle: string
    subtitlePath: string
    issueSummary: string
}

const { translate } = useI18n()
const damaged = ref<DamagedFile[]>([])
const limit = ref(PAGE)
const running = ref(false)
const outcome = ref('')
let timer: number | undefined
let unmounted = false

const showLastRun = async () => {
    // Read as a list of settings: it does not exist until the first run has finished.
    const settings = await services.setting.getSettings<Record<string, string>>([LAST_RUN])
    if (!settings[LAST_RUN]) return

    const result = JSON.parse(settings[LAST_RUN])
    damaged.value = result.flaggedItems
    outcome.value = translate('libraryCheck.repair.done', {
        scanned: result.totalFilesScanned,
        repaired: result.locallyRepairedFiles ?? 0,
        damaged: result.flaggedItems.length
    })
}

const poll = async () => {
    window.clearTimeout(timer)
    try {
        const { data } = await axios.get('/api/subtitle/verify-ass/status')
        running.value = !!data.isRunning
        if (running.value) {
            outcome.value = translate('libraryCheck.repair.running', {
                processed: data.processedCount ?? 0,
                total: data.total ?? 0
            })
            if (!unmounted) timer = window.setTimeout(poll, POLL_MS)
            return
        }
        await showLastRun()
    } catch (error) {
        running.value = false
        outcome.value = apiErrorMessage(error, translate('libraryCheck.failed'))
    }
}

const start = async () => {
    if (!window.confirm(translate('libraryCheck.repair.confirm'))) return

    running.value = true
    outcome.value = ''
    damaged.value = []
    try {
        await axios.post('/api/subtitle/verify-ass')
        timer = window.setTimeout(poll, POLL_MS)
    } catch (error) {
        running.value = false
        outcome.value = apiErrorMessage(error, translate('libraryCheck.failed'))
    }
}

onMounted(poll)
onUnmounted(() => {
    unmounted = true
    window.clearTimeout(timer)
})
</script>
