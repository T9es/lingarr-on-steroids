<template>
    <LibraryDrawer :is-open="!!movie" :label="movie?.title ?? ''" @close="$emit('close')">
        <template #title>{{ movie?.title }}</template>
        <div v-if="movie" class="flex flex-col gap-6">
            <div class="flex gap-4">
                <MediaPoster
                    kind="movie"
                    :images="movie.images"
                    :title="movie.title"
                    :instance-id="movie.sourceInstanceId"
                    sizes="96px"
                    class="h-36 w-24 shrink-0 rounded-md" />
                <div class="flex min-w-0 flex-col gap-2">
                    <div class="text-secondary-content text-sm">{{ byline }}</div>
                    <TranslationStateBadge
                        :state="movie.translationState"
                        show-label
                        class="w-fit" />
                    <p class="text-secondary-content text-sm leading-snug">
                        {{ stateExplanation }}
                    </p>
                    <p
                        class="text-secondary-content/80 text-xs [overflow-wrap:anywhere]"
                        :title="movie.fileName">
                        {{ movie.path }}
                    </p>
                </div>
            </div>

            <section class="flex flex-col gap-2">
                <div class="flex flex-wrap gap-2">
                    <button
                        type="button"
                        :disabled="actions.isRunning('translate', movie)"
                        :class="PRIMARY_BUTTON"
                        @click="actions.translate(movie)">
                        <LoaderCircleIcon
                            v-if="actions.isRunning('translate', movie)"
                            class="mr-1.5 size-4 animate-spin" />
                        <LanguageIcon v-else class="mr-1.5 size-4" />
                        {{ translate('movies.translateNow') }}
                    </button>
                    <button
                        type="button"
                        :disabled="actions.isRunning('recreate', movie)"
                        :class="BUTTON"
                        @click="actions.recreate(movie)">
                        <LoaderCircleIcon
                            v-if="actions.isRunning('recreate', movie)"
                            class="mr-1.5 size-4 animate-spin" />
                        <ReloadIcon v-else class="mr-1.5 size-4" />
                        {{ translate('common.recreate') }}
                    </button>
                    <button
                        type="button"
                        :disabled="actions.isRunning('integrity', movie)"
                        :class="BUTTON"
                        @click="actions.checkIntegrity(movie)">
                        <LoaderCircleIcon
                            v-if="actions.isRunning('integrity', movie)"
                            class="mr-1.5 size-4 animate-spin" />
                        <CheckMarkCicleIcon v-else class="mr-1.5 size-4" />
                        {{ translate('movies.integrityCheck') }}
                    </button>
                </div>
                <p
                    v-if="outcome"
                    role="status"
                    class="text-sm"
                    :class="outcome.ok ? 'text-success' : 'text-danger'">
                    {{ outcome.message }}
                </p>
            </section>

            <section>
                <h3 class="text-sm font-semibold">{{ translate('library.detail.subtitles') }}</h3>
                <p class="text-secondary-content mt-0.5 mb-3 text-xs leading-snug">
                    {{ translate('library.detail.subtitlesHint') }}
                </p>
                <p v-if="!hasSubtitles && !loadingEmbedded" class="text-secondary-content text-sm">
                    {{ translate('library.detail.noSubtitles') }}
                </p>
                <SubtitleBadges
                    :media="movie"
                    :media-type="MEDIA_TYPE.MOVIE"
                    :subtitles="movie.subtitles ?? []"
                    :embedded="embedded" />
                <p v-if="loadingEmbedded" class="text-secondary-content mt-2 text-xs">
                    {{ translate('library.detail.loadingTracks') }}
                </p>
            </section>

            <section>
                <h3 class="text-sm font-semibold">{{ translate('library.detail.rules') }}</h3>
                <SettingRow
                    :label="translate('movies.exclude')"
                    :hint="translate('library.detail.excludeHint')">
                    <ToggleButton
                        :model-value="movie.excludeFromTranslation"
                        :aria-label="translate('movies.exclude')"
                        @update:model-value="saveExcluded" />
                </SettingRow>
                <SettingRow
                    :label="translate('movies.priority')"
                    :hint="translate('library.detail.priorityHint')">
                    <ToggleButton
                        :model-value="movie.isPriority"
                        :aria-label="translate('movies.priority')"
                        @update:model-value="savePriority" />
                </SettingRow>
                <SettingRow
                    :label="translate('movies.ageThreshold')"
                    :hint="translate('library.detail.delayHint')">
                    <InputComponent
                        :model-value="movie.translationAgeThreshold ?? null"
                        :placeholder="translate('movies.hours')"
                        :aria-label="translate('movies.ageThreshold')"
                        class="w-20"
                        size="sm"
                        type="number"
                        validation-type="number"
                        @update:value="saveThreshold" />
                </SettingRow>
            </section>
        </div>
    </LibraryDrawer>
