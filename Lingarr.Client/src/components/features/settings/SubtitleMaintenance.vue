<template>
    <CardComponent :title="translate('settings.subtitle.maintenance.title')">
        <template #description>
            {{ translate('settings.subtitle.maintenance.description') }}
        </template>
        <template #content>
            <div class="flex flex-col">
                <SettingRow
                    :label="translate('settings.subtitle.reconcileOutputs')"
                    :hint="translate('settings.subtitle.maintenance.reconcileHint')"
                    :details="translate('settings.subtitle.reconcileOutputsDescription')">
                    <button
                        type="button"
                        :class="buttonClass"
                        :disabled="running !== null"
                        @click="reconcile">
                        {{
                            running === 'reconcile'
                                ? translate('settings.subtitle.maintenance.working')
                                : translate('settings.subtitle.maintenance.reconcile')
                        }}
                    </button>
                </SettingRow>
                <SettingRow
                    :label="translate('settings.subtitle.recreateAllOutputs')"
                    :hint="translate('settings.subtitle.maintenance.recreateHint')"
                    :details="translate('settings.subtitle.recreateAllOutputsDescription')">
                    <button
                        type="button"
                        :class="buttonClass"
                        :disabled="running !== null"
                        @click="recreateAll">
                        {{
                            running === 'recreate'
                                ? translate('settings.subtitle.maintenance.working')
                                : translate('settings.subtitle.maintenance.recreate')
                        }}
                    </button>
                </SettingRow>
            </div>
            <p
                v-if="outcome"
                role="status"
                class="text-sm"
                :class="outcome.failed ? 'text-red-500' : 'text-primary-content'">
                {{ outcome.text }}
            </p>
        </template>
    </CardComponent>
</template>

<script setup lang="ts">
import { ref } from 'vue'
import { useI18n } from '@/plugins/i18n'
import services from '@/services'
import { apiErrorMessage } from '@/utils/apiError'

import CardComponent from '@/components/common/CardComponent.vue'
import SettingRow from '@/components/common/SettingRow.vue'

interface ReconcileResult {
    mediaItemsScanned: number
    backfilledFiles: number
    deletedFiles: number
    queuedTranslations: number
    errors: string[]
}

const { translate } = useI18n()
const running = ref<'reconcile' | 'recreate' | null>(null)
const outcome = ref<{ text: string; failed: boolean } | null>(null)

const buttonClass =
    'border-field text-primary-content hover:bg-accent/20 cursor-pointer rounded-md border px-4 py-1.5 text-sm disabled:cursor-not-allowed disabled:opacity-60'

const run = async (action: 'reconcile' | 'recreate', work: () => Promise<string>) => {
    if (!window.confirm(translate(`settings.subtitle.maintenance.${action}Confirm`))) return

    running.value = action
    outcome.value = null
    try {
        outcome.value = { text: await work(), failed: false }
    } catch (error) {
        const fallback = translate('settings.subtitle.maintenance.failed')
        outcome.value = { text: apiErrorMessage(error, fallback), failed: true }
    } finally {
        running.value = null
    }
}

const reconcile = () =>
    run('reconcile', async () => {
        const result = await services.translate.reconcileOutputs<ReconcileResult>()
        const summary = translate('settings.subtitle.maintenance.reconcileDone').format({
            scanned: result.mediaItemsScanned,
            created: result.backfilledFiles,
            removed: result.deletedFiles,
            queued: result.queuedTranslations
        })
        if (result.errors.length === 0) return summary

        const problems = translate('settings.subtitle.maintenance.problems').format({
            count: result.errors.length
        })
        return `${summary} ${problems}`
    })

const recreateAll = () =>
    run('recreate', async () => {
        const result = await services.translate.recreateAllMedia<{ translationsQueued: number }>()
        return translate('settings.subtitle.maintenance.recreateDone').format({
            queued: result.translationsQueued
        })
    })
</script>
