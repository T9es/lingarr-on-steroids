<template>
    <div
        role="group"
        :aria-label="translate('library.filter.label')"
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
            <span v-if="chip.count !== null" class="tabular-nums opacity-70">
                {{ chip.count }}
            </span>
        </button>
    </div>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import { ILibraryCounts, LIBRARY_FILTER, LibraryFilterKey } from '@/ts'
import { useI18n } from '@/plugins/i18n'

const props = defineProps<{
    modelValue: LibraryFilterKey
    counts: ILibraryCounts | null
}>()
defineEmits<{ (e: 'update:modelValue', value: LibraryFilterKey): void }>()

const { translate } = useI18n()

const countOf = (key: LibraryFilterKey): number | null => {
    const counts = props.counts
    if (!counts) return null
    switch (key) {
        case LIBRARY_FILTER.TRANSLATED:
            return counts.translated
        case LIBRARY_FILTER.TO_TRANSLATE:
            return counts.toTranslate
        case LIBRARY_FILTER.WAITING_FOR_SOURCE:
            return counts.waitingForSource
        case LIBRARY_FILTER.NEEDS_ATTENTION:
            return counts.needsAttention
        case LIBRARY_FILTER.EXCLUDED:
            return counts.excluded
        default:
            return counts.all
    }
}

// A group nothing is in is noise, unless it is the one being looked at.
const visibleChips = computed(() => {
    const chips = [
        { key: LIBRARY_FILTER.ALL, label: translate('library.filter.all') },
        { key: LIBRARY_FILTER.TRANSLATED, label: translate('library.filter.translated') },
        { key: LIBRARY_FILTER.TO_TRANSLATE, label: translate('library.filter.toTranslate') },
        {
            key: LIBRARY_FILTER.WAITING_FOR_SOURCE,
            label: translate('library.filter.waitingForSource')
        },
        { key: LIBRARY_FILTER.NEEDS_ATTENTION, label: translate('library.filter.needsAttention') },
        { key: LIBRARY_FILTER.EXCLUDED, label: translate('library.filter.excluded') }
    ]

    return chips
        .map((chip) => ({
            ...chip,
            count: countOf(chip.key),
            attention: chip.key === LIBRARY_FILTER.NEEDS_ATTENTION && (countOf(chip.key) ?? 0) > 0
        }))
        .filter(
            (chip) =>
                chip.key === LIBRARY_FILTER.ALL || chip.key === props.modelValue || chip.count !== 0
        )
})
</script>
