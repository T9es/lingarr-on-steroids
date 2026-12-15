<template>
    <button
        type="button"
        class="group focus-visible:ring-accent block w-full cursor-pointer rounded-lg text-left focus-visible:ring-2 focus-visible:outline-hidden"
        :aria-label="translate('library.row.open').format({ title: fullTitle })"
        @click="$emit('open')">
        <div class="relative">
            <MediaPoster
                kind="movie"
                :images="movie.images"
                :title="movie.title"
                :instance-id="movie.sourceInstanceId"
                sizes="(min-width: 768px) 12rem, 45vw"
                class="border-field rounded-lg border transition-transform duration-200 group-hover:-translate-y-0.5" />
            <TranslationStateBadge
                :state="movie.translationState"
                show-label
                class="absolute bottom-2 left-2" />
        </div>
        <div class="mt-2 min-w-0 px-0.5">
            <div class="truncate text-sm font-medium">{{ movie.title }}</div>
            <div class="text-secondary-content truncate text-xs">
                {{ [year, instanceLabel].filter(Boolean).join(' · ') }}
            </div>
        </div>
    </button>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import { IMovie } from '@/ts'
import { useI18n } from '@/plugins/i18n'
import { titleWithYear, yearFromPath } from '@/utils/library'
import TranslationStateBadge from '@/components/common/TranslationStateBadge.vue'
import MediaPoster from '@/components/features/library/MediaPoster.vue'

const props = defineProps<{
    movie: IMovie
    /** Names the Radarr instance when more than one is set up. */
    instanceLabel?: string
}>()
defineEmits<{ (e: 'open'): void }>()

const { translate } = useI18n()

const year = computed(() => yearFromPath(props.movie.path))
const fullTitle = computed(() => titleWithYear(props.movie.title, props.movie.path))
</script>
