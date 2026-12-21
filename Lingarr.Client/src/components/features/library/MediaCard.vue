<template>
    <button
        type="button"
        class="group focus-visible:ring-accent block w-full cursor-pointer rounded-lg text-left focus-visible:ring-2 focus-visible:outline-hidden"
        :aria-label="translate('library.row.open').format({ title: fullTitle })"
        @click="$emit('open')">
        <div class="relative">
            <MediaPoster
                :kind="kind"
                :images="item.images"
                :title="item.title"
                :instance-id="item.sourceInstanceId"
                sizes="(min-width: 768px) 12rem, 45vw"
                class="border-field rounded-lg border transition-transform duration-200 group-hover:-translate-y-0.5" />
            <TranslationStateBadge
                :state="item.translationState"
                show-label
                class="absolute bottom-2 left-2" />
        </div>
        <div class="mt-2 min-w-0 px-0.5">
            <div class="truncate text-sm font-medium">{{ item.title }}</div>
            <div class="text-secondary-content truncate text-xs">
                {{ [year, instanceLabel].filter(Boolean).join(' · ') }}
            </div>
        </div>
    </button>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import { ILibraryItem } from '@/ts'
import { useI18n } from '@/plugins/i18n'
import { PosterKind, titleWithYear, yearFromPath } from '@/utils/library'
import TranslationStateBadge from '@/components/common/TranslationStateBadge.vue'
import MediaPoster from '@/components/features/library/MediaPoster.vue'

const props = defineProps<{
    kind: PosterKind
    item: ILibraryItem
    /** Names the Radarr or Sonarr instance when more than one is set up. */
    instanceLabel?: string
}>()
defineEmits<{ (e: 'open'): void }>()

const { translate } = useI18n()

const year = computed(() => yearFromPath(props.item.path))
const fullTitle = computed(() => titleWithYear(props.item.title, props.item.path))
</script>
