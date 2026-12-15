<template>
    <PageLayout>
        <LibrarySourceSwitch v-if="showSwitch" v-model="view" arr-name="Radarr" />
        <FolderLibrary v-if="view === 'folders'" kind="Movie" />
        <div v-else-if="settingsCompleted === 'true'" class="w-full">
            <div class="bg-tertiary flex flex-wrap items-center justify-between gap-2 p-4">
                <SearchComponent v-model="filter" />
                <div class="flex w-full items-center gap-2 md:w-fit md:gap-3">
                    <SortControls
                        v-model="filter"
                        :options="[
                            {
                                label: translate('common.sortByTitle'),
                                value: 'Title'
                            },
                            {
                                label: translate('common.sortByAdded'),
                                value: 'DateAdded'
                            }
                        ]" />
                    <LibraryLayoutToggle v-model="layout" class="ml-auto" />
                    <ReloadComponent @toggle:update="reload" />
                </div>
            </div>

            <LibraryFilterChips
                :model-value="filter.group"
                :counts="counts"
                @update:model-value="chooseGroup" />

            <div
                v-if="movies.items.length === 0"
                class="text-secondary-content flex flex-col items-center gap-3 px-4 py-16 text-center">
                <p v-if="isNarrowed">{{ translate('library.empty.noMatch') }}</p>
                <p v-else>{{ translate('library.empty.noMovies') }}</p>
                <button
                    v-if="isNarrowed"
                    type="button"
                    class="border-field hover:bg-secondary text-primary-content cursor-pointer rounded-md border px-3 py-1.5 text-sm"
                    @click="clearFilters">
                    {{ translate('library.empty.clear') }}
                </button>
            </div>

            <!-- Rows -->
            <div v-else-if="layout === 'list'">
                <template v-for="group in groupedMovies" :key="group.key">
                    <MovieRow
                        v-if="group.movies.length === 1"
                        :movie="group.movies[0]"
                        :instance-label="duplicateLabel(group.movies[0])"
                        :busy="actions.isRunning('translate', group.movies[0])"
                        @open="selectedId = group.movies[0].id"
                        @translate="actions.translate(group.movies[0])" />

                    <!-- The same movie from more than one Radarr: one line, opened on request -->
                    <template v-else>
                        <button
                            type="button"
                            class="border-field hover:bg-secondary/50 focus-visible:ring-accent flex w-full cursor-pointer items-center gap-3 border-b py-2.5 pr-3 pl-4 text-left focus-visible:ring-2 focus-visible:outline-hidden focus-visible:ring-inset"
                            :aria-expanded="isGroupExpanded(group.key)"
                            @click="toggleGroup(group.key)">
                            <CaretRightIcon
                                class="text-secondary-content size-4 shrink-0 transition-transform"
                                :class="{ 'rotate-90': isGroupExpanded(group.key) }" />
                            <MediaPoster
                                kind="movie"
                                :images="group.movies[0].images"
                                :title="group.title"
                                :instance-id="group.movies[0].sourceInstanceId"
                                sizes="40px"
                                class="h-[3.75rem] w-10 shrink-0 rounded" />
                            <span class="min-w-0 flex-1">
                                <span class="block truncate font-medium">{{ group.title }}</span>
                                <span class="text-secondary-content block truncate text-sm">
                                    {{
                                        translate('library.row.copies').format({
                                            count: group.movies.length
                                        })
                                    }}
                                    · {{ groupSummary(group.movies) }}
                                </span>
                            </span>
                        </button>
                        <template v-if="isGroupExpanded(group.key)">
                            <MovieRow
                                v-for="movie in group.movies"
                                :key="movie.id"
                                :movie="movie"
                                :instance-label="duplicateLabel(movie)"
                                :busy="actions.isRunning('translate', movie)"
                                nested
                                @open="selectedId = movie.id"
                                @translate="actions.translate(movie)" />
                        </template>
                    </template>
                </template>
            </div>

            <!-- Posters -->
            <div
                v-else
                class="grid grid-cols-[repeat(auto-fill,minmax(9.5rem,1fr))] gap-x-4 gap-y-6 p-4">
                <MovieCard
                    v-for="movie in movies.items"
                    :key="movie.id"
                    :movie="movie"
                    :instance-label="duplicateLabel(movie)"
                    @open="selectedId = movie.id" />
            </div>

            <PaginationComponent
                v-if="movies.totalCount"
                v-model="filter"
                :total-count="movies.totalCount"
                :page-size="movies.pageSize" />
        </div>
        <NoMediaNotification v-else />

        <MovieDetail
            :movie="selected"
            :instance-name="selected ? instanceLabel(selected) : undefined"
            :actions="actions"
            @close="selectedId = null" />
    </PageLayout>
</template>

