<template>
    <div
        class="border-field hover:bg-secondary/50 flex items-center gap-2 border-b pr-3 transition-colors"
        :class="nested ? 'pl-10' : 'pl-4'">
        <button
            type="button"
            class="focus-visible:ring-accent flex min-w-0 flex-1 cursor-pointer items-center gap-3 py-2.5 text-left focus-visible:ring-2 focus-visible:outline-hidden focus-visible:ring-inset"
            :aria-label="translate('library.row.open').format({ title: fullTitle })"
            @click="$emit('open')">
            <MediaPoster
                kind="movie"
                :images="movie.images"
                :title="movie.title"
                :instance-id="movie.sourceInstanceId"
                sizes="40px"
                class="h-[3.75rem] w-10 shrink-0 rounded" />
            <div class="min-w-0 flex-1 md:flex md:items-center md:gap-4">
                <div class="flex min-w-0 items-baseline gap-2 md:flex-1">
                    <span class="truncate font-medium">{{ movie.title }}</span>
                    <span v-if="year" class="text-secondary-content shrink-0 text-sm">
                        {{ year }}
                    </span>
                    <span
                        v-if="instanceLabel"
                        class="border-field text-secondary-content shrink-0 rounded border px-1.5 text-xs">
                        {{ instanceLabel }}
                    </span>
                </div>
                <div class="mt-1 flex min-w-0 items-center gap-2 md:mt-0 md:w-80 md:shrink-0">
                    <TranslationStateBadge :state="state" show-label class="shrink-0" />
                    <span class="text-secondary-content truncate text-sm">{{ summary }}</span>
                </div>
            </div>
        </button>
        <!-- Rows without an action keep its room, so the columns line up on a wide screen. -->
        <div class="flex shrink-0 justify-end md:w-24">
            <button
                v-if="canTranslate"
                type="button"
                :disabled="busy"
                :aria-label="`${actionLabel}: ${movie.title}`"
                :title="actionLabel"
                class="border-accent bg-accent/20 text-primary-content hover:bg-accent/35 focus-visible:ring-accent inline-flex shrink-0 cursor-pointer items-center rounded-md border px-2 py-1 text-sm focus-visible:ring-2 focus-visible:outline-hidden disabled:cursor-not-allowed disabled:opacity-60 sm:px-3"
                @click="$emit('translate')">
                <LoaderCircleIcon v-if="busy" class="size-4 animate-spin" />
                <ReloadIcon v-else-if="state === TRANSLATION_STATE.FAILED" class="size-4" />
                <LanguageIcon v-else class="size-4" />
                <span class="ml-1.5 hidden sm:inline">{{ actionLabel }}</span>
            </button>
        </div>
        <CaretRightIcon class="text-secondary-content size-4 shrink-0" aria-hidden="true" />
    </div>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import { IMovie, normalizeTranslationState, TRANSLATION_STATE } from '@/ts'
import { useI18n } from '@/plugins/i18n'
import { titleWithYear, yearFromPath } from '@/utils/library'
import TranslationStateBadge from '@/components/common/TranslationStateBadge.vue'
import LanguageIcon from '@/components/icons/LanguageIcon.vue'
import LoaderCircleIcon from '@/components/icons/LoaderCircleIcon.vue'
import ReloadIcon from '@/components/icons/ReloadIcon.vue'
import CaretRightIcon from '@/components/icons/CaretRightIcon.vue'
import MediaPoster from '@/components/features/library/MediaPoster.vue'

const props = defineProps<{
    movie: IMovie
    /** Names the Radarr instance when more than one is set up. */
    instanceLabel?: string
    nested?: boolean
    busy?: boolean
}>()
defineEmits<{ (e: 'open'): void; (e: 'translate'): void }>()

const { translate } = useI18n()

const state = computed(() => normalizeTranslationState(props.movie.translationState))
const year = computed(() => yearFromPath(props.movie.path))
const fullTitle = computed(() => titleWithYear(props.movie.title, props.movie.path))

// Only where a translation can start: nothing to do when done, and no source to translate from
// while waiting for one.
const TRANSLATABLE_STATES: number[] = [
    TRANSLATION_STATE.UNKNOWN,
    TRANSLATION_STATE.PENDING,
    TRANSLATION_STATE.STALE,
    TRANSLATION_STATE.FAILED
]
const canTranslate = computed(() => TRANSLATABLE_STATES.includes(state.value))
const actionLabel = computed(() =>
    state.value === TRANSLATION_STATE.FAILED
        ? translate('library.action.retry')
        : translate('movies.translateNow')
)

const summary = computed(() => {
    if (String(props.movie.excludeFromTranslation) === 'true') {
        return translate('library.row.excluded')
    }
    const languages = [
        ...new Set(
            (props.movie.subtitles ?? []).map(
                (subtitle) => subtitle.language.toUpperCase() || translate('common.unknownLanguage')
            )
        )
    ]
    return languages.length > 0 ? languages.join(' · ') : translate('library.row.noSubtitles')
})
</script>
