import { acceptHMRUpdate, defineStore } from 'pinia'
import {
    ILibraryCounts,
    ILibraryFilter,
    IMovie,
    IPagedResult,
    IUseMovieStore,
    LIBRARY_FILTER,
    MEDIA_TYPE
} from '@/ts'
import services from '@/services'

// Sorted here, once, rather than in a getter, which would hand every reader a fresh copy of the movie.
const withSortedSubtitles = (movie: IMovie): IMovie => ({
    ...movie,
    subtitles: movie.subtitles?.slice().sort((a, b) => a.language.localeCompare(b.language))
})

export const useMovieStore = defineStore('movie', {
    state: (): IUseMovieStore => ({
        movies: {
            totalCount: 0,
            pageSize: 0,
            pageNumber: 0,
            items: []
        },
        counts: null,
        selected: null,
        filter: {
            searchQuery: '',
            sortBy: 'Title',
            isAscending: true,
            pageNumber: 1,
            group: LIBRARY_FILTER.ALL
        },
        pageSize: 24
    }),
    getters: {
        getFilter: (state: IUseMovieStore): ILibraryFilter => state.filter,
        get: (state: IUseMovieStore): IPagedResult<IMovie> => state.movies,
        getCounts: (state: IUseMovieStore): ILibraryCounts | null => state.counts,
        getSelected: (state: IUseMovieStore): IMovie | null => state.selected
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
            const movies = await services.media.movies<IPagedResult<IMovie>>(
                this.filter.pageNumber,
                this.filter.searchQuery,
                this.filter.sortBy,
                this.filter.isAscending,
                this.filter.group,
                this.pageSize
            )
            movies.items = movies.items.map(withSortedSubtitles)
            this.movies = movies
        },
        async fetchCounts() {
            this.counts = await services.media.movieCounts()
        },
        select(movie: IMovie | null) {
            this.selected = movie
        },
        /** Reads the open movie again, as it may no longer be in the list after an action. */
        async refreshSelected() {
            const id = this.selected?.id
            if (id === undefined) return

            try {
                const movie = withSortedSubtitles(await services.media.movie<IMovie>(id))
                if (this.selected?.id === id) this.selected = movie
            } catch {
                // The movie is gone, such as after a sync that removed it.
                if (this.selected?.id === id) this.selected = null
            }
        },
        async setExcluded(id: number, value: string) {
            await this.change(id, { excludeFromTranslation: value }, () =>
                services.media.exclude(MEDIA_TYPE.MOVIE, id)
            )
            // Excluding moves a movie between groups, so the chips' numbers must follow.
            await this.fetchCounts()
        },
        async setPriority(id: number, value: boolean) {
            await this.change(id, { isPriority: value }, () =>
                services.media.priority(MEDIA_TYPE.MOVIE, id)
            )
        },
        async setThreshold(id: number, hours: string) {
            await this.change(id, { translationAgeThreshold: hours }, () =>
                services.media.threshold(MEDIA_TYPE.MOVIE, id, hours)
            )
        },
        /** Shows a change at once, and takes it back if the server refuses it. */
        async change(id: number, changes: Partial<IMovie>, request: () => Promise<unknown>) {
            const targets = [...this.movies.items, this.selected].filter(
                (movie): movie is IMovie => movie?.id === id
            )
            const before = targets.map((movie) => ({ ...movie }))
            targets.forEach((movie) => Object.assign(movie, changes))

            try {
                await request()
            } catch (error) {
                targets.forEach((movie, index) => Object.assign(movie, before[index]))
                throw error
            }
        }
    }
})

if (import.meta.hot) {
    import.meta.hot.accept(acceptHMRUpdate(useMovieStore, import.meta.hot))
}
