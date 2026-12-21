<template>
    <div
        role="group"
        :aria-label="label"
        class="flex [scrollbar-width:none] gap-2 overflow-x-auto px-4 py-3 md:flex-wrap [&::-webkit-scrollbar]:hidden">
        <button
            v-for="chip in visibleChips"
            :key="chip.key"
            type="button"
            :aria-pressed="chip.key === modelValue"
            class="focus-visible:ring-accent flex shrink-0 cursor-pointer items-center gap-2 rounded-full border px-3 py-1 text-sm transition-colors focus-visible:ring-2 focus-visible:outline-hidden"
            :class="
                chip.key === modelValue
                    ? 'border-accent bg-accent/20 text-primary-content'
                    : 'border-field text-secondary-content hover:text-primary-content hover:bg-secondary'
            "
            @click="$emit('update:modelValue', chip.key)">
            <span
                v-if="chip.attention"
                aria-hidden="true"
                class="bg-danger size-1.5 rounded-full" />
            <span>{{ chip.label }}</span>
            <span
                v-if="chip.count !== undefined && chip.count !== null"
                class="tabular-nums opacity-70">
                {{ chip.count }}
            </span>
        </button>
    </div>
</template>

<script setup lang="ts">
import { computed } from 'vue'

export interface FilterChipOption {
    key: string
    label: string
    count?: number | null
    attention?: boolean
    alwaysVisible?: boolean
}

const props = defineProps<{
    modelValue: string
    chips: FilterChipOption[]
    label: string
}>()

defineEmits<{
    (e: 'update:modelValue', value: string): void
}>()

const visibleChips = computed(() =>
    props.chips.filter(
        (chip) => chip.alwaysVisible || chip.key === props.modelValue || chip.count !== 0
    )
)
</script>
