<template>
    <label v-if="label" class="mb-1 block text-sm">
        {{ label }}
    </label>
    <div class="flex items-center space-x-3">
        <button
            type="button"
            role="switch"
            :aria-checked="String(modelValue) === 'true'"
            :aria-label="ariaLabel"
            :class="[
                'focus-visible:ring-accent focus-visible:ring-offset-primary relative inline-flex shrink-0 cursor-pointer items-center border transition-colors duration-200 ease-in-out focus-visible:ring-2 focus-visible:ring-offset-2',
                String(modelValue) === 'true' ? 'border-accent bg-accent/30' : 'border-field',
                size === 'small'
                    ? 'h-[1.17rem] w-[2.08rem] rounded-sm p-0.5'
                    : 'h-7 w-[3.125rem] rounded-md p-1'
            ]"
            @click="toggle">
            <span
                aria-hidden="true"
                :class="[
                    'pointer-events-none inline-block transform shadow-sm ring-0 transition duration-200 ease-in-out',
                    String(modelValue) === 'true' ? 'bg-accent' : 'bg-secondary-content/50',
                    size === 'small' ? 'h-[0.83rem] w-[0.83rem] rounded-sm' : 'h-5 w-5 rounded-md',
                    String(modelValue) === 'true'
                        ? size === 'small'
                            ? 'translate-x-[0.83rem]'
                            : 'translate-x-5'
                        : 'translate-x-0'
                ]"></span>
        </button>
        <slot></slot>
    </div>
</template>

<script setup lang="ts">
const {
    label,
    modelValue,
    size = 'default',
    ariaLabel
} = defineProps<{
    label?: string
    ariaLabel?: string
    modelValue: string | boolean
    size?: 'default' | 'small'
}>()

const emit = defineEmits<{
    (e: 'update:modelValue', value: string): void
    (e: 'toggle:update'): void
}>()

const toggle = () => {
    emit('update:modelValue', String(modelValue) === 'true' ? 'false' : 'true')
    emit('toggle:update')
}
</script>
