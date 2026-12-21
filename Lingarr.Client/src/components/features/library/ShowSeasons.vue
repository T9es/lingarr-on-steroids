<template>
    <div class="flex flex-col">
        <div
            v-for="season in sortedSeasons"
            :key="season.id"
            class="border-field border-b last:border-b-0">
            <div class="flex items-center gap-2 py-2">
                <button
                    type="button"
                    :disabled="season.episodes.length === 0"
                    :aria-expanded="isOpen(season.id)"
                    class="focus-visible:ring-accent flex min-w-0 flex-1 cursor-pointer items-center gap-2 rounded text-left focus-visible:ring-2 focus-visible:outline-hidden disabled:cursor-default"
                    @click="toggle(season)">
                    <CaretRightIcon
                        class="text-secondary-content size-4 shrink-0 transition-transform"
                        :class="[
                            { 'rotate-90': isOpen(season.id) },
                            { invisible: season.episodes.length === 0 }
                        ]" />
                    <span class="min-w-0">
                        <span class="block truncate text-sm font-medium">
                            {{ seasonName(season) }}
                        </span>
                        <span class="text-secondary-content block truncate text-xs">
                            {{ describeEpisodes(season, translate) }}
                        </span>
                    </span>
                </button>
                <TranslationStateBadge
                    v-if="season.episodes.length > 0"
                    :state="season.translationState"
                    class="shrink-0" />
                <button
                    v-for="button in season.episodes.length > 0 ? seasonButtons(season) : []"
                    :key="button.key"
                    type="button"
                    :disabled="button.busy"
                    :title="button.label"
                    :aria-label="`${button.label}: ${seasonName(season)}`"
                    :class="ICON_BUTTON"
                    @click="button.run()">
                    <LoaderCircleIcon v-if="button.busy" class="size-4 animate-spin" />
                    <component :is="button.icon" v-else class="size-4" />
                </button>
                <ToggleButton
                    :model-value="season.excludeFromTranslation"
                    size="small"
                    :aria-label="`${translate('tvShows.exclude')}: ${seasonName(season)}`"
                    @update:model-value="
                        (value: string) => exclude(MEDIA_TYPE.SEASON, season.id, value)
                    " />
            </div>
            <p
                v-if="outcomeOf(seasonActions, season.id)"
                role="status"
                class="pb-2 pl-6 text-xs"
                :class="outcomeOf(seasonActions, season.id)?.ok ? 'text-success' : 'text-danger'">
                {{ outcomeOf(seasonActions, season.id)?.message }}
            </p>

            <div v-if="isOpen(season.id)" class="bg-secondary/40 mb-2 ml-4 rounded-md px-2">
                <p
                    v-if="loadingTracks.has(season.id)"
                    class="text-secondary-content px-2 pt-2 text-xs">
                    {{ translate('library.detail.loadingTracks') }}
                </p>
                <EpisodeRow
                    v-for="episode in season.episodes"
                    :key="episode.id"
                    :episode="episode"
                    :subtitles="filesOf(season, episode)"
                    :embedded="tracks[episode.id] ?? []"
                    :actions="episodeActions"
                    @exclude="(value) => exclude(MEDIA_TYPE.EPISODE, episode.id, value)" />
            </div>
        </div>
    </div>
</template>

<script setup lang="ts">
import { computed, reactive, ref } from 'vue'
import { IEmbeddedSubtitle, IEpisode, ISeason, ISubtitle, MEDIA_TYPE, MediaType } from '@/ts'
import { useI18n } from '@/plugins/i18n'
import { useShowStore } from '@/store/show'
import useMediaActions, { MediaActions } from '@/composables/useMediaActions'
import services from '@/services'
import { describeEpisodes } from '@/utils/library'
import ToggleButton from '@/components/common/ToggleButton.vue'
import TranslationStateBadge from '@/components/common/TranslationStateBadge.vue'
import CaretRightIcon from '@/components/icons/CaretRightIcon.vue'
import LanguageIcon from '@/components/icons/LanguageIcon.vue'
import LoaderCircleIcon from '@/components/icons/LoaderCircleIcon.vue'
import ReloadIcon from '@/components/icons/ReloadIcon.vue'
import EpisodeRow from '@/components/features/library/EpisodeRow.vue'

const props = defineProps<{ seasons: ISeason[] }>()

const { translate } = useI18n()
const showStore = useShowStore()

const ICON_BUTTON =
    'border-field hover:bg-secondary focus-visible:ring-accent inline-flex shrink-0 cursor-pointer items-center rounded border p-1 focus-visible:ring-2 focus-visible:outline-hidden disabled:cursor-not-allowed disabled:opacity-60'

const reload = () => showStore.reload()
const seasonActions = useMediaActions(MEDIA_TYPE.SEASON, reload)
const episodeActions = useMediaActions(MEDIA_TYPE.EPISODE, reload)

const sortedSeasons = computed(() =>
    [...props.seasons].sort((a, b) => a.seasonNumber - b.seasonNumber || a.id - b.id)
)

const seasonName = (season: ISeason): string =>
    season.seasonNumber === 0
        ? translate('tvShows.specials')
        : `${translate('tvShows.season')} ${season.seasonNumber}`

const seasonButtons = (season: ISeason) => [
    {
        key: 'translate',
        label: translate('tvShows.translateNow'),
        icon: LanguageIcon,
        busy: seasonActions.isRunning('translate', season),
        run: () => seasonActions.translate(season)
    },
    {
        key: 'recreate',
        label: translate('common.recreate'),
        icon: ReloadIcon,
        busy: seasonActions.isRunning('recreate', season),
        run: () => seasonActions.recreate(season)
    }
]

const outcomeOf = (actions: MediaActions, id: number) => {
    const result = actions.result.value
    return result && result.mediaId === id ? result : null
}

const exclude = (type: MediaType, id: number, value: string) =>
    showStore
        .setExcluded(type, id, value)
        .catch((error) => console.error('Could not save the change:', error))

// What is read from disk is only read for a season that is open, and kept while the list reloads.
const open = ref<Set<number>>(new Set())
const files = reactive<Record<number, ISubtitle[]>>({})
const tracks = reactive<Record<number, IEmbeddedSubtitle[]>>({})
const loadingTracks = ref<Set<number>>(new Set())

const isOpen = (id: number): boolean => open.value.has(id)

async function toggle(season: ISeason) {
    if (open.value.delete(season.id)) return

    open.value.add(season.id)
    if (files[season.id]) return

    loadingTracks.value.add(season.id)
    try {
        files[season.id] = season.path
            ? await services.subtitle.collect<ISubtitle[]>(season.path)
            : []
        for (const episode of season.episodes) {
            tracks[episode.id] = await services.subtitle.getEmbeddedSubtitles<IEmbeddedSubtitle[]>(
                'episode',
                episode.id
            )
        }
    } catch (error) {
        console.error(`Could not read the subtitles of season ${season.seasonNumber}:`, error)
    } finally {
        loadingTracks.value.delete(season.id)
    }
}

// An episode's files are the ones in the season folder that carry its file name.
const filesOf = (season: ISeason, episode: IEpisode): ISubtitle[] => {
    const name = episode.fileName?.toLowerCase()
    if (!name) return []
    return (files[season.id] ?? [])
        .filter(
            (subtitle) =>
                subtitle.fileName.toLowerCase().includes(name) && subtitle.language?.trim()
        )
        .sort((a, b) => a.language.localeCompare(b.language))
}
</script>