<script setup lang="ts">
import { computed, onMounted, ComputedRef, ref, watch } from 'vue'
import {
    IFilter,
    ILibraryFilter,
    IMovie,
    IPagedResult,
    LIBRARY_FILTER,
    LibraryFilterKey,
    normalizeTranslationState,
    SETTINGS,
    TRANSLATION_STATE
} from '@/ts'
import useDebounce from '@/composables/useDebounce'
import useLibraryLayout from '@/composables/useLibraryLayout'
import useLibraryView from '@/composables/useLibraryView'
import useMovieActions from '@/composables/useMovieActions'
import { useMovieStore } from '@/store/movie'
import { useSettingStore } from '@/store/setting'
import { useI18n } from '@/plugins/i18n'
import { savedInstances } from '@/utils/instances'
import { yearFromPath } from '@/utils/library'
import PaginationComponent from '@/components/common/PaginationComponent.vue'
import PageLayout from '@/components/layout/PageLayout.vue'
import SortControls from '@/components/common/SortControls.vue'
import SearchComponent from '@/components/common/SearchComponent.vue'
import ReloadComponent from '@/components/common/ReloadComponent.vue'
import NoMediaNotification from '@/components/common/NoMediaNotification.vue'
import FolderLibrary from '@/components/features/folders/FolderLibrary.vue'
import LibrarySourceSwitch from '@/components/features/folders/LibrarySourceSwitch.vue'
import CaretRightIcon from '@/components/icons/CaretRightIcon.vue'
import LibraryFilterChips from '@/components/features/library/LibraryFilterChips.vue'
import LibraryLayoutToggle from '@/components/features/library/LibraryLayoutToggle.vue'
import MediaPoster from '@/components/features/library/MediaPoster.vue'
import MovieCard from '@/components/features/library/MovieCard.vue'
import MovieDetail from '@/components/features/library/MovieDetail.vue'
import MovieRow from '@/components/features/library/MovieRow.vue'

const { translate } = useI18n()
const movieStore = useMovieStore()
const settingStore = useSettingStore()

// A poster grid fits more on a page than rows do.
const PAGE_SIZE = { list: 24, grid: 36 }

const settingsCompleted: ComputedRef<string> = computed(
    () => settingStore.getSetting(SETTINGS.RADARR_SETTINGS_COMPLETED) as string
)
const { view, showSwitch } = useLibraryView(
    'Movie',
    computed(() => settingsCompleted.value === 'true')
)
const layout = useLibraryLayout('Movie')

const movies: ComputedRef<IPagedResult<IMovie>> = computed(() => movieStore.get)
const counts = computed(() => movieStore.getCounts)
const filter: ComputedRef<ILibraryFilter> = computed({
    get: () => movieStore.getFilter,
    set: useDebounce((value: IFilter) => {
        movieStore.setFilter(value as ILibraryFilter)
    }, 300)
})

const isNarrowed = computed(
    () => !!filter.value.searchQuery || filter.value.group !== LIBRARY_FILTER.ALL
)

const chooseGroup = (group: LibraryFilterKey) =>
    movieStore.setFilter({ ...movieStore.getFilter, group })

const clearFilters = () =>
    movieStore.setFilter({ ...movieStore.getFilter, searchQuery: '', group: LIBRARY_FILTER.ALL })

const reload = async () => {
    await Promise.all([movieStore.fetch(), movieStore.fetchCounts()])
}

const actions = useMovieActions(reload)

// The movie shown in the side panel. Found again by id after each reload, which replaces the
// list's movies.
const selectedId = ref<number | null>(null)
const selected = computed(
    () => movies.value.items.find((movie) => movie.id === selectedId.value) ?? null
)

// Names the Radarr a movie came from, but only when there is more than one to tell apart.
const radarrInstances = computed(() => savedInstances(settingStore.getSetting, 'radarr'))
const instanceLabel = (movie: IMovie): string | undefined => {
    if (radarrInstances.value.length < 2) return undefined
    const id = movie.sourceInstanceId ?? 'default'
    return radarrInstances.value.find((instance) => instance.id === id)?.name ?? id
}

interface IMovieGroup {
    key: string
    title: string
    movies: IMovie[]
}

// The same movie in more than one Radarr shows as one line.
const groupedMovies = computed<IMovieGroup[]>(() => {
    const groups = new Map<string, IMovieGroup>()

    for (const movie of movies.value.items) {
        const key = `${movie.title.toLowerCase().trim()}-${yearFromPath(movie.path) ?? 'unknown'}`
        const group = groups.get(key) ?? { key, title: movie.title, movies: [] }
        group.movies.push(movie)
        groups.set(key, group)
    }

    return [...groups.values()]
})

// Naming the Radarr on every row would be noise; it only tells copies of one movie apart.
const copyIds = computed(
    () =>
        new Set(
            groupedMovies.value
                .filter((group) => group.movies.length > 1)
                .flatMap((group) => group.movies.map((movie) => movie.id))
        )
)
const duplicateLabel = (movie: IMovie): string | undefined =>
    copyIds.value.has(movie.id) ? instanceLabel(movie) : undefined

const expandedGroups = ref<Set<string>>(new Set())
const isGroupExpanded = (key: string): boolean => expandedGroups.value.has(key)
const toggleGroup = (key: string) => {
    if (!expandedGroups.value.delete(key)) expandedGroups.value.add(key)
}

const groupSummary = (group: IMovie[]): string => {
    const states = group.map((movie) => normalizeTranslationState(movie.translationState))
    const failed = states.filter((state) => state === TRANSLATION_STATE.FAILED).length
    const pending = states.filter((state) => state === TRANSLATION_STATE.PENDING).length

    if (states.every((state) => state === TRANSLATION_STATE.COMPLETE)) {
        return translate('library.group.allTranslated')
    }
    if (failed > 0) return translate('library.group.failed').format({ count: failed })
    if (pending > 0) return translate('library.group.pending').format({ count: pending })
    return translate('library.group.mixed')
}

watch(layout, (value) => movieStore.setPageSize(PAGE_SIZE[value]))

onMounted(async () => {
    movieStore.pageSize = PAGE_SIZE[layout.value]
    await reload()
})
</script>
