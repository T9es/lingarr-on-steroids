<template>
    <div class="space-y-6">
        <SaveNotification ref="saveNotification" />

        <section>
            <h3 class="text-primary-content text-sm font-semibold">
                {{ translate('settings.translation.groupBatching') }}
            </h3>
            <p class="text-secondary-content mt-0.5 mb-2 text-xs">
                {{ translate('settings.translation.description') }}
            </p>

            <SettingRow
                :label="translate('settings.translation.useBatchTranslation')"
                :hint="translate('settings.translation.useBatchTranslationDescription')">
                <ToggleButton
                    v-model="useBatchTranslation"
                    :aria-label="translate('settings.translation.useBatchTranslation')">
                    <span class="text-primary-content text-sm font-medium">
                        {{
                            useBatchTranslation == 'true'
                                ? translate('common.enabled')
                                : translate('common.disabled')
                        }}
                    </span>
                </ToggleButton>
            </SettingRow>

            <template v-if="useBatchTranslation == 'true'">
                <SettingRow
                    :label="translate('settings.translation.maxBatchSize')"
                    :hint="translate('settings.translation.maxBatchSizeDescription')"
                    nested>
                    <div class="w-28">
                        <InputComponent
                            v-model="maxBatchSize"
                            validation-type="number"
                            placeholder="50"
                            :aria-label="translate('settings.translation.maxBatchSize')"
                            @update:validation="(val) => (isValid.maxBatchSize = val)" />
                    </div>
                </SettingRow>

                <SettingRow
                    :label="translate('settings.translation.batchRetryMode')"
                    :hint="translate('settings.translation.batchRetryModeDescription')"
                    nested>
                    <select
                        v-model="batchRetryMode"
                        :aria-label="translate('settings.translation.batchRetryMode')"
                        class="border-field bg-primary text-primary-content focus-visible:ring-accent h-10 w-56 max-w-full cursor-pointer rounded-md border px-3 text-sm outline-hidden focus-visible:ring-2">
                        <option value="deferred">
                            {{ translate('settings.translation.batchRetryModeDeferred') }}
                        </option>
                        <option value="immediate">
                            {{ translate('settings.translation.batchRetryModeImmediate') }}
                        </option>
                    </select>
                </SettingRow>

                <template v-if="batchRetryMode == 'deferred'">
                    <SettingRow
                        :label="translate('settings.translation.repairContextRadius')"
                        :hint="translate('settings.translation.repairContextRadiusDescription')"
                        nested>
                        <div class="w-28">
                            <InputComponent
                                v-model="repairContextRadius"
                                validation-type="number"
                                placeholder="10"
                                :aria-label="translate('settings.translation.repairContextRadius')"
                                @update:validation="(val) => (isValid.repairContextRadius = val)" />
                        </div>
                    </SettingRow>

                    <SettingRow
                        :label="translate('settings.translation.repairMaxRetries')"
                        :hint="translate('settings.translation.repairMaxRetriesDescription')"
                        nested>
                        <div class="w-28">
                            <InputComponent
                                v-model="repairMaxRetries"
                                validation-type="number"
                                placeholder="1"
                                :aria-label="translate('settings.translation.repairMaxRetries')"
                                @update:validation="(val) => (isValid.repairMaxRetries = val)" />
                        </div>
                    </SettingRow>
                </template>

                <SettingRow
                    v-if="batchRetryMode == 'immediate'"
                    :label="translate('settings.translation.maxBatchSplitAttempts')"
                    :hint="translate('settings.translation.maxBatchSplitAttemptsDescription')"
                    nested>
                    <div class="w-28">
                        <InputComponent
                            v-model="maxBatchSplitAttempts"
                            validation-type="number"
                            placeholder="3"
                            :aria-label="translate('settings.translation.maxBatchSplitAttempts')"
                            @update:validation="(val) => (isValid.maxBatchSplitAttempts = val)" />
                    </div>
                </SettingRow>
            </template>
        </section>

        <section class="border-field border-t pt-6">
            <h3 class="text-primary-content mb-2 text-sm font-semibold">
                {{ translate('settings.translation.groupRetries') }}
            </h3>

            <SettingRow
                :label="translate('settings.translation.maxRetries').replace(/:$/, '')"
                :hint="translate('settings.translation.maxRetriesDescription')">
                <div class="w-28">
                    <InputComponent
                        v-model="maxRetries"
                        validation-type="number"
                        :aria-label="translate('settings.translation.maxRetries')"
                        @update:validation="(val) => (isValid.maxRetries = val)" />
                </div>
            </SettingRow>

            <SettingRow
                :label="translate('settings.translation.maxRequestRetries').replace(/:$/, '')"
                :hint="translate('settings.translation.maxRequestRetriesDescription')">
                <div class="w-28">
                    <InputComponent
                        v-model="maxRequestRetries"
                        validation-type="number"
                        :aria-label="translate('settings.translation.maxRequestRetries')"
                        @update:validation="(val) => (isValid.maxRequestRetries = val)" />
                </div>
            </SettingRow>

            <SettingRow
                :label="translate('settings.translation.retryDelay').replace(/:$/, '')"
                :hint="translate('settings.translation.retryDelayDescription')">
                <div class="w-28">
                    <InputComponent
                        v-model="retryDelay"
                        validation-type="number"
                        :aria-label="translate('settings.translation.retryDelay')"
                        @update:validation="(val) => (isValid.retryDelay = val)" />
                </div>
            </SettingRow>

            <SettingRow
                :label="translate('settings.translation.retryDelayMultiplier').replace(/:$/, '')"
                :hint="translate('settings.translation.retryDelayMultiplierDescription')">
                <div class="w-28">
                    <InputComponent
                        v-model="retryDelayMultiplier"
                        validation-type="number"
                        :aria-label="translate('settings.translation.retryDelayMultiplier')"
                        @update:validation="(val) => (isValid.retryDelayMultiplier = val)" />
                </div>
            </SettingRow>

            <SettingRow
                :label="translate('settings.translation.maxParallelTranslations').replace(/:$/, '')"
                :hint="parallelHint">
                <div class="w-28">
                    <InputComponent
                        v-model="maxParallelTranslations"
                        validation-type="number"
                        :placeholder="'1'"
                        :max="maxConcurrentLimit"
                        :aria-label="translate('settings.translation.maxParallelTranslations')"
                        @update:validation="(val) => (isValid.maxParallelTranslations = val)" />
                </div>
            </SettingRow>
        </section>
    </div>
