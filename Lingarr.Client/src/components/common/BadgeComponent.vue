<template>
    <div
        class="inline-flex items-center rounded-full border px-3 py-1 text-xs font-semibold whitespace-nowrap"
        :class="variantClasses">
        <span><slot></slot></span>
    </div>
</template>

<script setup lang="ts">
const props = withDefaults(
    defineProps<{
        variant?: 'default' | 'success' | 'warning' | 'error' | 'info'
        classes?: string
    }>(),
    {
        variant: 'default'
    }
)

const variantClasses = computed(() => {
    if (props.classes) return props.classes

    const variants = {
        default: 'text-primary-content border-field bg-secondary',
        success: 'text-success border-success/40 bg-success-soft',
        warning: 'text-warning border-warning/40 bg-warning-soft',
        error: 'text-danger border-danger/40 bg-danger-soft',
        info: 'text-info border-info/40 bg-info-soft'
    }
    return variants[props.variant]
})
</script>

<script lang="ts">
import { computed } from 'vue'
</script>
