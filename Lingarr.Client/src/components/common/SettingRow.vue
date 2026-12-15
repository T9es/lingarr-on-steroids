<template>
    <div
        :class="[
            'border-secondary/40 flex flex-wrap items-center gap-x-4 gap-y-2 border-b py-3 last:border-b-0',
            nested ? 'ml-6' : ''
        ]">
        <div class="min-w-0 flex-1 basis-52">
            <span class="text-primary-content block text-sm leading-snug font-semibold">
                {{ label }}
            </span>
            <p v-if="hint" class="text-secondary-content mt-0.5 text-xs leading-snug">
                {{ hint }}
            </p>
            <details v-if="details" class="text-secondary-content mt-1 text-xs leading-snug">
                <summary class="text-accent w-fit cursor-pointer select-none">
                    {{ translate('common.details') }}
                </summary>
                <p class="mt-1">{{ details }}</p>
            </details>
        </div>
        <!-- Wraps under the label rather than squeezing it. -->
        <div class="ml-auto flex max-w-full items-center gap-2">
            <slot></slot>
        </div>
    </div>
</template>

<script setup lang="ts">
import { useI18n } from '@/plugins/i18n'

defineProps<{
    label: string
    hint?: string
    details?: string
    nested?: boolean
}>()

const { translate } = useI18n()
</script>