</template>

<script setup lang="ts">
import { computed, ref, reactive, onMounted } from 'vue'
import { useSettingStore } from '@/store/setting'
import { SETTINGS } from '@/ts'
import SaveNotification from '@/components/common/SaveNotification.vue'
import SettingRow from '@/components/common/SettingRow.vue'
import InputComponent from '@/components/common/InputComponent.vue'
import ToggleButton from '@/components/common/ToggleButton.vue'
import { useI18n } from '@/plugins/i18n'
import axios from 'axios'

const { translate } = useI18n()
const saveNotification = ref<InstanceType<typeof SaveNotification> | null>(null)
const settingsStore = useSettingStore()
const maxConcurrentLimit = ref<number>(20)
const isValid = reactive({
    maxBatchSize: true,
    maxRetries: true,
    maxRequestRetries: true,
    retryDelay: true,
    retryDelayMultiplier: true,
    maxParallelTranslations: true,
    maxBatchSplitAttempts: true,
    repairContextRadius: true,
    repairMaxRetries: true
})

const parallelHint = computed(() => {
    const base = translate('settings.translation.maxParallelTranslationsDescription')
    if (!maxConcurrentLimit.value) return base
    const limit = translate('settings.translation.maxParallelTranslationsLimit').format({
        max: maxConcurrentLimit.value
    })
    return `${base} (${limit})`
})

onMounted(async () => {
    try {
        const response = await axios.get<{ maxConcurrentTranslations: number }>(
            '/api/setting/system/limits'
        )
        maxConcurrentLimit.value = response.data.maxConcurrentTranslations
    } catch (error) {
        console.error('Failed to fetch system limits:', error)
    }
})

