import { ILibraryCounts, ILibraryFilter, IMovie, IPagedResult } from '@/ts'

export interface IUseMovieStore {
    movies: IPagedResult<IMovie>
    counts: ILibraryCounts | null
    /** The movie open in the side panel. It outlives a reload that drops it from the list. */
    selected: IMovie | null
    filter: ILibraryFilter
    /** Items per page; a grid of posters fits more than a list of rows. */
    pageSize: number
}
