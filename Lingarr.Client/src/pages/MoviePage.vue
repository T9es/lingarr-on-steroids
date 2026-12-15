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

            <div v-else-if="layout === 'list'">
                <template v-for="group in copies.groups.value" :key="group.key">
                    <MediaRow
                        v-if="group.items.length === 1"
                        kind="movie"
                        :item="group.items[0]"
                        :summary="languagesOf(group.items[0])"
                        :instance-label="copies.duplicateLabel(group.items[0])"
                        :busy="actions.isRunning('translate', group.items[0])"
                        @open="movieStore.select(group.items[0])"
                        @translate="actions.translate(group.items[0])" />

                    <!-- The same movie in more than one Radarr: one line, opened on request -->
                    <template v-else>
                        <MediaGroupHeader
                            kind="movie"
                            :item="group.items[0]"
                            :copies="group.items.length"
                            :summary="copies.summaryOf(group.items)"
                            :expanded="copies.isExpanded(group.key)"
                            @toggle="copies.toggle(group.key)" />
                        <template v-if="copies.isExpanded(group.key)">
                            <MediaRow
                                v-for="movie in group.items"
                                :key="movie.id"
                                kind="movie"
                                :item="movie"
                                :summary="languagesOf(movie)"
                                :instance-label="copies.duplicateLabel(movie)"
                                :busy="actions.isRunning('translate', movie)"
                                nested
                                @open="movieStore.select(movie)"
                                @translate="actions.translate(movie)" />
                        </template>
                    </template>
                </template>
            </div>

            <div
                v-else
                class="grid grid-cols-[repeat(auto-fill,minmax(9.5rem,1fr))] gap-x-4 gap-y-6 p-4">
                <MediaCard
                    v-for="movie in movies.items"
                    :key="movie.id"
                    kind="movie"
                    :item="movie"
                    :instance-label="copies.duplicateLabel(movie)"
                    @open="movieStore.select(movie)" />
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
            :instance-name="selected ? copies.instanceLabel(selected) : undefined"
            :actions="actions"
            @close="movieStore.select(null)" />
    </PageLayout>
</template>

<script setup lang="ts">
import { computed, onMounted, ComputedRef, watch } from 'vue'
import {
    IFilter,
    ILibraryFilter,
    IMovie,
    IPagedResult,
    LIBRARY_FILTER,
    LibraryFilterKey,
    MEDIA_TYPE,
    SETTINGS
} from '@/ts'
import useDebounce from '@/composables/useDebounce'
import useLibraryCopies from '@/composables/useLibraryCopies'
import useLibraryLayout, { LIBRARY_PAGE_SIZE } from '@/composables/useLibraryLayout'
import useLibraryView from '@/composables/useLibraryView'
import useMediaActions from '@/composables/useMediaActions'
import { useMovieStore } from '@/store/movie'
import { useSettingStore } from '@/store/setting'
import { useI18n } from '@/plugins/i18n'
import { yearFromPath } from '@/utils/library'
import PaginationComponent from '@/components/common/PaginationComponent.vue'
import PageLayout from '@/components/layout/PageLayout.vue'
import SortControls from '@/components/common/SortControls.vue'
import SearchComponent from '@/components/common/SearchComponent.vue'
import ReloadComponent from '@/components/common/ReloadComponent.vue'
import NoMediaNotification from '@/components/common/NoMediaNotification.vue'
import FolderLibrary from '@/components/features/folders/FolderLibrary.vue'
import LibrarySourceSwitch from '@/components/features/folders/LibrarySourceSwitch.vue'
import LibraryFilterChips from '@/components/features/library/LibraryFilterChips.vue'
import LibraryLayoutToggle from '@/components/features/library/LibraryLayoutToggle.vue'
import MediaCard from '@/components/features/library/MediaCard.vue'
import MediaGroupHeader from '@/components/features/library/MediaGroupHeader.vue'
import MediaRow from '@/components/features/library/MediaRow.vue'
import MovieDetail from '@/components/features/library/MovieDetail.vue'

const { translate } = useI18n()
const movieStore = useMovieStore()
const settingStore = useSettingStore()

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
    await Promise.all([movieStore.fetch(), movieStore.fetchCounts(), movieStore.refreshSelected()])
}

const actions = useMediaActions(MEDIA_TYPE.MOVIE, reload)

const selected = computed(() => movieStore.getSelected)

// The same movie in more than one Radarr shows as one line.
const copies = useLibraryCopies(
    computed(() => movies.value.items),
    'radarr',
    (movie) => `${movie.title.toLowerCase().trim()}-${yearFromPath(movie.path) ?? 'unknown'}`
)

const languagesOf = (movie: IMovie): string => {
    if (String(movie.excludeFromTranslation) === 'true') {
        return translate('library.row.excluded')
    }
    const languages = [
        ...new Set(
            (movie.subtitles ?? []).map(
                (subtitle) => subtitle.language.toUpperCase() || translate('common.unknownLanguage')
            )
        )
    ]
    return languages.length > 0 ? languages.join(' · ') : translate('library.row.noSubtitles')
}

watch(layout, (value) => movieStore.setPageSize(LIBRARY_PAGE_SIZE[value]))

onMounted(async () => {
    movieStore.pageSize = LIBRARY_PAGE_SIZE[layout.value]
    await reload()
})
</script>
