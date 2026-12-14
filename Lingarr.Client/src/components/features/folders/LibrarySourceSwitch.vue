<template>
    <nav class="bg-secondary flex gap-1 px-4 pt-2" :aria-label="translate('folders.librarySource')">
        <button
            v-for="option in options"
            :key="option.value"
            type="button"
            class="cursor-pointer border-b-2 px-4 py-2 text-sm font-medium transition-colors"
            :class="
                modelValue === option.value
                    ? 'border-accent text-primary-content'
                    : 'text-secondary-content/70 hover:text-primary-content border-transparent'
            "
            :aria-pressed="modelValue === option.value"
            @click="$emit('update:modelValue', option.value)">
            {{ option.label }}
        </button>
    </nav>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from '@/plugins/i18n'
import type { LibraryView } from '@/composables/useLibraryView'

const props = defineProps<{
    modelValue: LibraryView
    arrName: string
}>()

defineEmits<{
    (e: 'update:modelValue', value: LibraryView): void
}>()

const { translate } = useI18n()

const options = computed((): { value: LibraryView; label: string }[] => [
    { value: 'arr', label: props.arrName },
    { value: 'folders', label: translate('folders.folders') }
])
</script>
