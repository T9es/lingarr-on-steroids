<template>
    <div
        class="relative grow select-none"
        role="progressbar"
        :aria-valuenow="clampedProgress"
        aria-valuemin="0"
        aria-valuemax="100"
        :aria-label="ariaLabel ?? translate('translations.progress')"
        :title="`${clampedProgress}%`">
        <div
            class="border-field bg-secondary h-2 w-full overflow-hidden rounded-full border select-none">
            <div
                class="bg-accent h-full rounded-full transition-all duration-500 ease-out select-none"
                :style="{ width: `${clampedProgress}%` }" />
        </div>
    </div>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from '@/plugins/i18n'

const props = defineProps<{
    progress: number
    ariaLabel?: string
}>()

const { translate } = useI18n()

const clampedProgress = computed(() => {
    if (!Number.isFinite(props.progress)) {
        return 0
    }
    return Math.max(0, Math.min(100, Math.round(props.progress)))
})
</script>
