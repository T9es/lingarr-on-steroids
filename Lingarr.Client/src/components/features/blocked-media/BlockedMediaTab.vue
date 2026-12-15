<template>
    <div class="w-full">
        <div class="bg-tertiary flex items-center justify-between gap-2 p-4">
            <SearchComponent v-model="searchFilter" class="min-w-0 flex-1 md:flex-none" />
            <ReloadComponent :loading="loading" class="shrink-0" @toggle:update="load" />
        </div>

        <FilterChipBar
            :model-value="stateFilter"
            :chips="stateChips"
            :label="translate('translations.blockedFilterLabel')"
            @update:model-value="setStateFilter" />

        <div
            v-if="actionFeedback"
            role="status"
            class="mx-4 mb-2 flex items-center justify-between gap-2 rounded-md border px-3 py-2 text-sm"
            :class="
                actionFeedback.ok
                    ? 'border-success/40 bg-success-soft text-success'
                    : 'border-danger/40 bg-danger-soft text-danger'
            ">
            <span>{{ actionFeedback.message }}</span>
            <button
                type="button"
                class="cursor-pointer rounded p-0.5 opacity-80 hover:opacity-100"
                :aria-label="translate('common.close')"
                @click="actionFeedback = null">
                <TimesIcon class="size-4" />
            </button>
        </div>

        <div
            v-if="error"
            class="border-danger/40 bg-danger-soft text-danger mx-4 my-4 flex flex-wrap items-center justify-between gap-3 rounded-md border px-4 py-3 text-sm">
            <span>{{ error }}</span>
            <button
                type="button"
                class="border-danger/40 hover:bg-danger/15 cursor-pointer rounded-md border px-3 py-1 text-sm font-medium transition-colors"
                @click="load">
                {{ translate('common.retry') }}
            </button>
        </div>

        <div
            v-else-if="loading && !items.length"
            class="text-secondary-content flex items-center justify-center gap-2 px-4 py-16 text-center text-sm">
            <LoaderCircleIcon class="size-4 animate-spin" />
            <span>{{ translate('common.loading') }}</span>
        </div>

        <div
            v-else-if="!items.length"
            class="text-secondary-content flex flex-col items-center gap-3 px-4 py-16 text-center">
            <p v-if="isNarrowed">{{ translate('library.empty.noMatch') }}</p>
            <p v-else>{{ translate('translations.noBlockedMedia') }}</p>
            <button
                v-if="isNarrowed"
                type="button"
                class="border-field hover:bg-secondary text-primary-content cursor-pointer rounded-md border px-3 py-1.5 text-sm transition-colors"
                @click="clearFilters">
                {{ translate('library.empty.clear') }}
            </button>
        </div>

        <div v-else>
            <div class="border-field border-t">
                <BlockedMediaRow
                    v-for="item in items"
                    :key="itemKey(item)"
                    :item="item"
                    :action-label="primaryActionLabel(item)"
                    :busy="actionInFlight === itemKey(item)"
                    :disabled="actionInFlight !== null && actionInFlight !== itemKey(item)"
                    @open="selectedKey = itemKey(item)"
                    @action="runPrimaryAction(item)" />
            </div>

            <PaginationComponent
                v-if="pageData.totalCount > pageData.pageSize"
                v-model="paginationFilter"
                :total-count="pageData.totalCount"
                :page-size="pageData.pageSize" />
        </div>

        <BlockedMediaDetail
            :item="selectedItem"
            :action-label="selectedItem ? primaryActionLabel(selectedItem) : ''"
            :busy="selectedItem !== null && actionInFlight === itemKey(selectedItem)"
            :disabled="
                actionInFlight !== null &&
                (selectedItem === null || actionInFlight !== itemKey(selectedItem))
            "
            :feedback="selectedFeedback"
            @close="selectedKey = null"
            @action="runPrimaryAction" />
    </div>
</template>

<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import {
    BlockedMediaStateFilter,
    IBlockedMediaItem,
    IBlockedMediaPage,
    IFilter,
    normalizeTranslationState,
    TRANSLATION_STATE
} from '@/ts'
import { useI18n } from '@/plugins/i18n'
import useDebounce from '@/composables/useDebounce'
import services from '@/services'
import FilterChipBar, { FilterChipOption } from '@/components/common/FilterChipBar.vue'
import PaginationComponent from '@/components/common/PaginationComponent.vue'
import ReloadComponent from '@/components/common/ReloadComponent.vue'
import SearchComponent from '@/components/common/SearchComponent.vue'
import BlockedMediaDetail from '@/components/features/blocked-media/BlockedMediaDetail.vue'
import BlockedMediaRow from '@/components/features/blocked-media/BlockedMediaRow.vue'
import LoaderCircleIcon from '@/components/icons/LoaderCircleIcon.vue'
import TimesIcon from '@/components/icons/TimesIcon.vue'

const props = defineProps<{
    active: boolean
}>()

const { translate } = useI18n()

const PAGE_SIZE = 50

const page = ref(1)
const searchInput = ref('')
const searchQuery = ref('')
const stateFilter = ref<BlockedMediaStateFilter>('all')
const pageData = ref<IBlockedMediaPage>({
    items: [],
    totalCount: 0,
    pageNumber: 1,
    pageSize: PAGE_SIZE,
    countsByState: {}
})
const loading = ref(false)
const error = ref<string | null>(null)
const actionInFlight = ref<string | null>(null)
const actionFeedback = ref<{ key: string; ok: boolean; message: string } | null>(null)
const selectedKey = ref<string | null>(null)

let loadRequestToken = 0

const items = computed(() => pageData.value.items)

