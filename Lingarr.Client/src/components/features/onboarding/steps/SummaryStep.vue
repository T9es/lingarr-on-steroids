<template>
    <ul>
        <li
            v-for="row in rows"
            :key="row.step"
            class="border-secondary/40 flex items-start gap-3 border-b py-3 last:border-b-0">
            <span class="mt-1.5 h-2 w-2 shrink-0 rounded-full" :class="row.dot"></span>
            <div class="min-w-0 flex-1">
                <p class="text-primary-content text-sm font-semibold">{{ row.label }}</p>
                <p class="text-secondary-content text-sm break-words">{{ row.value }}</p>
            </div>
            <button
                type="button"
                class="text-accent shrink-0 cursor-pointer text-sm underline"
                @click="onboardingStore.goToStep(row.step)">
                {{ translate('onboarding.summary.change') }}
            </button>
        </li>
    </ul>
</template>

<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import services from '@/services'
import { useOnboardingStore } from '@/store/onboarding'
import { useSettingStore } from '@/store/setting'
import { useI18n } from '@/plugins/i18n'
import { type ILanguage, type IMediaAccess, type ISettings, SETTINGS } from '@/ts'
import { ARR_TYPES, INSTANCE_SETTINGS, isCompleteInstance } from '@/utils/instances'

const GOOD = 'bg-green-500'
const WARN = 'bg-yellow-500'
const OFF = 'bg-secondary-content/50'

const { translate } = useI18n()
const onboardingStore = useOnboardingStore()
const settingStore = useSettingStore()
const access = ref<IMediaAccess | null>(null)

const stepOf = (id: string) => onboardingStore.steps.findIndex((step) => step.id === id)
const isOn = (key: keyof ISettings) => settingStore.getSetting(key) === 'true'
const onOff = (key: keyof ISettings) => translate(isOn(key) ? 'common.enabled' : 'common.disabled')
const names = (key: keyof ISettings) =>
    ((settingStore.getSetting(key) as ILanguage[]) ?? [])
        .map((language) => language.name)
        .join(', ')

const connections = computed(() => {
    const found = ARR_TYPES.map((type) => {
        const count = onboardingStore.instances.filter(
            (item) => item.type === type && isCompleteInstance(item.instance)
        ).length
        return count ? `${INSTANCE_SETTINGS[type].name}: ${count}` : null
    }).filter(Boolean)
    return found.length
        ? { value: found.join(' · '), dot: GOOD }
        : { value: translate('onboarding.summary.noConnections'), dot: WARN }
})

const files = computed(() => {
    if (!access.value) return { value: translate('common.loading'), dot: OFF }
    const both = [access.value.movies, access.value.episodes]
    const count = both.reduce((sum, summary) => sum + summary.items, 0)
    if (count === 0) return { value: translate('onboarding.summary.noFiles'), dot: WARN }
    const broken = both.some(
        (summary) => summary.unreadableFolders > 0 || summary.canWrite === false
    )
    return broken
        ? { value: translate('onboarding.summary.filesBroken'), dot: 'bg-red-500' }
        : { value: translate('onboarding.files.ok', { count }), dot: GOOD }
})

const provider = computed(() => {
    const service = settingStore.getSetting(SETTINGS.SERVICE_TYPE) as string
    const name = translate(`services.serviceNames.${service}`)
    const test = onboardingStore.providerTest
    let state = { key: 'onboarding.summary.untested', dot: WARN }
    if (test) {
        state = test.ok
            ? { key: 'onboarding.summary.tested', dot: GOOD }
            : { key: 'onboarding.summary.testFailed', dot: 'bg-red-500' }
    }
    return { value: `${name} · ${translate(state.key)}`, dot: state.dot }
})

const languages = computed(() => {
    const auto = settingStore.getSetting(SETTINGS.SOURCE_LANGUAGE_MODE) === 'auto'
    const source = auto
        ? translate('settings.translate.sourceLanguageModeAuto')
        : names(SETTINGS.SOURCE_LANGUAGES)
    const target = names(SETTINGS.TARGET_LANGUAGES)
    return { value: `${source} → ${target || '?'}`, dot: target ? GOOD : WARN }
})

const rows = computed(() => [
    {
        step: stepOf('media'),
        label: translate('onboarding.steps.media.title'),
        ...connections.value
    },
    { step: stepOf('files'), label: translate('onboarding.steps.files.title'), ...files.value },
    {
        step: stepOf('provider'),
        label: translate('onboarding.steps.provider.title'),
        ...provider.value
    },
    {
        step: stepOf('languages'),
        label: translate('onboarding.steps.languages.title'),
        ...languages.value
    },
    {
        step: stepOf('output'),
        label: translate('onboarding.steps.output.title'),
        value: `${translate('settings.subtitle.option.tagging.label')}: ${onOff(SETTINGS.USE_SUBTITLE_TAGGING)} · OCR: ${onOff(SETTINGS.SUBTITLE_OCR_ENABLED)}`,
        dot: GOOD
    },
    {
        step: stepOf('automation'),
        label: translate('onboarding.steps.automation.title'),
        value: onOff(SETTINGS.AUTOMATION_ENABLED),
        dot: isOn(SETTINGS.AUTOMATION_ENABLED) ? GOOD : OFF
    }
])

onMounted(async () => {
    access.value = await services.media.access().catch(() => null)
})
</script>
