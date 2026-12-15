<template>
    <div
        v-if="onboardingStore.isActive"
        class="fixed inset-0 z-50 flex items-center justify-center bg-black/50 p-4 backdrop-blur-sm">
        <!-- Welcome Step: Small centered modal -->
        <div
            v-if="isWelcomeStep"
            class="bg-secondary flex w-full max-w-md flex-col overflow-hidden rounded-lg shadow-2xl">
            <div class="flex-1 overflow-y-auto p-8">
                <component :is="currentStepComponent" :key="currentStepData?.id" />
            </div>
        </div>

        <!-- Main Onboarding: Full-screen takeover -->
        <div
            v-else
            class="bg-secondary flex h-[95vh] w-full max-w-6xl flex-col overflow-x-hidden overflow-y-hidden rounded-lg shadow-2xl">
            <!-- Header with language selector, theme selector and skip button -->
            <header
                class="border-accent flex items-center justify-between gap-4 overflow-visible border-b px-4 py-4 sm:px-6 lg:px-8">
                <div class="relative flex items-center gap-3">
                    <!-- Language Selector -->
                    <LanguageSelect />

                    <!-- Theme Selector -->
                    <button
                        ref="themeButtonRef"
                        class="inline-flex h-10 w-10 cursor-pointer items-center justify-center"
                        @click="toggleThemeDropdown">
                        <ThemeIcon
                            class="text-secondary-content hover:text-primary-content h-5 w-5 cursor-pointer transition-colors" />
                    </button>
                    <Teleport to="body">
                        <transition
                            enter-active-class="transition ease-out duration-100"
                            enter-from-class="transform opacity-0 scale-95"
                            enter-to-class="transform opacity-100 scale-100"
                            leave-active-class="transition ease-in duration-75"
                            leave-from-class="transform opacity-100 scale-100"
                            leave-to-class="transform opacity-0 scale-95">
                            <div
                                v-if="isThemeDropdownOpen"
                                ref="themeDropdownRef"
                                class="border-accent bg-secondary fixed z-[100] mt-2 w-48 origin-top-right rounded-md border shadow-lg"
                                :style="{
                                    top: themeDropdownPosition.top + 'px',
                                    left: themeDropdownPosition.left + 'px'
                                }">
                                <div class="py-1" role="menu">
                                    <button
                                        v-for="theme in Object.values(THEMES)"
                                        :key="theme"
                                        class="hover:bg-secondary-focus text-secondary-content block w-full cursor-pointer px-4 py-2 text-left text-sm capitalize"
                                        @click="setTheme(theme)">
                                        {{ theme.replace('-', ' ') }}
                                    </button>
                                </div>
                            </div>
                        </transition>
                    </Teleport>
                </div>
                <button
                    type="button"
                    class="text-secondary-content hover:text-primary-content cursor-pointer text-sm transition-colors"
                    @click="onboardingStore.skip()">
                    {{ translate('onboarding.skipSetup') }}
                </button>
            </header>

            <!-- Progress indicator -->
            <div
                class="border-accent flex items-center justify-center gap-2 border-b px-4 py-4 sm:px-6 lg:px-8">
                <button
                    v-for="(step, index) in onboardingStore.steps"
                    :key="step.id"
                    class="h-2 w-2 rounded-full transition-all"
                    :class="[
                        index === onboardingStore.currentStep
                            ? 'bg-accent w-6'
                            : index < onboardingStore.currentStep
                              ? 'bg-accent/60'
                              : 'bg-secondary-content/30'
                    ]"
                    :title="translate(`onboarding.steps.${step.id}.title`)"
                    :aria-label="translate(`onboarding.steps.${step.id}.title`)"
                    @click="onboardingStore.goToStep(index)" />
            </div>

            <!-- Step content with transition -->
            <div
                class="min-h-0 flex-1 overflow-x-hidden overflow-y-auto px-4 py-5 sm:px-6 lg:px-8 lg:py-6">
                <transition name="slide-fade" mode="out-in">
                    <div v-if="currentStepData" :key="currentStepData.id" class="space-y-4">
                        <h2 class="text-primary-content text-xl font-bold">
                            {{ translate(`onboarding.steps.${currentStepData.id}.title`) }}
                        </h2>
                        <p class="text-secondary-content">
                            {{ translate(`onboarding.steps.${currentStepData.id}.description`) }}
                        </p>
                        <component :is="currentStepComponent" :key="currentStepData.id" />
                    </div>
                </transition>
            </div>

            <!-- Navigation buttons -->
            <footer
                class="border-accent flex flex-wrap items-center justify-between gap-3 border-t px-4 py-4 sm:px-6 lg:px-8">
                <button
                    type="button"
                    class="border-field text-secondary-content hover:bg-accent/10 cursor-pointer rounded-md border px-4 py-2 text-sm transition-colors"
                    @click="onboardingStore.previous()">
                    {{ translate('onboarding.back') }}
                </button>

                <p
                    v-if="onboardingStore.error !== null"
                    role="alert"
                    class="min-w-0 flex-1 basis-40 text-right text-sm text-red-500">
                    {{ onboardingStore.error || translate('onboarding.failed') }}
                </p>
                <p
                    v-else-if="onboardingStore.blocker"
                    role="status"
                    class="text-secondary-content min-w-0 flex-1 basis-40 text-right text-sm">
                    {{ translate(onboardingStore.blocker) }}
                </p>

                <button
                    v-if="!isLastStep"
                    type="button"
                    :class="['ml-auto', primaryClass]"
                    :disabled="onboardingStore.busy || !!onboardingStore.blocker"
                    @click="onboardingStore.next()">
                    {{ translate('onboarding.next') }}
                </button>
                <button
                    v-else
                    type="button"
                    :class="['ml-auto', primaryClass]"
                    :disabled="onboardingStore.busy"
                    @click="handleFinish">
                    {{
                        translate(
                            automationOn
                                ? 'onboarding.summary.startTranslating'
                                : 'onboarding.summary.finish'
                        )
                    }}
                </button>
            </footer>
        </div>
    </div>
