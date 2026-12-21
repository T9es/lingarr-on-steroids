import { computed, Ref, ref } from 'vue'
import { ILibraryItem, normalizeTranslationState, TRANSLATION_STATE } from '@/ts'
import { useI18n } from '@/plugins/i18n'
import { useSettingStore } from '@/store/setting'
import { savedInstances } from '@/utils/instances'
import type { ArrType } from '@/utils/instanceBrand'

export interface ICopyGroup<T extends ILibraryItem> {
    key: string
    title: string
    items: T[]
}

/**
 * The same title in more than one Radarr or Sonarr is one line in the list, opened on request.
 * `keyOf` decides what makes two items the same title.
 */
export default function useLibraryCopies<T extends ILibraryItem>(
    items: Ref<T[]>,
    arr: ArrType,
    keyOf: (item: T) => string
) {
    const { translate } = useI18n()
    const settingStore = useSettingStore()

    const groups = computed<ICopyGroup<T>[]>(() => {
        const byKey = new Map<string, ICopyGroup<T>>()
        for (const item of items.value) {
            const key = keyOf(item)
            const group = byKey.get(key) ?? { key, title: item.title, items: [] }
            group.items.push(item)
            byKey.set(key, group)
        }
        return [...byKey.values()]
    })

    // Names the instance an item came from, but only when there is more than one to tell apart.
    const instances = computed(() => savedInstances(settingStore.getSetting, arr))
    const instanceLabel = (item: T): string | undefined => {
        if (instances.value.length < 2) return undefined
        const id = item.sourceInstanceId ?? 'default'
        return instances.value.find((instance) => instance.id === id)?.name ?? id
    }

    // Naming the instance on every row would be noise; it only tells copies of one title apart.
    const copyIds = computed(
        () =>
            new Set(
                groups.value
                    .filter((group) => group.items.length > 1)
                    .flatMap((group) => group.items.map((item) => item.id))
            )
    )
    const duplicateLabel = (item: T): string | undefined =>
        copyIds.value.has(item.id) ? instanceLabel(item) : undefined

    const expanded = ref<Set<string>>(new Set())
    const isExpanded = (key: string): boolean => expanded.value.has(key)
    const toggle = (key: string) => {
        if (!expanded.value.delete(key)) expanded.value.add(key)
    }

    const summaryOf = (copies: T[]): string => {
        const states = copies.map((item) => normalizeTranslationState(item.translationState))
        const failed = states.filter((state) => state === TRANSLATION_STATE.FAILED).length
        const pending = states.filter((state) => state === TRANSLATION_STATE.PENDING).length

        if (states.every((state) => state === TRANSLATION_STATE.COMPLETE)) {
            return translate('library.group.allTranslated')
        }
        if (failed > 0) return translate('library.group.failed').format({ count: failed })
        if (pending > 0) return translate('library.group.pending').format({ count: pending })
        return translate('library.group.mixed')
    }

    return { groups, instanceLabel, duplicateLabel, isExpanded, toggle, summaryOf }
}
