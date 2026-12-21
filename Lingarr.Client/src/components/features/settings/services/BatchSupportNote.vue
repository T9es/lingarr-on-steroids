<template>
    <!-- The setup wizard covers the page this links to, so the note waits until it is closed. -->
    <p v-if="!onboardingStore.isActive" class="text-secondary-content text-sm leading-6">
        {{ translate('settings.services.batchSupportAvailable') }}
        <router-link
            :to="{ name: 'services-settings', query: { section: 'requests' } }"
            class="text-accent underline transition hover:brightness-125">
            {{ translate('settings.services.batchSupportLink') }}
        </router-link>
    </p>
</template>

<script setup lang="ts">
import { useOnboardingStore } from '@/store/onboarding'
import { useI18n } from '@/plugins/i18n'

const { translate } = useI18n()
const onboardingStore = useOnboardingStore()
</script>