</template>

<script setup lang="ts">
import { computed, defineAsyncComponent, onMounted, onUnmounted, ref, type Component } from 'vue'
import { useOnboardingStore } from '@/store/onboarding'
import { useInstanceStore } from '@/store/instance'
import { useSettingStore } from '@/store/setting'
import { useRouter } from 'vue-router'
import { SETTINGS, THEMES, type ITheme } from '@/ts'
import ThemeIcon from '@/components/icons/ThemeIcon.vue'
import LanguageSelect from '@/components/common/LanguageSelect.vue'
import { useI18n } from '@/plugins/i18n'

const { translate } = useI18n()
const onboardingStore = useOnboardingStore()
const instanceStore = useInstanceStore()
const settingStore = useSettingStore()
const router = useRouter()

// Theme dropdown state
const isThemeDropdownOpen = ref(false)
const themeDropdownPosition = ref({ top: 0, left: 0 })
const themeButtonRef = ref<HTMLElement | null>(null)

// Step component mapping
const stepComponents: Record<string, Component> = {
    WelcomeStep: defineAsyncComponent(() => import('./steps/WelcomeStep.vue')),
    MediaStep: defineAsyncComponent(() => import('./steps/MediaStep.vue')),
    FilesStep: defineAsyncComponent(() => import('./steps/FilesStep.vue')),
    ProviderStep: defineAsyncComponent(() => import('./steps/ProviderStep.vue')),
    LanguageStep: defineAsyncComponent(() => import('./steps/LanguageStep.vue')),
    OutputStep: defineAsyncComponent(() => import('./steps/OutputStep.vue')),
    AutomationStep: defineAsyncComponent(() => import('./steps/AutomationStep.vue')),
    SummaryStep: defineAsyncComponent(() => import('./steps/SummaryStep.vue'))
}

// Computed properties
const currentStepData = computed(() => onboardingStore.currentStepData)
const isLastStep = computed(() => onboardingStore.currentStep === onboardingStore.steps.length - 1)
const isWelcomeStep = computed(() => currentStepData.value?.component === 'WelcomeStep')

const currentStepComponent = computed(() => {
    const componentName = currentStepData.value?.component
    return componentName ? stepComponents[componentName] : null
})

const automationOn = computed(() => settingStore.getSetting(SETTINGS.AUTOMATION_ENABLED) === 'true')

const primaryClass =
    'bg-accent text-accent-content cursor-pointer rounded-md px-6 py-2 text-sm font-medium hover:brightness-110 disabled:cursor-not-allowed disabled:opacity-60'

// Theme dropdown methods
const toggleThemeDropdown = (event: MouseEvent) => {
    isThemeDropdownOpen.value = !isThemeDropdownOpen.value
    if (isThemeDropdownOpen.value) {
        const rect = (event.currentTarget as HTMLElement).getBoundingClientRect()
        themeDropdownPosition.value = {
            top: rect.bottom + window.scrollY,
            left: rect.left + window.scrollX
        }
    }
}

const setTheme = (theme: ITheme) => {
    instanceStore.storeTheme(theme)
    isThemeDropdownOpen.value = false
}

// Close dropdown when clicking outside
const handleClickOutside = (event: MouseEvent) => {
    if (themeButtonRef.value && !themeButtonRef.value.contains(event.target as Node)) {
        isThemeDropdownOpen.value = false
    }
}

onMounted(() => {
    document.addEventListener('click', handleClickOutside)
})

onUnmounted(() => {
    document.removeEventListener('click', handleClickOutside)
})

const handleFinish = async () => {
    const startsTranslating = automationOn.value
    if (await onboardingStore.finish()) {
        router.push(startsTranslating ? '/' : '/movies')
    }
}
</script>
