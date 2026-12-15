<template>
    <div
        :class="[
            'bg-secondary border-field relative flex h-full min-h-0 flex-col overflow-hidden rounded-lg border transition-colors duration-200',
            isConfigMode && 'border-accent/60 border-dashed'
        ]">
        <div
            v-if="isConfigMode"
            class="border-accent/25 bg-accent/10 flex shrink-0 cursor-grab items-center justify-between border-b px-3 py-1 select-none active:cursor-grabbing">
            <span
                class="text-secondary-content inline-flex items-center gap-1.5 text-xs font-medium">
                <GridIcon class="size-3.5" aria-hidden="true" />
            </span>
            <button
                type="button"
                class="text-secondary-content hover:text-primary-content focus-visible:ring-accent inline-flex cursor-pointer items-center rounded p-0.5 transition-colors focus-visible:ring-2 focus-visible:outline-hidden"
                :aria-label="
                    isVisible
                        ? translate('statistics.hideWidget')
                        : translate('statistics.showWidget')
                "
                :title="
                    isVisible
                        ? translate('statistics.hideWidget')
                        : translate('statistics.showWidget')
                "
                @click.stop="$emit('toggle-visibility')">
                <EyeOnIcon v-if="isVisible" class="size-3.5" />
                <EyeOffIcon v-else class="size-3.5" />
            </button>
        </div>

        <div
            :class="[
                'min-h-0 flex-1 overflow-hidden',
                isConfigMode ? 'pointer-events-none px-4 pt-2.5 pb-3.5 select-none' : 'p-4'
            ]">
            <slot />
        </div>
    </div>
</template>

<script setup lang="ts">
import { useI18n } from '@/plugins/i18n'
import EyeOffIcon from '@/components/icons/EyeOffIcon.vue'
import EyeOnIcon from '@/components/icons/EyeOnIcon.vue'
import GridIcon from '@/components/icons/GridIcon.vue'

defineProps<{
    widgetId: string
    label?: string
    isConfigMode?: boolean
    isVisible?: boolean
}>()

defineEmits<{
    'toggle-visibility': []
}>()

const { translate } = useI18n()
</script>
