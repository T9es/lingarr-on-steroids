export interface IFoundSubtitle {
    path: string
    language?: string
    fileName?: string
}

export interface IFoundTrack {
    streamIndex: number
    language?: string
    title?: string
    codecName: string
    isTextBased: boolean
}

export interface IFoundVideo {
    subtitles: IFoundSubtitle[]
    embeddedSubtitles?: IFoundTrack[]
}

export interface ITestSearchResponse {
    movies: (IFoundVideo & { movieId: number; title: string })[]
    shows: {
        title: string
        seasons: {
            episodes: (IFoundVideo & {
                episodeId: number
                episodeNumber: number
                seasonNumber: number
                title: string
            })[]
        }[]
    }[]
}

export interface ITestTranslationService {
    search(query: string): Promise<ITestSearchResponse>
    upload(file: File): Promise<{ path: string; fileName: string }>
}
