import { reactive, ref } from 'vue'
import { IMovie, MEDIA_TYPE } from '@/ts'
import { useI18n } from '@/plugins/i18n'
import services from '@/services'

export type MovieAction = 'translate' | 'recreate' | 'integrity'

export interface MovieActionResult {
    movieId: number
    ok: boolean
    message: string
}

interface TranslateMediaResponse {
    translationsQueued: number
}

/**
 * The things a person can ask for on one movie. Each runs on its own, tells in words what came of
 * it, and calls `onDone` so the list can show the movie's new state.
 */
export default function useMovieActions(onDone: () => Promise<void> | void) {
    const { translate } = useI18n()
    const running = reactive<Record<string, boolean>>({})
    const result = ref<MovieActionResult | null>(null)

    const isRunning = (action: MovieAction, movie: IMovie): boolean =>
        !!running[`${action}:${movie.id}`]

    async function run(
        action: MovieAction,
        movie: IMovie,
        work: () => Promise<string>
    ): Promise<void> {
        const key = `${action}:${movie.id}`
        if (running[key]) return

        running[key] = true
        try {
            result.value = { movieId: movie.id, ok: true, message: await work() }
        } catch (error) {
            console.error(`Could not ${action} movie ${movie.id}:`, error)
            result.value = {
                movieId: movie.id,
                ok: false,
                message: translate('library.result.failed')
            }
        } finally {
            running[key] = false
        }
        await onDone()
    }

    const queueTranslation = async (movie: IMovie, recreate: boolean): Promise<string> => {
        const response = await services.translate.translateMedia<TranslateMediaResponse>(
            movie.id,
            MEDIA_TYPE.MOVIE,
            recreate
        )
        return response.translationsQueued > 0
            ? translate('movies.translationQueued').format({ count: response.translationsQueued })
            : translate('movies.noTranslationsNeeded')
    }

    return {
        result,
        isRunning,
        translate: (movie: IMovie) => run('translate', movie, () => queueTranslation(movie, false)),
        recreate: (movie: IMovie) => run('recreate', movie, () => queueTranslation(movie, true)),
        checkIntegrity: (movie: IMovie) =>
            run('integrity', movie, async () => {
                const repairs = await services.media.integrityCheck<number>(
                    MEDIA_TYPE.MOVIE,
                    movie.id
                )
                return repairs > 0
                    ? translate('library.result.repairsQueued').format({ count: repairs })
                    : translate('library.result.integrityOk')
            })
    }
}