const itemKey = (item: IBlockedMediaItem): string => `${item.mediaType}-${item.mediaId}`

const selectedItem = computed<IBlockedMediaItem | null>(() => {
    if (!selectedKey.value) {
        return null
    }
    return items.value.find((item) => itemKey(item) === selectedKey.value) ?? null
})

const selectedFeedback = computed(() => {
    if (!selectedItem.value || !actionFeedback.value) {
        return null
    }
    return actionFeedback.value.key === itemKey(selectedItem.value)
        ? { ok: actionFeedback.value.ok, message: actionFeedback.value.message }
        : null
})

const isNarrowed = computed(
    () => stateFilter.value !== 'all' || searchInput.value.trim().length > 0
)

let searchGeneration = 0

const applySearch = useDebounce((query: string, generation: number) => {
    if (generation !== searchGeneration) {
        return
    }
    searchQuery.value = query
    page.value = 1
    void load()
}, 300)

const searchFilter = computed<IFilter>({
    get: () => ({
        pageNumber: page.value,
        searchQuery: searchInput.value,
        sortBy: '',
        isAscending: true
    }),
    set: (value) => {
        const next = value.searchQuery ?? ''
        searchInput.value = next
        applySearch(next, ++searchGeneration)
    }
})

const paginationFilter = computed<IFilter>({
    get: () => ({
        pageNumber: page.value,
        searchQuery: searchQuery.value,
        sortBy: '',
        isAscending: true
    }),
    set: (value) => {
        page.value = value.pageNumber
        void load()
    }
})

const stateChips = computed<FilterChipOption[]>(() => {
    const counts = pageData.value.countsByState ?? {}
    const total = Object.values(counts).reduce((sum, count) => sum + count, 0)
    const ocrCount = counts.OcrBlocked ?? 0
    const failedCount = counts.Failed ?? 0
    return [
        {
            key: 'all',
            label: translate('translations.blockedStateAll'),
            count: total,
            alwaysVisible: true
        },
        {
            key: 'OcrBlocked',
            label: translate('translationState.ocrBlocked'),
            count: ocrCount,
            attention: ocrCount > 0
        },
        {
            key: 'Failed',
            label: translate('translationState.failed'),
            count: failedCount,
            attention: failedCount > 0
        },
        {
            key: 'Stale',
            label: translate('translationState.stale'),
            count: counts.Stale ?? 0
        },
        {
            key: 'AwaitingSource',
            label: translate('translationState.awaitingSource'),
            count: counts.AwaitingSource ?? 0
        }
    ]
})

const isOcrBlocked = (item: IBlockedMediaItem): boolean =>
    normalizeTranslationState(item.translationState) === TRANSLATION_STATE.OCR_BLOCKED

const canRetryOcr = (item: IBlockedMediaItem): boolean =>
    isOcrBlocked(item) && item.streamIndex != null

const primaryActionLabel = (item: IBlockedMediaItem): string => {
    if (!canRetryOcr(item)) {
        return translate('translations.recheck')
    }

    return item.ocrPassesCurrentThreshold
        ? translate('translations.recheck')
        : translate('translations.retryOcr')
}

const load = async () => {
    const token = ++loadRequestToken
    loading.value = true
    error.value = null
    try {
        const result = await services.blockedMedia.getBlockedMedia({
            page: page.value,
            pageSize: PAGE_SIZE,
            state: stateFilter.value === 'all' ? undefined : stateFilter.value,
            searchQuery: searchQuery.value.trim() || undefined
        })
        if (token !== loadRequestToken) {
            return
        }
        pageData.value = result
        page.value = result.pageNumber
        if (
            selectedKey.value &&
            !result.items.some((item) => itemKey(item) === selectedKey.value)
        ) {
            selectedKey.value = null
        }
    } catch (loadError) {
        if (token !== loadRequestToken) {
            return
        }
        console.error('Failed to load blocked media', loadError)
        error.value = translate('translations.loadBlockedMediaError')
    } finally {
        if (token === loadRequestToken) {
            loading.value = false
        }
    }
}

const setStateFilter = (value: string) => {
    const next = value as BlockedMediaStateFilter
    if (stateFilter.value === next) {
        return
    }

    stateFilter.value = next
    page.value = 1
    actionFeedback.value = null
    void load()
}

const clearFilters = () => {
    ++searchGeneration
    stateFilter.value = 'all'
    searchInput.value = ''
    searchQuery.value = ''
    page.value = 1
    actionFeedback.value = null
    void load()
}

const runPrimaryAction = async (item: IBlockedMediaItem) => {
    const key = itemKey(item)
    if (actionInFlight.value != null) {
        return
    }

    actionInFlight.value = key
    actionFeedback.value = null

    try {
        let message: string
        if (canRetryOcr(item)) {
            const result = await services.subtitle.queueOcr(
                item.mediaType,
                item.mediaId,
                item.streamIndex as number
            )
            message =
                result.status === 'Succeeded'
                    ? translate('translations.recheckQueued')
                    : translate('translations.ocrRetryQueued')
        } else {
            await services.blockedMedia.recheck(item.mediaType, item.mediaId)
            message = translate('translations.recheckQueued')
        }

        actionFeedback.value = { key, ok: true, message }
        await load()
    } catch (actionFailure) {
        console.error('Failed to run blocked media action', actionFailure)
        actionFeedback.value = {
            key,
            ok: false,
            message: translate('translations.recheckError')
        }
    } finally {
        actionInFlight.value = null
    }
}

watch(
    () => props.active,
    (active) => {
        if (active) {
            void load()
        }
    }
)

onMounted(() => {
    if (props.active) {
        void load()
    }
})
</script>
