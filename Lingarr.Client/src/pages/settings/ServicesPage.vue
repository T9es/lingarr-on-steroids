<template>
    <div class="p-4">
        <div class="bg-secondary border-field rounded-lg border p-4 md:p-6">
            <div
                class="border-field mb-5 flex flex-wrap items-start justify-between gap-3 border-b pb-4">
                <div class="min-w-0">
                    <h2 class="text-primary-content text-lg font-semibold">
                        {{ translate('settings.services.title') }}
                    </h2>
                    <p class="text-secondary-content mt-0.5 text-sm">
                        {{ translate('settings.services.description') }}
                    </p>
                </div>
                <button
                    type="button"
                    class="border-accent bg-accent/20 text-primary-content hover:bg-accent/35 focus-visible:ring-accent inline-flex shrink-0 cursor-pointer items-center gap-1.5 rounded-md border px-3 py-1.5 text-sm transition-colors focus-visible:ring-2 focus-visible:outline-hidden"
                    @click="openTryIt">
                    <TestIcon class="size-4" aria-hidden="true" />
                    <span>{{ translate('tryIt.open') }}</span>
                </button>
            </div>

            <div class="flex flex-col gap-5 md:flex-row md:gap-8">
                <nav
                    class="flex shrink-0 flex-wrap gap-1.5 md:w-48 md:flex-col md:flex-nowrap md:gap-1"
                    :aria-label="translate('settings.services.title')">
                    <button
                        v-for="item in visibleSections"
                        :key="item.key"
                        type="button"
                        class="focus-visible:ring-accent cursor-pointer rounded-md px-3 py-2 text-left text-sm whitespace-nowrap transition-colors focus-visible:ring-2 focus-visible:outline-hidden"
                        :class="
                            section === item.key
                                ? 'bg-accent/20 text-primary-content font-semibold'
                                : 'text-secondary-content hover:bg-accent/10 hover:text-primary-content'
                        "
                        :aria-current="section === item.key ? 'page' : undefined"
                        @click="selectSection(item.key)">
                        {{ item.label }}
                    </button>
                </nav>

                <div class="max-w-3xl min-w-0 flex-1">
                    <ServicesSettings v-if="section === 'provider'" />
                    <PromptSettings v-else-if="isAiService && section === 'prompts'" />
                    <TranslationSettings v-else-if="isAiService && section === 'requests'" />
                    <CustomAiParameters v-else-if="isAiService && section === 'custom'" />
                </div>
            </div>
        </div>

        <TryItDrawer v-if="route.query.try !== undefined" @close="closeTryIt" />
    </div>
</template>

<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { SETTINGS, SERVICE_TYPE } from '@/ts'
import { useI18n } from '@/plugins/i18n'
import { useSettingStore } from '@/store/setting'
import TestIcon from '@/components/icons/TestIcon.vue'
import ServicesSettings from '@/components/features/settings/ServicesSettings.vue'
import CustomAiParameters from '@/components/features/settings/CustomAiParameters.vue'
import PromptSettings from '@/components/features/settings/PromptSettings.vue'
import TranslationSettings from '@/components/features/settings/TranslationSettings.vue'
import TryItDrawer from '@/components/features/try-it/TryItDrawer.vue'

type ServiceSection = 'provider' | 'prompts' | 'requests' | 'custom'

const VALID_SECTIONS: readonly ServiceSection[] = ['provider', 'prompts', 'requests', 'custom']

const AI_SERVICES: readonly string[] = [
    SERVICE_TYPE.ANTHROPIC,
    SERVICE_TYPE.DEEPSEEK,
    SERVICE_TYPE.GEMINI,
    SERVICE_TYPE.LOCALAI,
    SERVICE_TYPE.NANOGPT,
    SERVICE_TYPE.OPENAI,
    SERVICE_TYPE.CHUTES,
    SERVICE_TYPE.CROFAI
]

const { translate } = useI18n()
const route = useRoute()
const router = useRouter()
const settingsStore = useSettingStore()

const parseSection = (value: unknown): ServiceSection | null => {
    const raw = Array.isArray(value) ? value[0] : value
    if (typeof raw === 'string' && VALID_SECTIONS.includes(raw as ServiceSection)) {
        return raw as ServiceSection
    }
    return null
}

const section = ref<ServiceSection>(parseSection(route.query.section) ?? 'provider')
const serviceType = computed(
    () => (settingsStore.getSetting(SETTINGS.SERVICE_TYPE) as string) ?? ''
)
const isAiService = computed(() => AI_SERVICES.includes(serviceType.value))

const visibleSections = computed<{ key: ServiceSection; label: string }[]>(() => {
    const items: { key: ServiceSection; label: string }[] = [
        { key: 'provider', label: translate('settings.services.sectionProvider') }
    ]
    if (isAiService.value) {
        items.push(
            { key: 'prompts', label: translate('settings.services.sectionPrompts') },
            { key: 'requests', label: translate('settings.services.sectionRequests') },
            { key: 'custom', label: translate('settings.services.sectionCustom') }
        )
    }
    return items
})

const selectSection = (key: ServiceSection) => {
    section.value = key
    const nextQuery = { ...route.query }
    if (key === 'provider') {
        delete nextQuery.section
    } else {
        nextQuery.section = key
    }
    router.replace({ query: nextQuery })
}

const openTryIt = () => {
    router.push({ query: { ...route.query, try: '1' } })
}

const closeTryIt = () => {
    const nextQuery = { ...route.query }
    delete nextQuery.try
    router.replace({ query: nextQuery })
}

watch(
    () => route.query.section,
    (querySection) => {
        const parsed = parseSection(querySection)
        if (parsed && (parsed === 'provider' || isAiService.value)) {
            section.value = parsed
        } else if (querySection === undefined) {
            section.value = 'provider'
        }
    }
)

watch(isAiService, (ai) => {
    if (!ai && serviceType.value !== '' && section.value !== 'provider') {
        section.value = 'provider'
    }
})
</script>
