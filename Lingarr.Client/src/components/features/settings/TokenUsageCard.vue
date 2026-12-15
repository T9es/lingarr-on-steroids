<template>
    <div class="border-field bg-primary/60 flex flex-col rounded-md border p-4">
        <div class="flex items-start justify-between gap-2">
            <div class="min-w-0 flex-1">
                <p class="text-primary-content text-sm font-semibold">
                    {{ translate('settings.tokenUsage.title') }}
                </p>
                <p class="text-secondary-content mt-0.5 text-xs">
                    {{ translate('settings.tokenUsage.description') }}
                </p>
            </div>
            <button
                type="button"
                class="border-field text-secondary-content hover:bg-secondary hover:text-primary-content focus-visible:ring-accent shrink-0 cursor-pointer rounded-md border px-2.5 py-1 text-xs transition-colors focus-visible:ring-2 focus-visible:outline-hidden disabled:opacity-50"
                :disabled="loading"
                @click="loadUsage">
                {{ translate('settings.services.refreshUsage') }}
            </button>
        </div>

        <div class="mt-4">
            <div v-if="usage" class="flex justify-between gap-2 text-sm">
                <span class="text-secondary-content">
                    {{ translate('settings.tokenUsage.outputTokensToday') }}
                </span>
                <span class="text-primary-content font-semibold tabular-nums">
                    {{ formatNumber(usage.tokensUsedToday) }} /
                    {{
                        usage.tokenLimit
                            ? formatNumber(usage.tokenLimit)
                            : translate('settings.services.unlimited')
                    }}
                </span>
            </div>

            <div
                v-if="usage?.tokenLimit"
                class="border-field bg-secondary relative mt-2 h-2 overflow-hidden rounded-full border">
                <div
                    class="absolute top-0 left-0 h-full transition-all"
                    :style="{ width: Math.min(usage.percentUsed, 100) + '%' }"
                    :class="
                        usage.percentUsed >= 100
                            ? 'bg-danger'
                            : usage.percentUsed > 80
                              ? 'bg-warning'
                              : 'bg-accent'
                    " />
            </div>

            <div v-else-if="loading" class="text-secondary-content mt-2 text-xs">
                {{ translate('common.loading') }}
            </div>

            <div class="mt-4 grid gap-3 text-sm md:grid-cols-2">
                <InputComponent
                    v-model="tokenLimit"
                    :validation-type="'number'"
                    type="number"
                    :label="translate('settings.tokenUsage.dailyLimit')"
                    :placeholder="translate('settings.tokenUsage.unlimitedPlaceholder')"
                    class="w-full"
                    @blur="saveTokenLimit"
                    @keydown.enter.prevent="saveTokenLimit" />
                <InputComponent
                    v-model="resetTime"
                    :validation-type="'string'"
                    type="time"
                    :label="translate('settings.tokenUsage.resetTime')"
                    class="w-full"
                    @blur="saveResetTime"
                    @keydown.enter.prevent="saveResetTime" />
            </div>

            <div class="mt-2.5 flex flex-wrap gap-1.5">
                <button
                    v-for="preset in presets"
                    :key="preset.value"
                    type="button"
                    class="border-field bg-secondary text-secondary-content hover:text-primary-content hover:bg-tertiary cursor-pointer rounded border px-2 py-0.5 text-xs tabular-nums transition-colors"
                    @click="applyPreset(preset.value)">
                    {{ preset.label }}
                </button>
            </div>

            <p class="text-secondary-content mt-3 text-xs">
                {{ translate('settings.tokenUsage.pricingWarning') }}
            </p>
        </div>
    </div>
</template>

<script setup lang="ts">
import { onMounted, ref, computed } from 'vue'
import { useI18n } from '@/plugins/i18n'
import { useSettingStore } from '@/store/setting'
import type { ISettings } from '@/ts'
import type { TokenUsageResponse } from '@/ts/tokenUsage'
import InputComponent from '@/components/common/InputComponent.vue'
import services from '@/services'

const { translate } = useI18n()
const settingsStore = useSettingStore()

type TokenUsageService = 'openai' | 'anthropic' | 'gemini' | 'deepseek' | 'localai' | 'crofai'
type TokenLimitSettingKey =
    | 'openai_token_limit'
    | 'anthropic_token_limit'
    | 'gemini_token_limit'
    | 'deepseek_token_limit'
    | 'localai_token_limit'
    | 'crofai_token_limit'

const props = defineProps<{
    service: TokenUsageService
}>()

const usage = ref<TokenUsageResponse | null>(null)
const loading = ref(false)
const tokenLimit = ref('')
const resetTime = ref('00:00')

const presets = [
    { label: '500K', value: 500000 },
    { label: '5M', value: 5000000 },
    { label: '50M', value: 50000000 }
]

const tokenLimitSettingKey = computed<TokenLimitSettingKey>(() => {
    const keyMap: Record<TokenUsageService, TokenLimitSettingKey> = {
        openai: 'openai_token_limit',
        anthropic: 'anthropic_token_limit',
        gemini: 'gemini_token_limit',
        deepseek: 'deepseek_token_limit',
        localai: 'localai_token_limit',
        crofai: 'crofai_token_limit'
    }
    return keyMap[props.service]
})

onMounted(async () => {
    await loadUsage()
    const storedTokenLimit = settingsStore.getSetting(tokenLimitSettingKey.value as keyof ISettings)
    const storedResetTime = settingsStore.getSetting('token_limit_reset_time')

    tokenLimit.value = typeof storedTokenLimit === 'string' ? storedTokenLimit : ''
    resetTime.value = typeof storedResetTime === 'string' ? storedResetTime : '00:00'
})

const loadUsage = async () => {
    loading.value = true
    try {
        usage.value = await services.tokenUsage.getUsage<TokenUsageResponse>(props.service)
    } catch (error) {
        console.error('Failed to load token usage', error)
    } finally {
        loading.value = false
    }
}

const saveTokenLimit = async () => {
    await settingsStore.updateSetting(
        tokenLimitSettingKey.value as keyof ISettings,
        tokenLimit.value,
        true
    )
    await loadUsage()
}

const saveResetTime = async () => {
    await settingsStore.updateSetting('token_limit_reset_time', resetTime.value, true)
}

const applyPreset = (value: number) => {
    tokenLimit.value = value.toString()
    void saveTokenLimit()
}

const formatNumber = (num: number): string => new Intl.NumberFormat().format(num)
</script>
