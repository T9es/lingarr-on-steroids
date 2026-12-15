import { reactive, ref } from 'vue'
import { MediaType } from '@/ts'
import { useI18n } from '@/plugins/i18n'
import services from '@/services'

export type MediaAction = 'translate' | 'recreate' | 'integrity'

export interface MediaActionResult {
    mediaId: number
    ok: boolean
    message: string
}

interface TranslateMediaResponse {
    translationsQueued: number
}

/**
 * The things a person can ask for on one movie, show, season or episode. Each runs on its own,
 * tells in words what came of it, and calls `onDone` so the list can show the new state.
 */
export default function useMediaActions(mediaType: MediaType, onDone: () => Promise<void> | void) {
    const { translate } = useI18n()
    const running = reactive<Record<string, boolean>>({})
    const result = ref<MediaActionResult | null>(null)

    const isRunning = (action: MediaAction, media: { id: number }): boolean =>
        !!running[`${action}:${media.id}`]

    async function run(
        action: MediaAction,
        media: { id: number },
        work: () => Promise<string>
    ): Promise<void> {
        const key = `${action}:${media.id}`
        if (running[key]) return

        running[key] = true
        try {
            result.value = { mediaId: media.id, ok: true, message: await work() }
        } catch (error) {
            console.error(`Could not ${action} ${mediaType} ${media.id}:`, error)
            result.value = {
                mediaId: media.id,
                ok: false,
                message: translate('library.result.failed')
            }
        } finally {
            running[key] = false
        }
        await onDone()
    }

    const queueTranslation = async (media: { id: number }, recreate: boolean): Promise<string> => {
        const response = await services.translate.translateMedia<TranslateMediaResponse>(
            media.id,
            mediaType,
            recreate
        )
        return response.translationsQueued > 0
            ? translate('movies.translationQueued').format({ count: response.translationsQueued })
            : translate('movies.noTranslationsNeeded')
    }

    return {
        result,
        isRunning,
        translate: (media: { id: number }) =>
            run('translate', media, () => queueTranslation(media, false)),
        recreate: (media: { id: number }) =>
            run('recreate', media, () => queueTranslation(media, true)),
        /** Only movies and episodes can be checked; the server refuses the rest. */
        checkIntegrity: (media: { id: number }) =>
            run('integrity', media, async () => {
                const repairs = await services.media.integrityCheck<number>(mediaType, media.id)
                return repairs > 0
                    ? translate('library.result.repairsQueued').format({ count: repairs })
                    : translate('library.result.integrityOk')
            })
    }
}

export type MediaActions = ReturnType<typeof useMediaActions>