</template>

<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { IEmbeddedSubtitle, IMovie, MEDIA_TYPE } from '@/ts'
import { useI18n } from '@/plugins/i18n'
import { useMovieStore } from '@/store/movie'
import { useInstanceStore } from '@/store/instance'
import services from '@/services'
import { yearFromPath } from '@/utils/library'
import { stateHintKey } from '@/utils/translationState'
import type { MediaActions } from '@/composables/useMediaActions'
import InputComponent from '@/components/common/InputComponent.vue'
import SettingRow from '@/components/common/SettingRow.vue'
import ToggleButton from '@/components/common/ToggleButton.vue'
import TranslationStateBadge from '@/components/common/TranslationStateBadge.vue'
import CheckMarkCicleIcon from '@/components/icons/CheckMarkCicleIcon.vue'
import LanguageIcon from '@/components/icons/LanguageIcon.vue'
import LoaderCircleIcon from '@/components/icons/LoaderCircleIcon.vue'
import ReloadIcon from '@/components/icons/ReloadIcon.vue'
import LibraryDrawer from '@/components/features/library/LibraryDrawer.vue'
import MediaPoster from '@/components/features/library/MediaPoster.vue'
import SubtitleBadges from '@/components/features/library/SubtitleBadges.vue'

const props = defineProps<{
    movie: IMovie | null
    /** Names the Radarr instance when more than one is set up. */
    instanceName?: string
    actions: MediaActions
}>()
defineEmits<{ (e: 'close'): void }>()

const { translate } = useI18n()
const movieStore = useMovieStore()
const instanceStore = useInstanceStore()

const BUTTON =
    'border-field hover:bg-secondary focus-visible:ring-accent inline-flex cursor-pointer items-center rounded-md border px-3 py-1.5 text-sm focus-visible:ring-2 focus-visible:outline-hidden disabled:cursor-not-allowed disabled:opacity-60'
const PRIMARY_BUTTON =
    'border-accent bg-accent/20 text-primary-content hover:bg-accent/35 focus-visible:ring-accent inline-flex cursor-pointer items-center rounded-md border px-3 py-1.5 text-sm focus-visible:ring-2 focus-visible:outline-hidden disabled:cursor-not-allowed disabled:opacity-60'

const year = computed(() => yearFromPath(props.movie?.path))
const byline = computed(() => [year.value, props.instanceName].filter(Boolean).join(' · '))

// What the state means, in the words of its tooltip.
const stateExplanation = computed(() =>
    props.movie ? translate(stateHintKey(props.movie.translationState)) : ''
)

const outcome = computed(() => {
    const result = props.actions.result.value
    return result && result.mediaId === props.movie?.id ? result : null
})

// The embedded tracks are read from the video file, so they are fetched when a movie is opened
// rather than for every row. They live here, not on the movie, because the list replaces its
// movies whenever it reloads.
const embedded = ref<IEmbeddedSubtitle[]>([])
const loadingEmbedded = ref(false)

watch(
    () => props.movie?.id,
    async (id) => {
        embedded.value = []
        if (id === undefined) return

        instanceStore.setPoster({ content: props.movie as IMovie, type: 'movie' })
        loadingEmbedded.value = true
        try {
            const tracks = await services.subtitle.getEmbeddedSubtitles<IEmbeddedSubtitle[]>(
                'movie',
                id
            )
            if (props.movie?.id === id) embedded.value = tracks
        } catch (error) {
            console.error(`Failed to fetch embedded subtitles for movie ${id}:`, error)
        } finally {
            if (props.movie?.id === id) loadingEmbedded.value = false
        }
    },
    { immediate: true }
)

const hasSubtitles = computed(
    () => (props.movie?.subtitles?.length ?? 0) > 0 || embedded.value.length > 0
)

const reportFailure = (error: unknown) => console.error('Could not save the change:', error)

const saveExcluded = (value: string) => {
    if (props.movie) movieStore.setExcluded(props.movie.id, value).catch(reportFailure)
}
const savePriority = (value: string) => {
    if (props.movie) movieStore.setPriority(props.movie.id, value === 'true').catch(reportFailure)
}
const saveThreshold = (hours: string) => {
    if (props.movie) movieStore.setThreshold(props.movie.id, hours).catch(reportFailure)
}
</script>
