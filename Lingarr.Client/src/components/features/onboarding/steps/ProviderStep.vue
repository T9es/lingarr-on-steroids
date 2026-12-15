<template>
    <div class="space-y-5">
        <ServiceStep />

        <div ref="configRef" class="space-y-4">
            <ServiceConfigStep v-if="serviceType" />

            <div v-if="serviceType" class="flex flex-wrap items-center gap-3">
                <button
                    type="button"
                    class="bg-accent text-accent-content cursor-pointer rounded-md px-4 py-2 text-sm font-medium disabled:cursor-not-allowed disabled:opacity-60"
                    :disabled="testing"
                    @click="test">
                    {{
                        translate(
                            testing ? 'onboarding.provider.testing' : 'onboarding.provider.test'
                        )
                    }}
                </button>
                <p
                    v-if="onboardingStore.providerTest"
                    role="status"
                    class="min-w-0 flex-1 basis-60 text-sm break-words"
                    :class="onboardingStore.providerTest.ok ? 'text-green-500' : 'text-red-500'">
                    {{ onboardingStore.providerTest.text }}
                </p>
            </div>
        </div>
    </div>
</template>

<script setup lang="ts">
import { computed, nextTick, ref, watch } from 'vue'
import services from '@/services'
import { useOnboardingStore } from '@/store/onboarding'
import { useSettingStore } from '@/store/setting'
import { useI18n } from '@/plugins/i18n'
import { type ILanguage, SETTINGS } from '@/ts'
import { apiErrorMessage } from '@/utils/apiError'
import ServiceStep from '@/components/features/onboarding/steps/ServiceStep.vue'
import ServiceConfigStep from '@/components/features/onboarding/steps/ServiceConfigStep.vue'

// Languages are chosen on the next step, so the test uses a fixed sentence and pair.
const TEST_LINE = 'Good morning, how are you today?'

const { translate, locale } = useI18n()
const onboardingStore = useOnboardingStore()
const settingStore = useSettingStore()
const testing = ref(false)
const configRef = ref<HTMLElement | null>(null)

const serviceType = computed(() => settingStore.getSetting(SETTINGS.SERVICE_TYPE) as string)

watch(serviceType, async () => {
    await nextTick()
    configRef.value?.scrollIntoView({ behavior: 'smooth', block: 'nearest' })
})

// A result only speaks for the settings it was run with.
settingStore.$onAction(({ name }) => {
    if (name === 'updateSetting') onboardingStore.providerTest = null
})

// A self-hosted server may have only a few languages loaded, so pick one it offers.
const testTarget = async () => {
    const preferred = locale.value === 'en' ? 'es' : locale.value
    const languages = await services.translate.getLanguages<ILanguage[]>()
    const offered = languages.find((language) => language.code === 'en')?.targets ?? []
    if (offered.includes(preferred)) return preferred
    return offered.find((code) => code !== 'en') ?? preferred
}

const test = async () => {
    testing.value = true
    onboardingStore.providerTest = null
    try {
        const target = await testTarget()
        const translated = await services.translate.translateLine(TEST_LINE, 'en', target)
        onboardingStore.providerTest = { ok: true, text: `${TEST_LINE} → ${translated}` }
    } catch (failure) {
        onboardingStore.providerTest = {
            ok: false,
            text: apiErrorMessage(failure, translate('onboarding.provider.noAnswer'))
        }
    } finally {
        testing.value = false
    }
}
</script>
