<template>
    <div class="w-full">
        <div class="bg-tertiary flex flex-wrap items-center justify-between gap-2 p-4">
            <input
                v-model="search"
                type="search"
                :placeholder="translate('common.searchMedia')"
                :aria-label="translate('common.searchMedia')"
                class="bg-primary border-field focus:ring-accent text-primary-content w-full rounded-md border px-3 py-1 text-sm outline-hidden focus:ring-2 md:w-96" />
            <router-link :to="{ name: 'integration-settings' }" class="text-sm underline">
                {{ translate('folders.manage') }}
            </router-link>
        </div>

        <p v-if="isLoaded && groups.length === 0" class="text-secondary-content p-4 text-sm">
            {{ translate(search ? 'folders.noMatches' : 'folders.empty') }}
        </p>

        <div v-for="group in groups" :key="group.title" class="px-4">
            <h2 v-if="group.title" class="text-primary-content pt-4 pb-1 font-semibold">
                {{ group.title }}
            </h2>
            <ul>
                <li
                    v-for="item in group.items"
                    :key="item.id"
                    class="border-field hover:bg-secondary/50 flex flex-wrap items-center gap-x-4 gap-y-2 border-b py-2">
                    <div class="min-w-0 flex-1 basis-64">
                        <p class="truncate">{{ item.title }}</p>
                        <p class="text-secondary-content/70 truncate text-xs" :title="item.path">
                            {{ item.sourceName }} · {{ item.relativePath }}
                        </p>
                    </div>
                    <TranslationStateBadge
                        :state="item.translationState ?? TRANSLATION_STATE.UNKNOWN"
                        show-label />
                    <p class="text-secondary-content w-44 text-xs" role="status">
                        {{ messages[item.id] }}
                    </p>
                    <label class="flex items-center gap-2 text-xs">
                        <ToggleButton
                            size="small"
                            :model-value="item.excludeFromTranslation"
                            @toggle:update="toggleExcluded(item)">
                            {{ translate('movies.exclude') }}
                        </ToggleButton>
                    </label>
                    <button
                        type="button"
                        class="cursor-pointer text-lg leading-none"
                        :class="item.isPriority ? 'text-amber-400' : 'text-secondary-content/40'"
                        :aria-pressed="item.isPriority"
                        :title="translate('movies.priority')"
                        @click="togglePriority(item)">
                        ★
                    </button>
                    <button
                        type="button"
                        :class="buttonClass"
                        :disabled="busy.has(item.id) || item.excludeFromTranslation"
                        @click="translateItem(item, false)">
                        {{ translate('movies.translateNow') }}
                    </button>
                    <button
                        type="button"
                        :class="buttonClass"
                        :disabled="busy.has(item.id) || item.excludeFromTranslation"
                        @click="translateItem(item, true)">
                        {{ translate('folders.recreate') }}
                    </button>
                </li>
            </ul>
        </div>
    </div>
</template>

<script setup lang="ts">
import { computed, onMounted, onUnmounted, reactive, ref } from 'vue'
import services from '@/services'
import {
    normalizeTranslationState,
    TRANSLATION_STATE,
    type ICustomMediaItem,
    type ICustomSource
} from '@/ts'
import ToggleButton from '@/components/common/ToggleButton.vue'
import TranslationStateBadge from '@/components/common/TranslationStateBadge.vue'
import { useI18n } from '@/plugins/i18n'

type Item = ICustomMediaItem & { sourceName: string }

const props = defineProps<{
    kind: ICustomMediaItem['itemKind']
}>()

const { translate } = useI18n()

const buttonClass =
    'border-field text-primary-content hover:bg-secondary cursor-pointer rounded-md border px-3 py-1 text-xs transition-colors disabled:cursor-not-allowed disabled:opacity-50'

const sources = ref<ICustomSource[]>([])
const isLoaded = ref(false)
const search = ref('')
const messages = reactive<Record<number, string>>({})
const busy = reactive(new Set<number>())
let refreshTimer: ReturnType<typeof setTimeout> | undefined
let isUnmounted = false

const byEpisode = (a: Item, b: Item) =>
    (a.seasonNumber ?? 0) - (b.seasonNumber ?? 0) ||
    (a.episodeNumber ?? 0) - (b.episodeNumber ?? 0) ||
    a.title.localeCompare(b.title)

/** Movies form one unnamed group; episodes are grouped by series. */
const groups = computed(() => {
    const needle = search.value.trim().toLowerCase()
    const items: Item[] = sources.value
        .flatMap((source) =>
            (source.items ?? []).map((item) => ({ ...item, sourceName: source.name }))
        )
        .filter((item) => item.itemKind === props.kind)
        .filter((item) => `${item.title} ${item.relativePath}`.toLowerCase().includes(needle))

    const grouped = new Map<string, Item[]>()
    for (const item of items) {
        const title = props.kind === 'Episode' ? (item.seriesTitle ?? item.sourceName) : ''
        grouped.set(title, [...(grouped.get(title) ?? []), item])
    }

    return [...grouped]
        .map(([title, members]) => ({ title, items: members.sort(byEpisode) }))
        .sort((a, b) => a.title.localeCompare(b.title))
})

const load = async () => {
    clearTimeout(refreshTimer)
    sources.value = await services.customSources.getSources()
    isLoaded.value = true

    const isWorking = groups.value.some((group) =>
        group.items.some(
            (item) =>
                normalizeTranslationState(item.translationState) === TRANSLATION_STATE.IN_PROGRESS
        )
    )
    if (isWorking && !isUnmounted) {
        refreshTimer = setTimeout(load, 5000)
    }
}

const translateItem = async (item: Item, recreate: boolean) => {
    busy.add(item.id)
    try {
        const result = await services.customSources.translate(item.id, recreate)
        messages[item.id] =
            result.translationsQueued > 0
                ? translate('folders.queued', { count: result.translationsQueued })
                : translate('folders.nothingToDo')
    } catch {
        messages[item.id] = translate('folders.translateFailed')
    } finally {
        busy.delete(item.id)
    }
    await load()
}

const toggleExcluded = async (item: Item) => {
    await services.customSources.setExcluded(item.id, !item.excludeFromTranslation)
    await load()
}

const togglePriority = async (item: Item) => {
    await services.customSources.setPriority(item.id, !item.isPriority)
    await load()
}

onMounted(load)

onUnmounted(() => {
    isUnmounted = true
    clearTimeout(refreshTimer)
})
</script>
