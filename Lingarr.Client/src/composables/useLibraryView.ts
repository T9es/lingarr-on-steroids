import { computed, onMounted, ref, type Ref } from 'vue'
import services from '@/services'
import type { ICustomMediaItem } from '@/ts'
import { useLocalStorage } from '@/composables/useLocalStorage'

export type LibraryView = 'arr' | 'folders'

/**
 * Decides whether a library page shows Radarr/Sonarr media or folder videos. The choice only
 * exists once a folder source of that kind does; without Radarr/Sonarr, folders are all there is.
 */
export default function useLibraryView(
    kind: ICustomMediaItem['itemKind'],
    isArrConfigured: Ref<boolean>
) {
    const storage = useLocalStorage()
    const storageKey = `library-view-${kind}`
    const chosen = ref<LibraryView>(storage.getItem<LibraryView>(storageKey) ?? 'arr')
    const hasFolders = ref(false)

    const view = computed({
        get: (): LibraryView => {
            if (!hasFolders.value) return 'arr'
            return isArrConfigured.value ? chosen.value : 'folders'
        },
        set: (value: LibraryView) => {
            chosen.value = value
            storage.setItem(storageKey, value)
        }
    })

    onMounted(async () => {
        const sourceType = kind === 'Movie' ? 'MovieRoot' : 'ShowRoot'
        const sources = await services.customSources.getSources()
        hasFolders.value = sources.some((source) => source.sourceType === sourceType)
    })

    return { view, showSwitch: computed(() => hasFolders.value && isArrConfigured.value) }
}
