<template>
    <div
        v-if="translateStore.hasLanguagesError"
        class="border-danger/40 bg-danger-soft text-danger flex flex-wrap items-start justify-between gap-3 rounded-md border p-4 text-sm">
        <div class="flex min-w-0 items-start gap-2.5">
            <ExclamationIcon class="mt-0.5 size-4 shrink-0" aria-hidden="true" />
            <div class="min-w-0">
                <p class="font-medium">
                    {{ translate('settings.translate.languageLoadErrorTitle') }}
                </p>
                <p class="mt-1 text-xs opacity-90">
                    {{ translate('settings.translate.languageLoadErrorDescription') }}
                </p>
            </div>
        </div>
        <button
            type="button"
            class="border-danger/40 hover:bg-danger/15 shrink-0 cursor-pointer rounded-md border px-3 py-1.5 text-xs font-medium transition-colors disabled:opacity-60"
            :disabled="translateStore.isLanguagesLoading"
            @click="retryLoadLanguages">
            {{
                translateStore.isLanguagesLoading
                    ? translate('common.loading')
                    : translate('common.retry')
            }}
        </button>
    </div>

    <div v-else class="space-y-4">
        <div>
            <h3 class="text-primary-content text-sm font-semibold">
                {{ translate('settings.translate.sourceAndTargetTitle') }}
            </h3>
            <p class="text-secondary-content mt-0.5 text-xs">
                {{ translate('settings.translate.sourceAndTargetDescription') }}
            </p>
        </div>

        <div
            v-if="translateStore.isLanguagesLoading"
            class="text-secondary-content flex items-center gap-2 py-4 text-sm">
            <LoaderCircleIcon class="size-4 animate-spin" />
            <span>{{ translate('common.loading') }}</span>
        </div>

        <template v-else>
            <SettingRow
                :label="translate('settings.translate.sourceLanguageModeTitle')"
                :hint="translate('settings.translate.sourceLanguageModeAutoDescription')">
                <ToggleButton v-model="autoModeEnabled">
                    <span class="text-primary-content text-sm font-medium">
                        {{
                            isAutoMode
                                ? translate('settings.translate.sourceLanguageModeAuto')
                                : translate('settings.translate.sourceLanguageModeManual')
                        }}
                    </span>
                </ToggleButton>
            </SettingRow>

            <p
                v-if="isAutoMode"
                class="border-info/40 bg-info-soft text-info inline-flex rounded border px-2.5 py-1 text-xs font-medium">
                {{ translate('settings.translate.sourceLanguageModeAutoBadge') }}
            </p>

            <div class="grid grid-cols-1 gap-4 md:grid-cols-2">
                <div class="space-y-1.5">
                    <label class="text-secondary-content block text-sm font-medium">
                        {{
                            translate('settings.translate.selectSourceDescription').replace(
                                /:$/,
                                ''
                            )
                        }}
                    </label>
                    <LanguageSelect
                        v-model:selected="sourceLanguages"
                        class="w-full"
                        :options="languages"
                        :disabled="isAutoMode" />
                </div>

                <div class="space-y-1.5">
                    <label class="text-secondary-content block text-sm font-medium">
                        {{
                            translate('settings.translate.selectTargetDescription').replace(
                                /:$/,
                                ''
                            )
                        }}
                    </label>
                    <LanguageSelect
                        v-model:selected="targetLanguages"
                        class="w-full"
                        :options="selectedTargetLanguages" />
                </div>
            </div>
        </template>
    </div>
</template>

<script setup lang="ts">
import { computed, onMounted } from 'vue'
import { useI18n } from '@/plugins/i18n'
import LanguageSelect from '@/components/features/settings/LanguageSelect.vue'
import SettingRow from '@/components/common/SettingRow.vue'
import ToggleButton from '@/components/common/ToggleButton.vue'
import ExclamationIcon from '@/components/icons/ExclamationIcon.vue'
import LoaderCircleIcon from '@/components/icons/LoaderCircleIcon.vue'
import { ILanguage, SETTINGS } from '@/ts'
import { useTranslateStore } from '@/store/translate'
import { useSettingStore } from '@/store/setting'

const { translate } = useI18n()
const settingsStore = useSettingStore()
const translateStore = useTranslateStore()
const languages = computed(() => translateStore.getLanguages)
const emit = defineEmits(['save'])

const autoModeEnabled = computed({
    get: (): string =>
        (settingsStore.getSetting(SETTINGS.SOURCE_LANGUAGE_MODE) as string) === 'auto'
            ? 'true'
            : 'false',
    set: (newValue: string): void => {
        settingsStore.updateSetting(
            SETTINGS.SOURCE_LANGUAGE_MODE,
            newValue === 'true' ? 'auto' : 'manual',
            true
        )
        emit('save')
    }
})

const isAutoMode = computed((): boolean => autoModeEnabled.value === 'true')

const sourceLanguages = computed({
    get: (): ILanguage[] => settingsStore.getSetting(SETTINGS.SOURCE_LANGUAGES) as ILanguage[],
    set: (newValue: string): void => {
        settingsStore.updateSetting(SETTINGS.SOURCE_LANGUAGES, newValue, true, true)
        emit('save')
    }
})

const targetLanguages = computed({
    get: (): ILanguage[] => settingsStore.getSetting(SETTINGS.TARGET_LANGUAGES) as ILanguage[],
    set: (newValue: string): void => {
        settingsStore.updateSetting(SETTINGS.TARGET_LANGUAGES, newValue, true, true)
        emit('save')
    }
})

const selectedTargetLanguages = computed(() => {
    const sourceOptions =
        isAutoMode.value && sourceLanguages.value.length === 0
            ? languages.value
            : sourceLanguages.value
    if (sourceOptions.length === 0) {
        return []
    }

    const allTargets = sourceOptions.flatMap((sourceLanguage) => {
        const sourceTargetSet = languages.value.find((lang) => lang.code === sourceLanguage.code)
        if (!sourceTargetSet) {
            return []
        }
        return sourceTargetSet.targets ?? []
    })

    const uniqueTargets = [...new Set(allTargets)]
    return uniqueTargets.map((targetCode) => {
        const languageInfo = languages.value.find((lang) => lang.code === targetCode)
        if (languageInfo) {
            return { ...languageInfo }
        }
    }) as ILanguage[]
})

function retryLoadLanguages() {
    translateStore.setLanguages()
}

onMounted(() => {
    translateStore.setLanguages()
})
</script>
