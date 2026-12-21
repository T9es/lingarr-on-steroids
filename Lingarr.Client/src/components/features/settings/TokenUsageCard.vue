<template>
    <div class="border-field bg-primary/60 flex flex-col gap-4 rounded-md border p-4">
        <SaveNotification ref="saveNotification" />

        <header class="flex items-start justify-between gap-3">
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
                @click="refresh">
                {{ translate('settings.services.refreshUsage') }}
            </button>
        </header>

        <section>
            <div class="flex items-baseline justify-between gap-2 text-sm">
                <span class="text-secondary-content">
                    {{ translate('settings.tokenUsage.outputTokensToday') }}
                </span>
                <span v-if="usage" class="text-primary-content font-semibold tabular-nums">
                    {{ formatNumber(usage.tokensUsedToday) }}
                    <span class="text-secondary-content font-normal">/ {{ limitLabel }}</span>
                </span>
                <span v-else class="text-secondary-content text-xs">
                    {{ translate('common.loading') }}
                </span>
            </div>

            <div
                v-if="hasLimit"
                class="border-field bg-secondary relative mt-2 h-2 overflow-hidden rounded-full border"
                role="progressbar"
                :aria-valuenow="Math.round(percentUsed)"
                aria-valuemin="0"
                aria-valuemax="100">
                <div
                    class="absolute top-0 left-0 h-full transition-all"
                    :class="meterClass"
                    :style="{ width: Math.min(percentUsed, 100) + '%' }" />
            </div>

            <p v-if="resetSummary" class="text-secondary-content mt-2 text-xs">
                {{ resetSummary }}
            </p>
        </section>

        <div
            v-if="limitReached"
            role="status"
            class="border-danger/40 bg-danger-soft text-danger rounded-md border p-3 text-sm">
            <p class="font-semibold">{{ translate('settings.tokenUsage.limitReachedTitle') }}</p>
            <p class="mt-0.5">
                {{
                    translate('settings.tokenUsage.limitReachedBody', {
                        time: resetLocal,
                        relative: resetRelative
                    })
                }}
            </p>
        </div>

        <form class="border-field space-y-4 border-t pt-4" @submit.prevent="save">
            <div class="grid gap-4 text-sm md:grid-cols-2">
                <div>
                    <InputComponent
                        :id="`token-limit-${service}`"
                        v-model="limitDraft"
                        :validation-type="'number'"
                        type="number"
                        :label="translate('settings.tokenUsage.dailyLimit')"
                        :placeholder="translate('settings.tokenUsage.unlimitedPlaceholder')"
                        class="w-full" />
                    <div class="mt-2 flex flex-wrap gap-1.5">
                        <button
                            v-for="preset in presets"
                            :key="preset.label"
                            type="button"
                            class="focus-visible:ring-accent cursor-pointer rounded border px-2 py-0.5 text-xs tabular-nums transition-colors focus-visible:ring-2 focus-visible:outline-hidden"
                            :class="
                                limitDraft === preset.value
                                    ? 'border-accent bg-accent/20 text-primary-content'
                                    : 'border-field bg-secondary text-secondary-content hover:text-primary-content hover:bg-tertiary'
                            "
                            :aria-pressed="limitDraft === preset.value"
                            @click="limitDraft = preset.value">
                            {{ preset.label }}
                        </button>
                    </div>
                    <p v-if="!limitValid" class="text-danger mt-1 text-xs" role="alert">
                        {{ translate('settings.tokenUsage.invalidLimit') }}
                    </p>
                </div>

                <div>
                    <InputComponent
                        :id="`token-reset-time-${service}`"
                        v-model="resetDraft"
                        :validation-type="'string'"
                        type="time"
                        :label="translate('settings.tokenUsage.resetTime')"
                        class="w-full" />
                    <p v-if="resetValid" class="text-secondary-content mt-1 text-xs">
                        {{
                            translate('settings.tokenUsage.resetTimeLocal', {
                                time: draftResetLocal
                            })
                        }}
                    </p>
                    <p v-else class="text-danger mt-1 text-xs" role="alert">
                        {{ translate('settings.tokenUsage.invalidResetTime') }}
                    </p>
                </div>
            </div>

            <div v-if="dirty" class="flex flex-wrap items-center gap-3">
                <span class="text-secondary-content text-sm">
                    {{ translate('common.unsavedChanges') }}
                </span>
                <button
                    type="button"
                    class="text-primary-content hover:bg-accent/20 border-field cursor-pointer rounded-md border px-4 py-2 text-sm transition-colors"
                    @click="discard">
                    {{ translate('common.discard') }}
                </button>
                <button
                    type="submit"
                    :disabled="!canSave"
                    class="bg-accent text-accent-content cursor-pointer rounded-md px-4 py-2 text-sm font-medium hover:brightness-110 disabled:cursor-not-allowed disabled:opacity-50">
                    {{ isSaving ? translate('common.saving') : translate('common.saveChanges') }}
                </button>
            </div>
            <p v-if="saveError" class="text-danger text-sm" role="alert">{{ saveError }}</p>

            <p class="text-secondary-content text-xs">
                {{ translate('settings.tokenUsage.overshootNote') }}
                {{ translate('settings.tokenUsage.pricingWarning') }}
            </p>
        </form>
    </div>
