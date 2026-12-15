import { acceptHMRUpdate, defineStore } from 'pinia'
import {
    ILibraryCounts,
    ILibraryFilter,
    IMovie,
    IPagedResult,
    IUseMovieStore,
    LIBRARY_FILTER,
    MediaType
} from '@/ts'
import services from '@/services'

export const useMovieStore = defineStore('movie', {
    state: (): IUseMovieStore => ({
        movies: {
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
        pageSize: 24
    }),
    getters: {
        getFilter: (state: IUseMovieStore): ILibraryFilter => state.filter,
        get: (state: IUseMovieStore): IPagedResult<IMovie> => state.movies,
        getCounts: (state: IUseMovieStore): ILibraryCounts | null => state.counts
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
            // Sort the subtitles once here. Doing it in a getter would hand every reader a fresh
            // copy of every movie, losing what the page has loaded onto them.
            movies.items = movies.items.map((movie) => ({
                ...movie,
                subtitles: movie.subtitles
                    ?.slice()
                    .sort((a, b) => a.language.localeCompare(b.language))
            }))
            this.movies = movies
        },
        async fetchCounts() {
            this.counts = await services.media.movieCounts()
        },
        async exclude(type: MediaType, id: number) {
            await services.media.exclude(type, id)
            // Excluding moves a movie between groups, so the chips' numbers must follow.
            await this.fetchCounts()
        },
        async updateThreshold(type: MediaType, id: number, hours: string) {
            await services.media.threshold(type, id, hours)
        },
        async priority(type: MediaType, id: number) {
            await services.media.priority(type, id)
        }
    }
})

if (import.meta.hot) {
    import.meta.hot.accept(acceptHMRUpdate(useMovieStore, import.meta.hot))
}
