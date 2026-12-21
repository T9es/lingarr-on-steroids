import type { IImage } from '@/ts'

export type PosterKind = 'movie' | 'show'

/** The poster widths Radarr and Sonarr make; the server serves the nearest one it has. */
const POSTER_WIDTHS = [250, 500]

export interface PosterImage {
    src: string
    srcset: string
}

/**
 * Where to load a poster from: through the server, which holds the Radarr/Sonarr key, and from
 * the instance the title came from. The default instance needs no name.
 */
export const posterImage = (
    kind: PosterKind,
    images: IImage[] | undefined,
    sourceInstanceId?: string | null
): PosterImage | null => {
    const poster = images?.find((image) => image.type.toLowerCase() === 'poster')
    if (!poster) return null

    const base = `/api/image/${kind}/${poster.path.replace(/^\/+/, '')}`
    const urlFor = (width: number): string => {
        const query = new URLSearchParams({ width: String(width) })
        if (sourceInstanceId && sourceInstanceId !== 'default') {
            query.set('instance', sourceInstanceId)
        }
        return `${base}?${query}`
    }

    return {
        src: urlFor(POSTER_WIDTHS[0]),
        srcset: POSTER_WIDTHS.map((width) => `${urlFor(width)} ${width}w`).join(', ')
    }
}

/** The release year Radarr and Sonarr put in folder names, such as "Title (2011)". */
export const yearFromPath = (path: string | null | undefined): number | null => {
    const years = [...(path ?? '').matchAll(/\((\d{4})\)/g)]
    const last = years.at(-1)
    return last ? Number(last[1]) : null
}

/** "Title (2011)": two movies can share a title, so the year tells them apart. */
export const titleWithYear = (title: string, path: string | null | undefined): string => {
    const year = yearFromPath(path)
    return year ? `${title} (${year})` : title
}

/** How far a show has got, such as "18 of 24 episodes translated". */
export const describeEpisodes = (
    show: { episodeCount: number; translatedCount: number },
    translate: (key: string) => string
): string => {
    const { episodeCount, translatedCount } = show
    if (episodeCount === 0) return translate('library.show.noEpisodes')
    if (translatedCount === episodeCount) {
        return translate('library.show.allTranslated').format({ count: episodeCount })
    }
    if (translatedCount > 0) {
        return translate('library.show.progress').format({
            translated: translatedCount,
            total: episodeCount
        })
    }
    return translate('library.show.episodes').format({ count: episodeCount })
}
