<template>
    <div>
        <SettingRow
            :label="translate('settings.subtitle.option.embed.label')"
            :hint="translate('settings.subtitle.option.embed.hint')">
            <SelectComponent
                v-model:selected="embedMode"
                class="w-72 max-w-full"
                :options="embedOptions" />
        </SettingRow>
        <SettingRow
            :label="translate('settings.subtitle.option.tagging.label')"
            :hint="translate('settings.subtitle.option.tagging.hint')">
            <ToggleButton
                v-model="tagging"
                :aria-label="translate('settings.subtitle.option.tagging.label')" />
        </SettingRow>
        <SettingRow
            v-if="tagging === 'true'"
            nested
            :label="translate('settings.subtitle.subtitleTag')">
            <InputComponent
                v-model="tag"
                validation-type="string"
                :aria-label="translate('settings.subtitle.subtitleTag')" />
        </SettingRow>
        <SettingRow
            :label="translate('settings.subtitle.option.ocr.label')"
            :hint="translate('settings.subtitle.option.ocr.hint')">
            <ToggleButton
                v-model="ocr"
                :aria-label="translate('settings.subtitle.option.ocr.label')" />
        </SettingRow>
        <p class="text-secondary-content pt-3 text-xs">{{ translate('onboarding.output.more') }}</p>
    </div>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import { useSettingStore } from '@/store/setting'
import { useI18n } from '@/plugins/i18n'
import { type ISettings, SETTINGS } from '@/ts'
import InputComponent from '@/components/common/InputComponent.vue'
import SelectComponent from '@/components/common/SelectComponent.vue'
import SettingRow from '@/components/common/SettingRow.vue'
import ToggleButton from '@/components/common/ToggleButton.vue'

const { translate } = useI18n()
const settingStore = useSettingStore()

const setting = (key: keyof ISettings, fallback: string) =>
    computed({
        get: (): string => (settingStore.getSetting(key) as string) ?? fallback,
        set: (value: string) => {
            settingStore.updateSetting(key, value, value !== '')
        }
    })

const tagging = setting(SETTINGS.USE_SUBTITLE_TAGGING, 'false')
const tag = setting(SETTINGS.SUBTITLE_TAG, '-AI-TRANSLATED-')
const ocr = setting(SETTINGS.SUBTITLE_OCR_ENABLED, 'true')

const embedMode = computed({
    get: (): string => {
        if (settingStore.getSetting(SETTINGS.EMBED_IN_CONTAINER) === 'true') return 'always'
        if (settingStore.getSetting(SETTINGS.EMBED_WHEN_PATH_TOO_LONG) === 'true') {
            return 'when_too_long'
        }
        return 'never'
    },
    set: (value: string) => {
        settingStore.updateSetting(SETTINGS.EMBED_IN_CONTAINER, String(value === 'always'), true)
        settingStore.updateSetting(
            SETTINGS.EMBED_WHEN_PATH_TOO_LONG,
            String(value === 'when_too_long'),
            true
        )
    }
})

const embedOptions = computed(() => [
    { value: 'always', label: translate('settings.subtitle.embedModeAlways') },
    { value: 'when_too_long', label: translate('settings.subtitle.embedModeWhenTooLong') },
    { value: 'never', label: translate('settings.subtitle.embedModeNever') }
])
</script>
