import { acceptHMRUpdate, defineStore } from 'pinia'
import {
    ILibraryCounts,
    ILibraryFilter,
    IPagedResult,
    ISeason,
    IShow,
    IShowDetail,
    IUseShowStore,
    LIBRARY_FILTER,
    MEDIA_TYPE,
    MediaType
} from '@/ts'
import services from '@/services'

interface Changeable {
    excludeFromTranslation?: string
    isPriority?: boolean
    translationAgeThreshold?: string
}

export const useShowStore = defineStore('show', {
    state: (): IUseShowStore => ({
        shows: {
            totalCount: 0,
            pageSize: 0,
            pageNumber: 0,
            items: []
        },
        counts: null,
        filter: {
            searchQuery: '',
            sortBy: 'Title',
            isAscending: true,
            pageNumber: 1,
            group: LIBRARY_FILTER.ALL
        },
        pageSize: 24,
        selected: null,
        seasons: null
    }),
    getters: {
        getFilter: (state: IUseShowStore): ILibraryFilter => state.filter,
        get: (state: IUseShowStore): IPagedResult<IShow> => state.shows,
        getCounts: (state: IUseShowStore): ILibraryCounts | null => state.counts,
        getSelected: (state: IUseShowStore): IShow | null => state.selected,
        getSeasons: (state: IUseShowStore): ISeason[] | null => state.seasons
    },
    actions: {
        async setFilter(filterVal: ILibraryFilter) {
            // A new search or group starts at the first page; paging and sorting keep their place.
            const narrowed =
                filterVal.searchQuery !== this.filter.searchQuery ||
                filterVal.group !== this.filter.group
            this.filter = narrowed ? { ...filterVal, pageNumber: 1 } : filterVal
            await this.fetch()
        },
        async setPageSize(pageSize: number) {
            if (pageSize === this.pageSize) return
            this.pageSize = pageSize
            this.filter = { ...this.filter, pageNumber: 1 }
            await this.fetch()
        },
        async fetch() {
            this.shows = await services.media.shows(
                this.filter.pageNumber,
                this.filter.searchQuery,
                this.filter.sortBy,
                this.filter.isAscending,
                this.filter.group,
                this.pageSize
            )
        },
        async fetchCounts() {
            this.counts = await services.media.showCounts()
        },
        /** Reads the list, the counts and the open show again. */
        async reload() {
            await Promise.all([this.fetch(), this.fetchCounts(), this.refreshSelected()])
        },
        async select(show: IShow | null) {
            this.selected = show
            this.seasons = null
            await this.refreshSelected()
        },
        /** Reads the open show again, as it may no longer be in the list after an action. */
        async refreshSelected() {
            const id = this.selected?.id
            if (id === undefined) return

            try {
                const { seasons, ...summary } = await services.media.show<IShowDetail>(id)
                if (this.selected?.id !== id) return
                this.selected = summary
                this.seasons = seasons
            } catch {
                // The show is gone, such as after a sync that removed it.
                if (this.selected?.id === id) await this.select(null)
            }
        },
        async setExcluded(type: MediaType, id: number, value: string) {
            await this.change(this.targets(type, id), { excludeFromTranslation: value }, () =>
                services.media.exclude(type, id)
            )
            // Excluding moves a show between groups, and may change the state it rolls up to.
            await this.reload()
        },
        async setPriority(id: number, value: boolean) {
            await this.change(this.targets(MEDIA_TYPE.SHOW, id), { isPriority: value }, () =>
                services.media.priority(MEDIA_TYPE.SHOW, id)
            )
        },
        async setThreshold(id: number, hours: string) {
            await this.change(
                this.targets(MEDIA_TYPE.SHOW, id),
                { translationAgeThreshold: hours },
                () => services.media.threshold(MEDIA_TYPE.SHOW, id, hours)
            )
        },
        /** Every copy of a show, season or episode that is on screen. */
        targets(type: MediaType, id: number): Changeable[] {
            const episodes = (this.seasons ?? []).flatMap((season) => season.episodes)
            switch (type) {
                case MEDIA_TYPE.SHOW:
                    return [...this.shows.items, this.selected].filter(
                        (show): show is IShow => show?.id === id
                    )
                case MEDIA_TYPE.SEASON:
                    return (this.seasons ?? []).filter((season) => season.id === id)
                case MEDIA_TYPE.EPISODE:
                    return episodes.filter((episode) => episode.id === id)
                default:
                    return []
            }
        },
        /** Shows a change at once, and takes it back if the server refuses it. */
        async change(targets: Changeable[], changes: Changeable, request: () => Promise<unknown>) {
            const before = targets.map((target) => ({ ...target }))
            targets.forEach((target) => Object.assign(target, changes))

            try {
                await request()
            } catch (error) {
                targets.forEach((target, index) => Object.assign(target, before[index]))
                throw error
            }
        }
    }
})

if (import.meta.hot) {
    import.meta.hot.accept(acceptHMRUpdate(useShowStore, import.meta.hot))
}
