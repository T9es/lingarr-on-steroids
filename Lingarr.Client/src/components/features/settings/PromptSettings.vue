<template>
    <div class="space-y-6">
        <SaveNotification ref="saveNotification" />

        <section class="space-y-3">
            <div>
                <h3 class="text-primary-content text-sm font-semibold">
                    {{ translate('settings.prompt.promptTitle') }}
                </h3>
                <p class="text-secondary-content mt-0.5 text-xs">
                    {{ translate('settings.prompt.promptDescription') }}
                </p>
            </div>
            <AiSystemPrompt @save="saveNotification?.show()" />
        </section>

        <section class="border-field space-y-4 border-t pt-6">
            <template v-if="useBatchTranslation == 'false'">
                <SettingRow
                    :label="translate('settings.prompt.contextPromptToggle').replace(/:$/, '')"
                    :hint="translate('settings.prompt.contextPromptDescription')">
                    <ToggleButton v-model="aiContextPromptEnabled">
                        <span class="text-primary-content text-sm font-medium">
                            {{
                                aiContextPromptEnabled == 'true'
                                    ? translate('common.enabled')
                                    : translate('common.disabled')
                            }}
                        </span>
                    </ToggleButton>
                </SettingRow>

                <div v-if="aiContextPromptEnabled == 'true'" class="space-y-4">
                    <div class="space-y-2">
                        <h4 class="text-primary-content text-sm font-semibold">
                            {{ translate('settings.prompt.contextPromptTitle') }}
                        </h4>
                        <AiContextPrompt @save="saveNotification?.show()" />
                    </div>

                    <div class="grid grid-cols-1 gap-4 sm:grid-cols-2">
                        <InputComponent
                            v-model="contextBefore"
                            type="number"
                            validation-type="number"
                            :label="translate('settings.prompt.contextBefore')"
                            @update:validation="(val) => (isValid.contextBefore = val)" />
                        <InputComponent
                            v-model="contextAfter"
                            type="number"
                            validation-type="number"
                            :label="translate('settings.prompt.contextAfter')"
                            @update:validation="(val) => (isValid.contextAfter = val)" />
                    </div>
                </div>
            </template>

            <template v-else>
                <SettingRow
                    :label="translate('settings.prompt.batchContextToggle')"
                    :hint="translate('settings.prompt.batchContextDescription')">
                    <ToggleButton v-model="batchContextEnabled">
                        <span class="text-primary-content text-sm font-medium">
                            {{
                                batchContextEnabled == 'true'
                                    ? translate('common.enabled')
                                    : translate('common.disabled')
                            }}
                        </span>
                    </ToggleButton>
                </SettingRow>

                <div
                    v-if="batchContextEnabled == 'true'"
                    class="grid grid-cols-1 gap-4 sm:grid-cols-2">
                    <InputComponent
                        v-model="batchContextBefore"
                        type="number"
                        validation-type="number"
                        :label="translate('settings.prompt.batchContextBefore')"
                        @update:validation="(val) => (isValid.batchContextBefore = val)" />
                    <InputComponent
                        v-model="batchContextAfter"
                        type="number"
                        validation-type="number"
                        :label="translate('settings.prompt.batchContextAfter')"
                        @update:validation="(val) => (isValid.batchContextAfter = val)" />
                </div>
            </template>
        </section>
    </div>
</template>

<script setup lang="ts">
import { computed, ref, reactive } from 'vue'
import { useI18n } from '@/plugins/i18n'
import { useSettingStore } from '@/store/setting'
import { SETTINGS } from '@/ts'
import AiSystemPrompt from '@/components/features/settings/services/AiSystemPrompt.vue'
import AiContextPrompt from '@/components/features/settings/services/AiContextPrompt.vue'
import SaveNotification from '@/components/common/SaveNotification.vue'
import SettingRow from '@/components/common/SettingRow.vue'
import ToggleButton from '@/components/common/ToggleButton.vue'
import InputComponent from '@/components/common/InputComponent.vue'

const { translate } = useI18n()
const settingsStore = useSettingStore()
const saveNotification = ref<InstanceType<typeof SaveNotification> | null>(null)
const isValid = reactive({
    contextBefore: true,
    contextAfter: true,
    batchContextBefore: true,
    batchContextAfter: true
})

const useBatchTranslation = computed(
    () => (settingsStore.getSetting(SETTINGS.USE_BATCH_TRANSLATION) as string) ?? 'false'
)

const aiContextPromptEnabled = computed({
    get: (): string =>
        (settingsStore.getSetting(SETTINGS.AI_CONTEXT_PROMPT_ENABLED) as string) ?? 'false',
    set: (newValue: string): void => {
        settingsStore.updateSetting(SETTINGS.AI_CONTEXT_PROMPT_ENABLED, newValue, true)
        saveNotification.value?.show()
    }
})

const contextBefore = computed({
    get: () => (settingsStore.getSetting(SETTINGS.AI_CONTEXT_BEFORE) as string) ?? '',
    set: (newValue: string) => {
        settingsStore.updateSetting(SETTINGS.AI_CONTEXT_BEFORE, newValue, isValid.contextBefore)
        if (isValid.contextBefore) {
            saveNotification.value?.show()
        }
    }
})

const contextAfter = computed({
    get: () => (settingsStore.getSetting(SETTINGS.AI_CONTEXT_AFTER) as string) ?? '',
    set: (newValue: string) => {
        settingsStore.updateSetting(SETTINGS.AI_CONTEXT_AFTER, newValue, isValid.contextAfter)
        if (isValid.contextAfter) {
            saveNotification.value?.show()
        }
    }
})

const batchContextEnabled = computed({
    get: (): string =>
        (settingsStore.getSetting(SETTINGS.BATCH_CONTEXT_ENABLED) as string) ?? 'false',
    set: (newValue: string): void => {
        settingsStore.updateSetting(SETTINGS.BATCH_CONTEXT_ENABLED, newValue, true)
        saveNotification.value?.show()
    }
})

const batchContextBefore = computed({
    get: () => (settingsStore.getSetting(SETTINGS.BATCH_CONTEXT_BEFORE) as string) ?? '',
    set: (newValue: string) => {
        settingsStore.updateSetting(
            SETTINGS.BATCH_CONTEXT_BEFORE,
            newValue,
            isValid.batchContextBefore
        )
        if (isValid.batchContextBefore) {
            saveNotification.value?.show()
        }
    }
})

const batchContextAfter = computed({
    get: () => (settingsStore.getSetting(SETTINGS.BATCH_CONTEXT_AFTER) as string) ?? '',
    set: (newValue: string) => {
        settingsStore.updateSetting(
            SETTINGS.BATCH_CONTEXT_AFTER,
            newValue,
            isValid.batchContextAfter
        )
        if (isValid.batchContextAfter) {
            saveNotification.value?.show()
        }
    }
})
</script>
