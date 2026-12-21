export const LIBRARY_CHECK_GROUPS = [
    'Missing',
    'Outdated',
    'Incomplete',
    'WrongLanguage',
    'Formatting',
    'BadSource'
] as const

export type LibraryCheckGroup = (typeof LIBRARY_CHECK_GROUPS)[number]

export interface ILibraryCheckFinding {
    id: string
    group: LibraryCheckGroup
    code: string
    mediaId: number
    mediaType: 'Movie' | 'Episode'
    title: string
    sourceLanguage: string | null
    // Empty when the source is the problem, which affects every language.
    targetLanguage: string
    targetPath: string | null
    sourceEntries: number | null
    targetEntries: number | null
    format: string | null
    detail: string | null
    samples: string[]
    isQueued: boolean
    translatedSince: boolean
}

export interface ILibraryCheckStatus {
    progress: {
        isRunning: boolean
        processed: number
        total: number
        failed: boolean
    }
    result: {
        completedAt: string
        checked: number
        notCompared: number
        failed: number
        findings: ILibraryCheckFinding[]
        ignoredCount: number
    } | null
}

export interface ILibraryCheckService {
    get(): Promise<ILibraryCheckStatus>
    start(): Promise<void>
    ignore(ids: string[]): Promise<void>
    restoreIgnored(): Promise<void>
    requeue(ids: string[]): Promise<{ queued: number }>
}
