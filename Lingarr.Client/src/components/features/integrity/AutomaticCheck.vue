<template>
    <CardComponent :title="translate('libraryCheck.automatic.title')">
        <template #content>
            <SaveNotification ref="saveNotification" />
            <SettingRow
                :label="translate('libraryCheck.automatic.label')"
                :hint="translate('libraryCheck.automatic.hint')">
                <ToggleButton
                    v-model="enabled"
                    :aria-label="translate('libraryCheck.automatic.label')" />
            </SettingRow>
        </template>
    </CardComponent>
</template>

<script setup lang="ts">
import { computed, ref } from 'vue'
import { SETTINGS } from '@/ts'
import { useSettingStore } from '@/store/setting'
import { useI18n } from '@/plugins/i18n'
import CardComponent from '@/components/common/CardComponent.vue'
import SaveNotification from '@/components/common/SaveNotification.vue'
import SettingRow from '@/components/common/SettingRow.vue'
import ToggleButton from '@/components/common/ToggleButton.vue'

const { translate } = useI18n()
const settingsStore = useSettingStore()
const saveNotification = ref<InstanceType<typeof SaveNotification> | null>(null)

const enabled = computed({
    get: (): string =>
        (settingsStore.getSetting(SETTINGS.SUBTITLE_INTEGRITY_VALIDATION_ENABLED) as string) ??
        'false',
    set: (value: string) => {
        settingsStore.updateSetting(SETTINGS.SUBTITLE_INTEGRITY_VALIDATION_ENABLED, value, true)
        saveNotification.value?.show()
    }
})
</script>
