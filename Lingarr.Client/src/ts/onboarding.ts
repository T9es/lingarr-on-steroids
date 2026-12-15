export interface IMediaAccessSummary {
    items: number
    checkedFolders: number
    unreadableFolders: number
    // The server leaves empty values out of its reply.
    unreadableExample?: string
    canWrite?: boolean
}

export interface IMediaAccess {
    movies: IMediaAccessSummary
    episodes: IMediaAccessSummary
}

export interface IProviderTest {
    ok: boolean
    text: string
}
