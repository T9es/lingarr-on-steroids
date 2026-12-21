import type { IFoundSubtitle, IFoundTrack } from '@/ts'

/** One subtitle of a video that a test run can read. */
export interface SubtitleChoice {
    key: string
    label: string
    language?: string
    path?: string
    streamIndex?: number
}

export interface TrySource {
    label: string
    mediaId?: number
    mediaType?: 'Movie' | 'Episode'
    choices: SubtitleChoice[]
}

// Files and video tracks often name a language with three letters ("eng"), the language list with two.
const shortCode = (code?: string) => {
    if (!code) return undefined
    try {
        return Intl.getCanonicalLocales(code)[0]
    } catch {
        return code
    }
}

/** Puts the subtitles in a preferred language first, so that one is chosen to begin with. */
export const preferredFirst = (choices: SubtitleChoice[], preferred: string[]) => {
    const rank = (choice: SubtitleChoice) => {
        const index = preferred.indexOf(choice.language ?? '')
        return index === -1 ? preferred.length : index
    }
    return [...choices].sort((a, b) => rank(a) - rank(b))
}

export const fileNameOf = (path: string) => path.split(/[\\/]/).pop() || path

export const fileChoice = (subtitle: IFoundSubtitle): SubtitleChoice => {
    const name = subtitle.fileName || fileNameOf(subtitle.path)
    const language = shortCode(subtitle.language)
    return {
        key: subtitle.path,
        label: language ? `${language.toUpperCase()} · ${name}` : name,
        language,
        path: subtitle.path
    }
}

export const trackChoice = (track: IFoundTrack, builtIn: string): SubtitleChoice => {
    const code = shortCode(track.language)
    const language = code?.toUpperCase() || `#${track.streamIndex}`
    const title = track.title ? ` · ${track.title}` : ''
    return {
        key: `track-${track.streamIndex}`,
        label: `${builtIn}: ${language} (${track.codecName})${title}`,
        language: code,
        streamIndex: track.streamIndex
    }
}
