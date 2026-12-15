<template>
    <div class="space-y-4">
        <SaveNotification ref="saveNotification" />

        <div class="flex flex-wrap items-start justify-between gap-3">
            <div>
                <h3 class="text-primary-content text-sm font-semibold">
                    {{ translate('settings.custom.parameters') }}
                </h3>
                <p class="text-secondary-content mt-0.5 text-xs">
                    {{ translate('settings.custom.description') }}
                </p>
            </div>
            <button
                type="button"
                class="border-field text-primary-content hover:bg-tertiary focus-visible:ring-accent shrink-0 cursor-pointer rounded-md border px-3 py-1.5 text-sm transition-colors focus-visible:ring-2 focus-visible:outline-hidden"
                @click="addParameter">
                {{ translate('settings.custom.addParameter') }}
            </button>
        </div>

        <div
            v-if="parameters.length === 0"
            class="border-field text-secondary-content rounded-md border border-dashed px-4 py-8 text-center text-sm">
            {{ translate('settings.custom.empty') }}
        </div>

        <div v-else class="space-y-2.5">
            <div class="text-secondary-content hidden gap-3 text-xs font-medium sm:flex">
                <div class="flex-1">{{ translate('settings.custom.key') }}</div>
                <div class="flex-1">{{ translate('settings.custom.value') }}</div>
                <div class="w-9" />
            </div>

            <div
                v-for="(param, index) in parameters"
                :key="index"
                class="flex flex-col gap-2 sm:flex-row sm:items-center sm:gap-3">
                <InputComponent
                    :model-value="param.key"
                    validation-type="string"
                    :placeholder="translate('settings.custom.key_placeholder')"
                    :aria-label="translate('settings.custom.key')"
                    class="flex-1"
                    @update:model-value="updateKey(index, $event)" />
                <InputComponent
                    :model-value="param.value"
                    validation-type="string"
                    :placeholder="translate('settings.custom.value_placeholder')"
                    :aria-label="translate('settings.custom.value')"
                    class="flex-1"
                    @update:model-value="updateValue(index, $event)" />
                <button
                    type="button"
                    class="border-field text-secondary-content hover:border-danger/40 hover:bg-danger-soft hover:text-danger focus-visible:ring-accent inline-flex size-9 shrink-0 cursor-pointer items-center justify-center self-end rounded-md border transition-colors focus-visible:ring-2 focus-visible:outline-hidden sm:self-auto"
                    :aria-label="translate('settings.custom.remove')"
                    :title="translate('settings.custom.remove')"
                    @click="removeParameter(index)">
                    <TrashIcon class="size-4" />
                </button>
            </div>
        </div>
    </div>
</template>

<script setup lang="ts">
import { computed, ref, WritableComputedRef } from 'vue'
import { useI18n } from '@/plugins/i18n'
import { useSettingStore } from '@/store/setting'
import { ICustomAiParams, SETTINGS } from '@/ts'
import InputComponent from '@/components/common/InputComponent.vue'
import SaveNotification from '@/components/common/SaveNotification.vue'
import TrashIcon from '@/components/icons/TrashIcon.vue'

const { translate } = useI18n()
const settingsStore = useSettingStore()
const saveNotification = ref<InstanceType<typeof SaveNotification> | null>(null)
const emit = defineEmits(['save'])

const parameters: WritableComputedRef<ICustomAiParams[]> = computed({
    get: () => (settingsStore.getSetting(SETTINGS.CUSTOM_AI_PARAMETERS) as ICustomAiParams[]) ?? [],
    set: (value) => {
        settingsStore.updateSetting(SETTINGS.CUSTOM_AI_PARAMETERS, value, true, true)
        saveNotification.value?.show()
        emit('save')
    }
})

function addParameter() {
    parameters.value = [...parameters.value, { key: '', value: '' }]
}

function removeParameter(indexToRemove: number) {
    parameters.value = parameters.value.filter((_, index) => index !== indexToRemove)
}

function updateKey(index: number, value: string) {
    const updated = [...parameters.value]
    updated[index] = { ...updated[index], key: value }
    parameters.value = updated
}

function updateValue(index: number, value: string) {
    const updated = [...parameters.value]
    updated[index] = { ...updated[index], value: value }
    parameters.value = updated
}
</script>
