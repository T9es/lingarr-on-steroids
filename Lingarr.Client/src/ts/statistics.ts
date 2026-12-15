export interface Statistics {
    totalLinesTranslated: number
    totalFilesTranslated: number
    totalCharactersTranslated: number
    totalMovies: number
    totalEpisodes: number
    totalSubtitles: number
    translationsByMediaType: Record<string, number>
    translationsByService: Record<string, number>
    subtitlesByLanguage: Record<string, number>
}

export interface DailyStatistic {
    date: string
    translationCount: number
}

export interface FilteredStatistics {
    translationCount: number
    linesCount: number
    filesCount: number
}

export interface ApiUsageTotals {
    totalCalls: number
    failedCount: number
    totalTokens: number
    averageResponseTime: number
}

export interface ApiUsageDay {
    /** A UTC date, yyyy-MM-dd */
    date: string
    callCount: number
    failedCount: number
}

export interface ApiUsage {
    total: ApiUsageTotals
    /** Seven days, oldest first, today last */
    days: ApiUsageDay[]
    byService: Record<string, ApiUsageTotals>
}
