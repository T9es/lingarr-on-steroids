<template>
    <PageLayout>
        <LibrarySourceSwitch v-if="showSwitch" v-model="view" arr-name="Sonarr" />
        <FolderLibrary v-if="view === 'folders'" kind="Episode" />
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
                    <ReloadComponent @toggle:update="showStore.reload()" />
                </div>
            </div>

            <LibraryFilterChips
                :model-value="filter.group"
                :counts="counts"
                @update:model-value="chooseGroup" />

            <div
                v-if="shows.items.length === 0"
                class="text-secondary-content flex flex-col items-center gap-3 px-4 py-16 text-center">
                <p v-if="isNarrowed">{{ translate('library.empty.noMatch') }}</p>
                <p v-else>{{ translate('library.empty.noShows') }}</p>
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
                        kind="show"
                        :item="group.items[0]"
                        :summary="summaryOf(group.items[0])"
                        :instance-label="copies.duplicateLabel(group.items[0])"
                        :busy="actions.isRunning('translate', group.items[0])"
                        @open="showStore.select(group.items[0])"
                        @translate="actions.translate(group.items[0])" />

                    <!-- The same show in more than one Sonarr: one line, opened on request -->
                    <template v-else>
                        <MediaGroupHeader
                            kind="show"
                            :item="group.items[0]"
                            :copies="group.items.length"
                            :summary="copies.summaryOf(group.items)"
                            :expanded="copies.isExpanded(group.key)"
                            @toggle="copies.toggle(group.key)" />
                        <template v-if="copies.isExpanded(group.key)">
                            <MediaRow
                                v-for="show in group.items"
                                :key="show.id"
                                kind="show"
                                :item="show"
                                :summary="summaryOf(show)"
                                :instance-label="copies.duplicateLabel(show)"
                                :busy="actions.isRunning('translate', show)"
                                nested
                                @open="showStore.select(show)"
                                @translate="actions.translate(show)" />
                        </template>
                    </template>
                </template>
            </div>

            <div
                v-else
                class="grid grid-cols-[repeat(auto-fill,minmax(9.5rem,1fr))] gap-x-4 gap-y-6 p-4">
                <MediaCard
                    v-for="show in shows.items"
                    :key="show.id"
                    kind="show"
                    :item="show"
                    :instance-label="copies.duplicateLabel(show)"
                    @open="showStore.select(show)" />
            </div>

            <PaginationComponent
                v-if="shows.totalCount"
                v-model="filter"
                :total-count="shows.totalCount"
                :page-size="shows.pageSize" />
        </div>
        <NoMediaNotification v-else />

        <ShowDetail
            :show="selected"
            :seasons="seasons"
            :instance-name="selected ? copies.instanceLabel(selected) : undefined"
            :actions="actions"
            @close="showStore.select(null)" />
    </PageLayout>
</template>

<script setup lang="ts">
import { computed, onMounted, ComputedRef, watch } from 'vue'
import {
    IFilter,
    ILibraryFilter,
    IPagedResult,
    IShow,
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
import { useShowStore } from '@/store/show'
import { useSettingStore } from '@/store/setting'
import { useI18n } from '@/plugins/i18n'
import { describeEpisodes } from '@/utils/library'
import PaginationComponent from '@/components/common/PaginationComponent.vue'
import PageLayout from '@/components/layout/PageLayout.vue'
import SearchComponent from '@/components/common/SearchComponent.vue'
import SortControls from '@/components/common/SortControls.vue'
import ReloadComponent from '@/components/common/ReloadComponent.vue'
import NoMediaNotification from '@/components/common/NoMediaNotification.vue'
import FolderLibrary from '@/components/features/folders/FolderLibrary.vue'
import LibrarySourceSwitch from '@/components/features/folders/LibrarySourceSwitch.vue'
import LibraryFilterChips from '@/components/features/library/LibraryFilterChips.vue'
import LibraryLayoutToggle from '@/components/features/library/LibraryLayoutToggle.vue'
import MediaCard from '@/components/features/library/MediaCard.vue'
import MediaGroupHeader from '@/components/features/library/MediaGroupHeader.vue'
import MediaRow from '@/components/features/library/MediaRow.vue'
import ShowDetail from '@/components/features/library/ShowDetail.vue'

const { translate } = useI18n()
const showStore = useShowStore()
const settingStore = useSettingStore()

const settingsCompleted: ComputedRef<string> = computed(
    () => settingStore.getSetting(SETTINGS.SONARR_SETTINGS_COMPLETED) as string
)
const { view, showSwitch } = useLibraryView(
    'Episode',
    computed(() => settingsCompleted.value === 'true')
)
const layout = useLibraryLayout('Show')

const shows: ComputedRef<IPagedResult<IShow>> = computed(() => showStore.get)
const counts = computed(() => showStore.getCounts)
const selected = computed(() => showStore.getSelected)
const seasons = computed(() => showStore.getSeasons)
const filter: ComputedRef<ILibraryFilter> = computed({
    get: () => showStore.getFilter,
    set: useDebounce((value: IFilter) => {
        showStore.setFilter(value as ILibraryFilter)
    }, 300)
})

const isNarrowed = computed(
    () => !!filter.value.searchQuery || filter.value.group !== LIBRARY_FILTER.ALL
)

const chooseGroup = (group: LibraryFilterKey) =>
    showStore.setFilter({ ...showStore.getFilter, group })

const clearFilters = () =>
    showStore.setFilter({ ...showStore.getFilter, searchQuery: '', group: LIBRARY_FILTER.ALL })

const actions = useMediaActions(MEDIA_TYPE.SHOW, () => showStore.reload())

// Only the same title in the same folder is one show; a remake in another folder is not.
const copies = useLibraryCopies(
    computed(() => shows.value.items),
    'sonarr',
    (show) => `${show.title.toLowerCase().trim()}-${show.path.toLowerCase().replace(/\/+$/, '')}`
)

const summaryOf = (show: IShow): string =>
    String(show.excludeFromTranslation) === 'true'
        ? translate('library.row.excluded')
        : describeEpisodes(show, translate)

watch(layout, (value) => showStore.setPageSize(LIBRARY_PAGE_SIZE[value]))

onMounted(async () => {
    showStore.pageSize = LIBRARY_PAGE_SIZE[layout.value]
    await showStore.reload()
})
</script>
