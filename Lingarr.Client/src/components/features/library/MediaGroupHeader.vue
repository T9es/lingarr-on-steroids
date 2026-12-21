<template>
    <button
        type="button"
        class="border-field hover:bg-secondary/50 focus-visible:ring-accent flex w-full cursor-pointer items-center gap-3 border-b py-2.5 pr-3 pl-4 text-left focus-visible:ring-2 focus-visible:outline-hidden focus-visible:ring-inset"
        :aria-expanded="expanded"
        @click="$emit('toggle')">
        <CaretRightIcon
            class="text-secondary-content size-4 shrink-0 transition-transform"
            :class="{ 'rotate-90': expanded }" />
        <MediaPoster
            :kind="kind"
            :images="item.images"
            :title="item.title"
            :instance-id="item.sourceInstanceId"
            sizes="40px"
            class="h-[3.75rem] w-10 shrink-0 rounded" />
        <span class="min-w-0 flex-1">
            <span class="block truncate font-medium">{{ item.title }}</span>
            <span class="text-secondary-content block truncate text-sm">
                {{ translate('library.row.copies').format({ count: copies }) }}
                · {{ summary }}
            </span>
        </span>
    </button>
</template>

<script setup lang="ts">
import { ILibraryItem } from '@/ts'
import { useI18n } from '@/plugins/i18n'
import type { PosterKind } from '@/utils/library'
import CaretRightIcon from '@/components/icons/CaretRightIcon.vue'
import MediaPoster from '@/components/features/library/MediaPoster.vue'

defineProps<{
    kind: PosterKind
    /** One of the copies, which stands for all of them. */
    item: ILibraryItem
    copies: number
    summary: string
    expanded: boolean
}>()
defineEmits<{ (e: 'toggle'): void }>()

const { translate } = useI18n()
</script>