const useBatchTranslation = computed({
    get: (): string =>
        (settingsStore.getSetting(SETTINGS.USE_BATCH_TRANSLATION) as string) ?? 'false',
    set: (newValue: string): void => {
        settingsStore.updateSetting(SETTINGS.USE_BATCH_TRANSLATION, newValue, true)
        saveNotification.value?.show()
    }
})

const maxBatchSize = computed({
    get: (): string => (settingsStore.getSetting(SETTINGS.MAX_BATCH_SIZE) as string) ?? '',
    set: (newValue: string): void => {
        settingsStore.updateSetting(SETTINGS.MAX_BATCH_SIZE, newValue, isValid.maxBatchSize)
        saveNotification.value?.show()
    }
})

const maxRetries = computed({
    get: (): string => (settingsStore.getSetting(SETTINGS.MAX_RETRIES) as string) ?? '',
    set: (newValue: string): void => {
        settingsStore.updateSetting(SETTINGS.MAX_RETRIES, newValue, isValid.maxRetries)
        saveNotification.value?.show()
    }
})

const maxRequestRetries = computed({
    get: (): string => (settingsStore.getSetting(SETTINGS.MAX_REQUEST_RETRIES) as string) ?? '10',
    set: (newValue: string): void => {
        settingsStore.updateSetting(
            SETTINGS.MAX_REQUEST_RETRIES,
            newValue,
            isValid.maxRequestRetries
        )
        saveNotification.value?.show()
    }
})

const retryDelay = computed({
    get: (): string => (settingsStore.getSetting(SETTINGS.RETRY_DELAY) as string) ?? '',
    set: (newValue: string): void => {
        settingsStore.updateSetting(SETTINGS.RETRY_DELAY, newValue, isValid.retryDelay)
        saveNotification.value?.show()
    }
})

const retryDelayMultiplier = computed({
    get: (): string => (settingsStore.getSetting(SETTINGS.RETRY_DELAY_MULTIPLIER) as string) ?? '',
    set: (newValue: string): void => {
        settingsStore.updateSetting(
            SETTINGS.RETRY_DELAY_MULTIPLIER,
            newValue,
            isValid.retryDelayMultiplier
        )
        saveNotification.value?.show()
    }
})

const maxParallelTranslations = computed({
    get: (): string =>
        (settingsStore.getSetting(SETTINGS.MAX_PARALLEL_TRANSLATIONS) as string) ?? '',
    set: (newValue: string): void => {
        settingsStore.updateSetting(
            SETTINGS.MAX_PARALLEL_TRANSLATIONS,
            newValue,
            isValid.maxParallelTranslations
        )
        saveNotification.value?.show()
    }
})

const maxBatchSplitAttempts = computed({
    get: (): string =>
        (settingsStore.getSetting(SETTINGS.MAX_BATCH_SPLIT_ATTEMPTS) as string) ?? '3',
    set: (newValue: string): void => {
        settingsStore.updateSetting(
            SETTINGS.MAX_BATCH_SPLIT_ATTEMPTS,
            newValue,
            isValid.maxBatchSplitAttempts
        )
        saveNotification.value?.show()
    }
})

const batchRetryMode = computed({
    get: (): string =>
        (settingsStore.getSetting(SETTINGS.BATCH_RETRY_MODE) as string) ?? 'deferred',
    set: (newValue: string): void => {
        settingsStore.updateSetting(SETTINGS.BATCH_RETRY_MODE, newValue, true)
        saveNotification.value?.show()
    }
})

const repairContextRadius = computed({
    get: (): string => (settingsStore.getSetting(SETTINGS.REPAIR_CONTEXT_RADIUS) as string) ?? '10',
    set: (newValue: string): void => {
        settingsStore.updateSetting(
            SETTINGS.REPAIR_CONTEXT_RADIUS,
            newValue,
            isValid.repairContextRadius
        )
        saveNotification.value?.show()
    }
})

const repairMaxRetries = computed({
    get: (): string => (settingsStore.getSetting(SETTINGS.REPAIR_MAX_RETRIES) as string) ?? '1',
    set: (newValue: string): void => {
        settingsStore.updateSetting(SETTINGS.REPAIR_MAX_RETRIES, newValue, isValid.repairMaxRetries)
        saveNotification.value?.show()
    }
})
</script>
