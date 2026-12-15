<template>
    <div
        class="grid grid-flow-row auto-rows-max grid-cols-1 gap-4 p-4 xl:grid-cols-2 2xl:grid-cols-3">
        <ServicesSettings />
        <PromptSettings
            v-show="
                [
                    SERVICE_TYPE.ANTHROPIC,
                    SERVICE_TYPE.DEEPSEEK,
                    SERVICE_TYPE.GEMINI,
                    SERVICE_TYPE.LOCALAI,
                    SERVICE_TYPE.NANOGPT,
                    SERVICE_TYPE.OPENAI,
                    SERVICE_TYPE.CHUTES,
                    SERVICE_TYPE.CROFAI
                ].includes(
                    serviceType as
                        | 'openai'
                        | 'anthropic'
                        | 'localai'
                        | 'nanogpt'
                        | 'gemini'
                        | 'deepseek'
                        | 'chutes'
                        | 'crofai'
                )
            " />
        <TranslationSettings
            v-show="
                [
                    SERVICE_TYPE.ANTHROPIC,
                    SERVICE_TYPE.DEEPSEEK,
                    SERVICE_TYPE.GEMINI,
                    SERVICE_TYPE.LOCALAI,
                    SERVICE_TYPE.NANOGPT,
                    SERVICE_TYPE.OPENAI,
                    SERVICE_TYPE.CHUTES,
                    SERVICE_TYPE.CROFAI
                ].includes(
                    serviceType as
                        | 'openai'
                        | 'anthropic'
                        | 'localai'
                        | 'nanogpt'
                        | 'gemini'
                        | 'deepseek'
                        | 'chutes'
                        | 'crofai'
                )
            " />
        <CustomAiParameters
            v-show="
                [
                    SERVICE_TYPE.ANTHROPIC,
                    SERVICE_TYPE.DEEPSEEK,
                    SERVICE_TYPE.GEMINI,
                    SERVICE_TYPE.LOCALAI,
                    SERVICE_TYPE.NANOGPT,
                    SERVICE_TYPE.OPENAI,
                    SERVICE_TYPE.CHUTES,
                    SERVICE_TYPE.CROFAI
                ].includes(
                    serviceType as
                        | 'openai'
                        | 'anthropic'
                        | 'localai'
                        | 'nanogpt'
                        | 'gemini'
                        | 'deepseek'
                        | 'chutes'
                        | 'crofai'
                )
            " />
        <TryItDrawer
            v-if="route.query.try !== undefined"
            @close="router.replace({ query: {} })" />
    </div>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { SETTINGS, SERVICE_TYPE } from '@/ts'
import { useSettingStore } from '@/store/setting'
import ServicesSettings from '@/components/features/settings/ServicesSettings.vue'
import CustomAiParameters from '@/components/features/settings/CustomAiParameters.vue'
import PromptSettings from '@/components/features/settings/PromptSettings.vue'
import TranslationSettings from '@/components/features/settings/TranslationSettings.vue'
import TryItDrawer from '@/components/features/try-it/TryItDrawer.vue'

const route = useRoute()
const router = useRouter()
const settingsStore = useSettingStore()

const serviceType = computed(() => settingsStore.getSetting(SETTINGS.SERVICE_TYPE))
</script>
