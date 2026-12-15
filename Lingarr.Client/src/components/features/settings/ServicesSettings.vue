<template>
    <CardComponent :title="translate('settings.services.title')">
        <template #description>
            {{ translate('settings.services.description') }}
        </template>
        <template #content>
            <SaveNotification ref="saveNotification" />
            <div class="flex flex-col space-y-2">
                <span class="font-semibold">
                    {{ translate('settings.services.serviceSelect') }}
                </span>
                <SelectComponent v-model:selected="serviceType" :options="serviceOptions" />
                <component
                    :is="serviceConfigComponent"
                    v-if="serviceConfigComponent"
                    @save="saveNotification?.show()" />

                <ChutesUsageCard v-if="serviceType === SERVICE_TYPE.CHUTES" />
                <NanoGptUsageCard v-if="serviceType === SERVICE_TYPE.NANOGPT" />
                <CrofAiUsageCard v-if="serviceType === SERVICE_TYPE.CROFAI" />

                <TokenUsageCard v-if="tokenUsageService" :service="tokenUsageService" />
            </div>

            <SourceAndTarget @save="saveNotification?.show()" />

            <button
                type="button"
                class="border-field text-primary-content hover:bg-accent/20 mt-4 cursor-pointer rounded-md border px-3 py-1.5 text-sm"
                @click="router.push({ query: { try: '1' } })">
                {{ translate('tryIt.open') }}
            </button>
        </template>
    </CardComponent>
</template>

<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRouter } from 'vue-router'
import { useSettingStore } from '@/store/setting'
import { SETTINGS, SERVICE_TYPE } from '@/ts'
import CardComponent from '@/components/common/CardComponent.vue'
import SelectComponent from '@/components/common/SelectComponent.vue'
import SaveNotification from '@/components/common/SaveNotification.vue'
import LibreTranslateConfig from '@/components/features/settings/services/LibreTranslateConfig.vue'
import DeepLConfig from '@/components/features/settings/services/DeepLConfig.vue'
import FreeServiceConfig from '@/components/features/settings/services/FreeServiceConfig.vue'
import AnthropicConfig from '@/components/features/settings/services/AnthropicConfig.vue'
import OpenAiConfig from '@/components/features/settings/services/OpenAiConfig.vue'
import LocalAiConfig from '@/components/features/settings/services/LocalAiConfig.vue'
import GeminiConfig from '@/components/features/settings/services/GeminiConfig.vue'
import DeepSeekConfig from '@/components/features/settings/services/DeepSeekConfig.vue'
import NanoGptConfig from '@/components/features/settings/services/NanoGptConfig.vue'
import SourceAndTarget from '@/components/features/settings/SourceAndTarget.vue'
import ChutesConfig from '@/components/features/settings/services/ChutesConfig.vue'
import ChutesUsageCard from '@/components/features/settings/ChutesUsageCard.vue'
import NanoGptUsageCard from '@/components/features/settings/NanoGptUsageCard.vue'
import CrofAiConfig from '@/components/features/settings/services/CrofAiConfig.vue'
import CrofAiUsageCard from '@/components/features/settings/CrofAiUsageCard.vue'
import TokenUsageCard from '@/components/features/settings/TokenUsageCard.vue'

const saveNotification = ref<InstanceType<typeof SaveNotification> | null>(null)
const settingsStore = useSettingStore()
const router = useRouter()

const serviceType = computed({
    get: () => settingsStore.getSetting(SETTINGS.SERVICE_TYPE) as string,
    set: (newValue: string) => {
        settingsStore.updateSetting(SETTINGS.SERVICE_TYPE, newValue, true)
        saveNotification.value?.show()
    }
})

const serviceOptions = [
    { value: SERVICE_TYPE.ANTHROPIC, label: 'Anthropic' },
    { value: SERVICE_TYPE.BING, label: 'Bing' },
    { value: SERVICE_TYPE.DEEPL, label: 'DeepL' },
    { value: SERVICE_TYPE.DEEPSEEK, label: 'DeepSeek' },
    { value: SERVICE_TYPE.CROFAI, label: 'CrofAI' },
    { value: SERVICE_TYPE.GEMINI, label: 'Gemini' },
    { value: SERVICE_TYPE.GOOGLE, label: 'Google' },
    { value: SERVICE_TYPE.LIBRETRANSLATE, label: 'LibreTranslate' },
    { value: SERVICE_TYPE.LOCALAI, label: 'Local AI (Custom)' },
    { value: SERVICE_TYPE.MICROSOFT, label: 'Microsoft' },
    { value: SERVICE_TYPE.NANOGPT, label: 'NanoGPT' },
    { value: SERVICE_TYPE.OPENAI, label: 'OpenAI' },
    { value: SERVICE_TYPE.CHUTES, label: 'Chutes.ai' },
    { value: SERVICE_TYPE.YANDEX, label: 'Yandex' }
]

const serviceConfigComponent = computed(() => {
    switch (serviceType.value) {
        case SERVICE_TYPE.LIBRETRANSLATE:
            return LibreTranslateConfig
        case SERVICE_TYPE.OPENAI:
            return OpenAiConfig
        case SERVICE_TYPE.ANTHROPIC:
            return AnthropicConfig
        case SERVICE_TYPE.LOCALAI:
            return LocalAiConfig
        case SERVICE_TYPE.DEEPL:
            return DeepLConfig
        case SERVICE_TYPE.GEMINI:
            return GeminiConfig
        case SERVICE_TYPE.DEEPSEEK:
            return DeepSeekConfig
        case SERVICE_TYPE.CHUTES:
            return ChutesConfig
        case SERVICE_TYPE.CROFAI:
            return CrofAiConfig
        case SERVICE_TYPE.NANOGPT:
            return NanoGptConfig
        case SERVICE_TYPE.GOOGLE:
        case SERVICE_TYPE.BING:
        case SERVICE_TYPE.MICROSOFT:
        case SERVICE_TYPE.YANDEX:
            return FreeServiceConfig
        default:
            return null
    }
})

const tokenLimitServices = [
    SERVICE_TYPE.OPENAI,
    SERVICE_TYPE.ANTHROPIC,
    SERVICE_TYPE.GEMINI,
    SERVICE_TYPE.DEEPSEEK,
    SERVICE_TYPE.CROFAI
] as const

type TokenUsageService = (typeof tokenLimitServices)[number] | typeof SERVICE_TYPE.LOCALAI

const showTokenUsageCard = computed(() => {
    if (tokenLimitServices.includes(serviceType.value as (typeof tokenLimitServices)[number])) {
        return true
    }
    if (serviceType.value === SERVICE_TYPE.LOCALAI) {
        return settingsStore.getSetting('localai_token_limit_enabled') === 'true'
    }
    return false
})

const tokenUsageService = computed<TokenUsageService | null>(() => {
    if (!showTokenUsageCard.value) {
        return null
    }

    if (serviceType.value === SERVICE_TYPE.LOCALAI) {
        return SERVICE_TYPE.LOCALAI
    }

    if (tokenLimitServices.includes(serviceType.value as (typeof tokenLimitServices)[number])) {
        return serviceType.value as (typeof tokenLimitServices)[number]
    }

    return null
})
</script>
