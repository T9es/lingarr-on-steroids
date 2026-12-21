import { ref, watch } from 'vue'
import { useLocalStorage } from '@/composables/useLocalStorage'

export type LibraryLayout = 'list' | 'grid'

/** A poster grid fits more on a page than rows do. */
export const LIBRARY_PAGE_SIZE: Record<LibraryLayout, number> = { list: 24, grid: 36 }

/** Whether a library page shows rows or a grid of posters. The choice is kept per kind of media. */
export default function useLibraryLayout(kind: 'Movie' | 'Show') {
    const storage = useLocalStorage()
    const storageKey = `library-layout-${kind}`
    const stored = storage.getItem<LibraryLayout>(storageKey)
    const layout = ref<LibraryLayout>(stored === 'grid' ? 'grid' : 'list')

    watch(layout, (value) => storage.setItem(storageKey, value))

    return layout
}