</template>

<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { useI18n } from '@/plugins/i18n'
import { useSettingStore } from '@/store/setting'
import type { ISettings } from '@/ts'
import type { TokenUsageResponse } from '@/ts/tokenUsage'
import { formatRelativeTime } from '@/utils/date'
import InputComponent from '@/components/common/InputComponent.vue'
import SaveNotification from '@/components/common/SaveNotification.vue'
import services from '@/services'

type TokenUsageService = 'openai' | 'anthropic' | 'gemini' | 'deepseek' | 'localai'
type TokenLimitSettingKey =
    | 'openai_token_limit'
    | 'anthropic_token_limit'
    | 'gemini_token_limit'
    | 'deepseek_token_limit'
    | 'localai_token_limit'

const LIMIT_KEY_BY_SERVICE: Record<TokenUsageService, TokenLimitSettingKey> = {
    openai: 'openai_token_limit',
    anthropic: 'anthropic_token_limit',
    gemini: 'gemini_token_limit',
    deepseek: 'deepseek_token_limit',
    localai: 'localai_token_limit'
}
const DEFAULT_RESET_TIME = '00:00'
const RESET_TIME_PATTERN = /^([01]\d|2[0-3]):[0-5]\d$/
const WARNING_PERCENT = 80
const LIVE_REFRESH_MS = 30_000

const props = defineProps<{
    service: TokenUsageService
}>()

const { translate } = useI18n()
const settingsStore = useSettingStore()

const saveNotification = ref<InstanceType<typeof SaveNotification> | null>(null)
const usage = ref<TokenUsageResponse | null>(null)
const loading = ref(false)
const isSaving = ref(false)
const saveError = ref('')
const now = ref(Date.now())

// What is stored, and what the form currently shows. Saving moves the draft into "saved".
const savedLimit = ref('')
const savedResetTime = ref(DEFAULT_RESET_TIME)
const limitDraft = ref('')
const resetDraft = ref(DEFAULT_RESET_TIME)

const presets = computed(() => [
    { label: translate('settings.tokenUsage.noLimit'), value: '' },
    { label: '500K', value: '500000' },
    { label: '5M', value: '5000000' },
    { label: '50M', value: '50000000' }
])

const limitKey = computed(() => LIMIT_KEY_BY_SERVICE[props.service])

const limit = computed(() => usage.value?.tokenLimit ?? null)
const hasLimit = computed(() => limit.value !== null && limit.value > 0)
const percentUsed = computed(() => usage.value?.percentUsed ?? 0)
const limitReached = computed(() => hasLimit.value && percentUsed.value >= 100)
const limitLabel = computed(() =>
    hasLimit.value ? formatNumber(limit.value ?? 0) : translate('settings.services.unlimited')
)

