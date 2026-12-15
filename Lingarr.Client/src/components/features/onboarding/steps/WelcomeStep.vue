<template>
    <div class="flex flex-col items-center justify-center space-y-6 py-4 text-center">
        <div class="bg-accent/10 text-accent rounded-full p-4">
            <RocketIcon class="h-12 w-12" />
        </div>

        <div class="space-y-2">
            <h3 class="text-primary-content text-2xl font-bold">
                {{ translate('onboarding.steps.welcome.title') }}
            </h3>
            <p class="text-secondary-content max-w-md text-base">
                {{ translate('onboarding.steps.welcome.description') }}
            </p>
        </div>

        <div class="w-full space-y-3 text-left">
            <div class="flex items-center justify-between gap-3">
                <span class="text-primary-content text-sm font-medium">
                    {{ translate('common.changeLanguage') }}
                </span>
                <LanguageSelect />
            </div>
            <div>
                <span class="text-primary-content text-sm font-medium">
                    {{ translate('onboarding.welcome.theme') }}
                </span>
                <div class="mt-2 flex flex-wrap gap-2">
                    <button
                        v-for="theme in Object.values(THEMES)"
                        :key="theme"
                        type="button"
                        class="cursor-pointer rounded-md border px-2 py-1 text-xs capitalize"
                        :class="
                            instanceStore.theme === theme
                                ? 'border-accent bg-accent/20 text-primary-content'
                                : 'border-field text-secondary-content hover:bg-accent/10'
                        "
                        :aria-pressed="instanceStore.theme === theme"
                        @click="instanceStore.storeTheme(theme)">
                        {{ theme.replace('-', ' ') }}
                    </button>
                </div>
            </div>
        </div>

        <div class="flex w-full flex-col gap-3">
            <button
                type="button"
                class="bg-accent text-accent-content w-full cursor-pointer rounded-md px-8 py-3 text-base font-medium hover:brightness-110"
                @click="onboardingStore.next()">
                {{ translate('onboarding.welcome.startButton') }}
            </button>
            <button
                type="button"
                class="text-secondary-content hover:text-primary-content cursor-pointer text-sm"
                @click="onboardingStore.skip()">
                {{ translate('onboarding.welcome.skipButton') }}
            </button>
            <p v-if="onboardingStore.error !== null" role="alert" class="text-sm text-red-500">
                {{ onboardingStore.error || translate('onboarding.failed') }}
            </p>
        </div>
    </div>
</template>

<script setup lang="ts">
import { useOnboardingStore } from '@/store/onboarding'
import { useInstanceStore } from '@/store/instance'
import { useI18n } from '@/plugins/i18n'
import { THEMES } from '@/ts'
import LanguageSelect from '@/components/common/LanguageSelect.vue'
import RocketIcon from '@/components/icons/RocketIcon.vue'

const { translate } = useI18n()
const onboardingStore = useOnboardingStore()
const instanceStore = useInstanceStore()
</script>
