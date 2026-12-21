import { ILibraryCounts, ILibraryFilter, IPagedResult, IShow, ISeason } from '@/ts'

export interface IUseShowStore {
    shows: IPagedResult<IShow>
    counts: ILibraryCounts | null
    filter: ILibraryFilter
    pageSize: number
    /** The show open in the side panel. It outlives a reload that drops it from the list. */
    selected: IShow | null
    /** Its seasons and episodes; null while they are being read. */
    seasons: ISeason[] | null
}
