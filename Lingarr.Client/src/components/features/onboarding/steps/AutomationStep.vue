<template>
    <div class="space-y-5">
        <div>
            <SettingRow
                :label="translate('onboarding.automation.label')"
                :hint="translate('onboarding.automation.hint')">
                <ToggleButton
                    v-model="automation"
                    :aria-label="translate('onboarding.automation.label')" />
            </SettingRow>
            <template v-if="automation === 'true'">
                <SettingRow nested :label="translate('settings.automation.movieAgeThresholdLabel')">
                    <InputComponent
                        v-model="movieAge"
                        validation-type="number"
                        :aria-label="translate('settings.automation.movieAgeThresholdLabel')" />
                </SettingRow>
                <SettingRow nested :label="translate('settings.automation.showAgeThresholdLabel')">
                    <InputComponent
                        v-model="showAge"
                        validation-type="number"
                        :aria-label="translate('settings.automation.showAgeThresholdLabel')" />
                </SettingRow>
            </template>
        </div>

        <section v-if="webhooks.length" class="space-y-2">
            <h3 class="text-primary-content font-semibold">
                {{ translate('onboarding.automation.webhooks') }}
            </h3>
            <p class="text-secondary-content text-sm">
                {{ translate('onboarding.automation.webhooksHint') }}
            </p>
            <div
                v-for="webhook in webhooks"
                :key="webhook.url"
                class="flex flex-wrap items-center gap-2 rounded-md border py-2 pr-2 pl-3"
                :style="instanceTint(webhook.type)">
                <span class="text-primary-content text-sm font-medium">{{ webhook.name }}</span>
                <code class="text-primary-content min-w-0 flex-1 basis-60 truncate text-xs">
                    {{ webhook.url }}
                </code>
                <button
                    type="button"
                    class="border-field text-primary-content hover:bg-accent/20 cursor-pointer rounded-md border px-3 py-1 text-sm"
                    @click="copy(webhook.url)">
                    {{
                        translate(
                            copied === webhook.url
                                ? 'onboarding.instanceCard.copied'
                                : 'onboarding.instanceCard.copy'
                        )
                    }}
                </button>
            </div>
        </section>

        <p class="text-secondary-content text-sm">{{ translate('onboarding.automation.tasks') }}</p>
    </div>
</template>

<script setup lang="ts">
import { computed, ref } from 'vue'
import { useOnboardingStore } from '@/store/onboarding'
import { useSettingStore } from '@/store/setting'
import { useI18n } from '@/plugins/i18n'
import { type ISettings, SETTINGS } from '@/ts'
import { copyText } from '@/utils/clipboard'
import { instanceTint } from '@/utils/instanceBrand'
import { isCompleteInstance, webhookUrl } from '@/utils/instances'
import InputComponent from '@/components/common/InputComponent.vue'
import SettingRow from '@/components/common/SettingRow.vue'
import ToggleButton from '@/components/common/ToggleButton.vue'

const { translate } = useI18n()
const settingStore = useSettingStore()
const onboardingStore = useOnboardingStore()

const setting = (key: keyof ISettings, fallback: string) =>
    computed({
        get: (): string => (settingStore.getSetting(key) as string) ?? fallback,
        set: (value: string) => {
            settingStore.updateSetting(key, value, value !== '')
        }
    })

const automation = setting(SETTINGS.AUTOMATION_ENABLED, 'false')
const movieAge = setting(SETTINGS.MOVIE_AGE_THRESHOLD, '0')
const showAge = setting(SETTINGS.SHOW_AGE_THRESHOLD, '0')

const webhooks = computed(() =>
    onboardingStore.instances
        .filter((item) => isCompleteInstance(item.instance))
        .map((item) => ({
            type: item.type,
            name: item.instance.name,
            url: webhookUrl(item.type, item.instance.id)
        }))
)

const copied = ref('')
const copy = async (url: string) => {
    if (await copyText(url)) copied.value = url
}
</script>
