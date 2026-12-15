<template>
    <div class="space-y-6">
        <SettingRow
            :label="translate('settings.translate.sourceLanguageModeTitle')"
            :hint="translate('settings.translate.sourceLanguageModeAutoDescription')">
            <ToggleButton
                v-model="autoMode"
                :aria-label="translate('settings.translate.sourceLanguageModeTitle')" />
        </SettingRow>

        <p
            v-if="!translateStore.isLanguagesLoading && languages.length === 0"
            role="alert"
            class="text-sm text-red-500">
            {{ translate('onboarding.language.loadFailed') }}
            <button
                type="button"
                class="text-accent cursor-pointer underline"
                @click="translateStore.setLanguages()">
                {{ translate('common.retry') }}
            </button>
        </p>

        <div v-if="autoMode !== 'true'">
            <h3 class="text-primary-content mb-1 font-semibold">
                {{ translate('onboarding.language.sourceTitle') }}
            </h3>
            <p class="text-secondary-content mb-3 text-sm">
                {{ translate('onboarding.language.sourceDescription') }}
            </p>
            <LanguageSelect v-model:selected="sourceLanguages" :options="languages" />
        </div>

        <div>
            <h3 class="text-primary-content mb-1 font-semibold">
                {{ translate('onboarding.language.targetTitle') }}
            </h3>
            <p class="text-secondary-content mb-3 text-sm">
                {{ translate('onboarding.language.targetDescription') }}
            </p>
            <LanguageSelect v-model:selected="targetLanguages" :options="targetOptions" />
        </div>
    </div>
</template>

<script setup lang="ts">
import { computed, onMounted } from 'vue'
import LanguageSelect from '@/components/features/settings/LanguageSelect.vue'
import SettingRow from '@/components/common/SettingRow.vue'
import ToggleButton from '@/components/common/ToggleButton.vue'
import { ILanguage, SETTINGS } from '@/ts'
import { useOnboardingStore } from '@/store/onboarding'
import { useTranslateStore } from '@/store/translate'
import { useSettingStore } from '@/store/setting'
import { useI18n } from '@/plugins/i18n'

const { translate } = useI18n()
const settingStore = useSettingStore()
const translateStore = useTranslateStore()
const onboardingStore = useOnboardingStore()

const languages = computed(() => translateStore.getLanguages)

const chosen = (key: typeof SETTINGS.SOURCE_LANGUAGES | typeof SETTINGS.TARGET_LANGUAGES) =>
    computed({
        get: (): ILanguage[] => (settingStore.getSetting(key) as ILanguage[]) ?? [],
        set: (value: ILanguage[]) => {
            settingStore.updateSetting(key, value, true, true)
        }
    })

const sourceLanguages = chosen(SETTINGS.SOURCE_LANGUAGES)
const targetLanguages = chosen(SETTINGS.TARGET_LANGUAGES)

const autoMode = computed({
    get: (): string =>
        settingStore.getSetting(SETTINGS.SOURCE_LANGUAGE_MODE) === 'auto' ? 'true' : 'false',
    set: (value: string) => {
        settingStore.updateSetting(
            SETTINGS.SOURCE_LANGUAGE_MODE,
            value === 'true' ? 'auto' : 'manual',
            true
        )
    }
})

/** What the provider can translate into, from the chosen sources or from any language. */
const targetOptions = computed(() => {
    const sources = autoMode.value === 'true' ? languages.value : sourceLanguages.value
    const codes = new Set(
        sources.flatMap(
            (source) => languages.value.find((lang) => lang.code === source.code)?.targets ?? []
        )
    )
    return languages.value.filter((language) => codes.has(language.code))
})

onMounted(() => {
    translateStore.setLanguages()
    // Auto is the easier start, but only a first setup may change the choice.
    if (onboardingStore.firstRun && !onboardingStore.autoModeOffered) {
        onboardingStore.autoModeOffered = true
        if (sourceLanguages.value.length === 0) autoMode.value = 'true'
    }
})
</script>
