<template>
    <div
        role="group"
        :aria-label="translate('library.layout.label')"
        class="border-field flex overflow-hidden rounded-md border">
        <button
            v-for="option in options"
            :key="option.value"
            type="button"
            :aria-pressed="modelValue === option.value"
            :title="option.label"
            class="focus-visible:ring-accent flex cursor-pointer items-center justify-center px-2.5 py-1.5 transition-colors focus-visible:ring-2 focus-visible:outline-hidden focus-visible:ring-inset"
            :class="
                modelValue === option.value
                    ? 'bg-secondary text-primary-content'
                    : 'text-secondary-content hover:text-primary-content'
            "
            @click="$emit('update:modelValue', option.value)">
            <component :is="option.icon" class="size-4" />
            <span class="sr-only">{{ option.label }}</span>
        </button>
    </div>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from '@/plugins/i18n'
import type { LibraryLayout } from '@/composables/useLibraryLayout'
import ListIcon from '@/components/icons/ListIcon.vue'
import GridIcon from '@/components/icons/GridIcon.vue'

defineProps<{ modelValue: LibraryLayout }>()
defineEmits<{ (e: 'update:modelValue', value: LibraryLayout): void }>()

const { translate } = useI18n()

const options = computed(() => [
    { value: 'list' as const, icon: ListIcon, label: translate('library.layout.list') },
    { value: 'grid' as const, icon: GridIcon, label: translate('library.layout.grid') }
])
</script>