const meterClass = computed(() => {
    if (limitReached.value) return 'bg-danger'
    if (percentUsed.value > WARNING_PERCENT) return 'bg-warning'
    return 'bg-accent'
})

const resetLocal = computed(() => {
    if (!usage.value?.resetAt) return ''
    return formatClock(new Date(usage.value.resetAt))
})
const resetRelative = computed(() => {
    if (!usage.value?.resetAt) return ''
    void now.value // re-evaluated as time passes
    return formatRelativeTime(usage.value.resetAt)
})
const resetSummary = computed(() => {
    if (!usage.value?.resetAt) return ''
    return translate('settings.tokenUsage.resetsAt', {
        local: resetLocal.value,
        utc: usage.value.resetTimeSetting,
        relative: resetRelative.value
    })
})

const limitValid = computed(() => {
    if (limitDraft.value === '') return true
    const value = Number(limitDraft.value)
    return Number.isSafeInteger(value) && value > 0
})
const resetValid = computed(() => RESET_TIME_PATTERN.test(resetDraft.value))
const normalisedLimit = computed(() =>
    limitDraft.value === '' ? '' : String(Number(limitDraft.value))
)
const dirty = computed(
    () => normalisedLimit.value !== savedLimit.value || resetDraft.value !== savedResetTime.value
)
const canSave = computed(
    () => dirty.value && limitValid.value && resetValid.value && !isSaving.value
)
const draftResetLocal = computed(() => {
    const [hours, minutes] = resetDraft.value.split(':').map(Number)
    const moment = new Date()
    moment.setUTCHours(hours, minutes, 0, 0)
    return formatClock(moment)
})

let liveRefresh: ReturnType<typeof setInterval> | undefined

onMounted(async () => {
    await loadUsage()
    savedLimit.value = readStoredText(limitKey.value, '')
    savedResetTime.value = readStoredText('token_limit_reset_time', DEFAULT_RESET_TIME)
    limitDraft.value = savedLimit.value
    resetDraft.value = savedResetTime.value

    // Translation runs in the background, so keep the meter and the countdown moving.
    liveRefresh = setInterval(() => {
        now.value = Date.now()
        if (!dirty.value && !isSaving.value) void loadUsage()
    }, LIVE_REFRESH_MS)
})

onBeforeUnmount(() => clearInterval(liveRefresh))

const readStoredText = (key: keyof ISettings, fallback: string): string => {
    const stored = settingsStore.getSetting(key)
    return typeof stored === 'string' && stored !== '' ? stored : fallback
}

const loadUsage = async () => {
    try {
        usage.value = await services.tokenUsage.getUsage<TokenUsageResponse>(props.service)
    } catch (error) {
        console.error('Failed to load token usage', error)
    }
}

const refresh = async () => {
    loading.value = true
    await loadUsage()
    loading.value = false
}

const discard = () => {
    limitDraft.value = savedLimit.value
    resetDraft.value = savedResetTime.value
    saveError.value = ''
}

const save = async () => {
    if (!canSave.value) return

    isSaving.value = true
    saveError.value = ''
    try {
        if (normalisedLimit.value !== savedLimit.value) {
            await settingsStore.updateSetting(limitKey.value, normalisedLimit.value, true)
        }
        if (resetDraft.value !== savedResetTime.value) {
            await settingsStore.updateSetting('token_limit_reset_time', resetDraft.value, true)
        }
        savedLimit.value = normalisedLimit.value
        limitDraft.value = normalisedLimit.value
        savedResetTime.value = resetDraft.value
        await loadUsage()
        saveNotification.value?.show()
    } catch (error) {
        console.error('Failed to save token limit', error)
        saveError.value = translate('settings.tokenUsage.saveFailed')
    } finally {
        isSaving.value = false
    }
}

const formatNumber = (value: number): string => new Intl.NumberFormat().format(value)

const formatClock = (moment: Date): string =>
    moment.toLocaleTimeString(navigator.language, { hour: '2-digit', minute: '2-digit' })
</script>
