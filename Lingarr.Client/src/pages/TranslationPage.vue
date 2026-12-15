<template>
    <PageLayout>
        <div class="w-full">
            <nav
                class="bg-secondary flex gap-1 px-4 pt-2"
                :aria-label="translate('translations.tabNavigation')">
                <button
                    type="button"
                    class="cursor-pointer border-b-2 px-4 py-2 text-sm font-medium transition-colors"
                    :class="
                        activeTab === 'list'
                            ? 'border-accent text-primary-content'
                            : 'text-secondary-content/70 hover:text-primary-content border-transparent'
                    "
                    :aria-pressed="activeTab === 'list'"
                    @click="setActiveTab('list')">
                    {{ translate('translations.tabList') }}
                </button>
                <button
                    type="button"
                    class="cursor-pointer border-b-2 px-4 py-2 text-sm font-medium transition-colors"
                    :class="
                        activeTab === 'blocked'
                            ? 'border-accent text-primary-content'
                            : 'text-secondary-content/70 hover:text-primary-content border-transparent'
                    "
                    :aria-pressed="activeTab === 'blocked'"
                    @click="setActiveTab('blocked')">
                    {{ translate('translations.tabBlocked') }}
                </button>
            </nav>

            <div v-show="activeTab === 'list'">
                <div class="bg-tertiary flex flex-wrap items-center justify-between gap-2 p-4">
                    <SearchComponent v-model="filter" />
                    <div class="flex w-full items-center gap-2 md:w-fit md:gap-3">
                        <SortControls
                            v-model="filter"
                            :options="[
                                {
                                    label: translate('common.sortByQueue'),
                                    value: 'Queue'
                                },
                                {
                                    label: translate('common.sortByAdded'),
                                    value: 'CreatedAt'
                                },
                                {
                                    label: translate('common.sortByTitle'),
                                    value: 'Title'
                                }
                            ]" />
                        <ReloadComponent
                            :loading="reloading"
                            class="ml-auto md:ml-0"
                            @toggle:update="reloadAll" />
                    </div>
                </div>

                <FilterChipBar
                    :model-value="statusFilter"
                    :chips="statusChips"
                    :label="translate('translations.filterLabel')"
                    @update:model-value="setStatusFilter" />

                <div
                    v-if="retryResultBanner"
                    role="status"
                    class="border-field bg-secondary text-secondary-content mx-4 mb-2 flex items-center justify-between gap-2 rounded-md border px-3 py-2 text-sm">
                    <span>
                        {{
                            translate('translations.retryResultSummary', {
                                retried: retryResultBanner.retried,
                                blocked: retryResultBanner.blocked
                            })
                        }}
                    </span>
                    <button
                        type="button"
                        class="cursor-pointer rounded p-0.5 opacity-80 hover:opacity-100"
                        :aria-label="translate('common.close')"
                        @click="retryResultBanner = null">
                        <TimesIcon class="size-4" />
                    </button>
                </div>

                <div
                    v-if="initialLoading && !hasAnyVisibleItems"
                    class="text-secondary-content flex items-center justify-center gap-2 px-4 py-16 text-center text-sm">
                    <LoaderCircleIcon class="size-4 animate-spin" />
                    <span>{{ translate('common.loading') }}</span>
                </div>

                <div
                    v-else-if="!hasAnyVisibleItems"
                    class="text-secondary-content flex flex-col items-center gap-3 px-4 py-16 text-center">
                    <p v-if="isNarrowed">{{ translate('library.empty.noMatch') }}</p>
                    <p v-else>{{ translate('translations.emptyAll') }}</p>
                    <button
                        v-if="isNarrowed"
                        type="button"
                        class="border-field hover:bg-secondary text-primary-content cursor-pointer rounded-md border px-3 py-1.5 text-sm transition-colors"
                        @click="clearFilters">
                        {{ translate('library.empty.clear') }}
                    </button>
                </div>

                <div v-else class="space-y-4 pb-4">
                    <section v-if="showInProgressSection">
                        <div
                            class="border-field bg-secondary/40 flex flex-wrap items-center justify-between gap-2 border-y px-4 py-2">
                            <div class="flex items-center gap-2">
                                <h2
                                    class="text-secondary-content text-xs font-semibold tracking-wide uppercase">
                                    {{ translate('common.statusInProgress') }}
                                </h2>
                                <span class="text-secondary-content text-xs tabular-nums">
                                    {{
                                        inProgressRequests.length !== inProgressTotalCount
                                            ? `${inProgressRequests.length} / ${inProgressTotalCount}`
                                            : inProgressRequests.length
                                    }}
                                </span>
                            </div>
                        </div>

                        <TranslationRequestRow
                            v-for="item in visibleInProgressRequests"
                            :key="`active-${item.id}`"
                            :item="item"
                            :busy="isRequestBusy(item.id)"
                            @open="openDetail(item)"
                            @action="(action) => handleAction(item, action)" />

                        <div
                            v-if="inProgressTotalCount > visibleInProgressRequests.length"
                            class="text-secondary-content flex flex-col items-center gap-1.5 py-3 text-center text-xs">
                            <button
                                v-if="visibleInProgressRequests.length < inProgressRequests.length"
                                type="button"
                                class="text-accent cursor-pointer hover:underline"
                                @click="showMoreInProgress">
                                {{ translate('common.showMore') }}
                            </button>
                            <span class="tabular-nums">
                                {{ visibleInProgressRequests.length }} /
                                {{ inProgressTotalCount }}
                                {{ translate('common.items') }}
                            </span>
                        </div>
                    </section>

                    <section v-if="showFailedSection">
                        <div
                            class="border-field bg-secondary/40 flex flex-wrap items-center justify-between gap-2 border-y px-4 py-2">
                            <div class="flex items-center gap-2">
                                <h2
                                    class="text-secondary-content text-xs font-semibold tracking-wide uppercase">
                                    {{ translate('common.statusFailed') }}
                                </h2>
                                <span class="text-secondary-content text-xs tabular-nums">
                                    {{
                                        failedRequests.length !== failedTotalCount
                                            ? `${failedRequests.length} / ${failedTotalCount}`
                                            : failedRequests.length
                                    }}
                                </span>
                            </div>
                            <div v-if="failedTotalCount" class="flex flex-wrap items-center gap-2">
                                <button
                                    type="button"
                                    class="border-accent bg-accent/20 text-primary-content hover:bg-accent/35 focus-visible:ring-accent cursor-pointer rounded-md border px-2.5 py-1 text-xs transition-colors focus-visible:ring-2 focus-visible:outline-hidden disabled:cursor-not-allowed disabled:opacity-60"
                                    :disabled="retryingFailed || removingFailed"
                                    @click="retryAllFailed">
                                    {{ translate('common.retry') }} ({{ failedTotalCount }})
                                </button>
                                <button
                                    type="button"
                                    class="border-danger/40 text-danger hover:bg-danger-soft focus-visible:ring-accent cursor-pointer rounded-md border px-2.5 py-1 text-xs transition-colors focus-visible:ring-2 focus-visible:outline-hidden disabled:cursor-not-allowed disabled:opacity-60"
                                    :disabled="removingFailed || retryingFailed"
                                    @click="showRemoveConfirm = true">
                                    {{ translate('translations.removeAllFailed') }}
                                    ({{ failedTotalCount }})
                                </button>
                            </div>
                        </div>

                        <TranslationRequestRow
                            v-for="item in visibleFailedRequests"
                            :key="`failed-${item.id}`"
                            :item="item"
                            :busy="isRequestBusy(item.id)"
                            @open="openDetail(item)"
                            @action="(action) => handleAction(item, action)" />

                        <div
                            v-if="failedTotalCount > visibleFailedRequests.length"
                            class="text-secondary-content flex flex-col items-center gap-1.5 py-3 text-center text-xs">
                            <button
                                v-if="visibleFailedRequests.length < failedRequests.length"
                                type="button"
                                class="text-accent cursor-pointer hover:underline"
                                @click="showMoreFailed">
                                {{ translate('common.showMore') }}
                            </button>
                            <span class="tabular-nums">
                                {{ visibleFailedRequests.length }} / {{ failedTotalCount }}
                                {{ translate('common.items') }}
                            </span>
                        </div>
                    </section>

                    <section v-if="showQueuedSection">
                        <div
                            class="border-field bg-secondary/40 flex flex-wrap items-center justify-between gap-2 border-y px-4 py-2">
                            <div class="flex items-center gap-2">
                                <h2
                                    class="text-secondary-content text-xs font-semibold tracking-wide uppercase">
                                    {{ translate('common.statusPending') }}
                                </h2>
                                <span class="text-secondary-content text-xs tabular-nums">
                                    {{ translationRequests.totalCount }}
                                </span>
                            </div>

                            <div class="flex flex-wrap items-center gap-2">
                                <template v-if="isSelectMode">
                                    <label
                                        class="text-secondary-content flex cursor-pointer items-center gap-1.5 text-xs">
                                        <CheckboxComponent
                                            :model-value="translationRequestStore.selectAll"
                                            @change="translationRequestStore.toggleSelectAll()" />
                                        <span>{{ translate('translations.selectAll') }}</span>
                                    </label>
                                    <button
                                        type="button"
                                        class="border-danger/40 text-danger hover:bg-danger-soft focus-visible:ring-accent cursor-pointer rounded-md border px-2.5 py-1 text-xs transition-colors focus-visible:ring-2 focus-visible:outline-hidden disabled:cursor-not-allowed disabled:opacity-60"
                                        :disabled="
                                            !translationRequestStore.selectedRequests.length ||
                                            deletingSelected
                                        "
                                        @click="handleDeleteSelected">
                                        {{ translate('translations.delete') }}
                                        ({{ translationRequestStore.selectedRequests.length }})
                                    </button>
                                    <button
                                        type="button"
                                        class="border-field text-primary-content hover:bg-secondary focus-visible:ring-accent cursor-pointer rounded-md border px-2.5 py-1 text-xs transition-colors focus-visible:ring-2 focus-visible:outline-hidden"
                                        @click="toggleSelectMode">
                                        {{ translate('translations.cancel') }}
                                    </button>
                                </template>
                                <template v-else>
                                    <button
                                        type="button"
                                        class="border-field text-primary-content hover:bg-secondary focus-visible:ring-accent cursor-pointer rounded-md border px-2.5 py-1 text-xs transition-colors focus-visible:ring-2 focus-visible:outline-hidden disabled:cursor-not-allowed disabled:opacity-60"
                                        :disabled="reenqueuingQueued"
                                        @click="reenqueueQueued">
                                        {{ translate('translations.reenqueueQueue') }}
                                    </button>
                                    <button
                                        type="button"
                                        class="border-field text-primary-content hover:bg-secondary focus-visible:ring-accent cursor-pointer rounded-md border px-2.5 py-1 text-xs transition-colors focus-visible:ring-2 focus-visible:outline-hidden disabled:cursor-not-allowed disabled:opacity-60"
                                        :disabled="cancellingQueued"
                                        @click="cancelAllQueued">
                                        {{ translate('translations.cancelAll') }}
                                    </button>
                                    <button
                                        type="button"
                                        class="border-field text-primary-content hover:bg-secondary focus-visible:ring-accent cursor-pointer rounded-md border px-2.5 py-1 text-xs transition-colors focus-visible:ring-2 focus-visible:outline-hidden"
                                        @click="toggleSelectMode">
                                        {{ translate('translations.select') }}
                                    </button>
                                </template>
                            </div>
                        </div>

                        <TranslationRequestRow
                            v-for="item in queuedRequests"
                            :key="`queued-${item.id}`"
                            :item="item"
                            :selectable="isSelectMode"
                            :selected="isRequestSelected(item.id)"
                            :busy="isRequestBusy(item.id)"
                            @open="openDetail(item)"
                            @toggle-select="translationRequestStore.toggleSelect(item)"
                            @action="(action) => handleAction(item, action)" />

                        <PaginationComponent
                            v-if="translationRequests.totalCount > translationRequests.pageSize"
                            v-model="filter"
                            :total-count="translationRequests.totalCount"
                            :page-size="translationRequests.pageSize" />
                    </section>
                </div>
            </div>

            <div v-if="hasOpenedBlockedTab" v-show="activeTab === 'blocked'">
                <BlockedMediaTab :active="activeTab === 'blocked'" />
            </div>

            <Teleport to="body">
                <div
                    v-if="showRemoveConfirm"
                    class="fixed inset-0 z-50 flex items-center justify-center bg-black/50 p-4"
                    @click.self="showRemoveConfirm = false">
                    <div
                        role="dialog"
                        aria-modal="true"
                        :aria-label="translate('translations.removeAllFailed')"
                        class="bg-primary border-field text-primary-content w-full max-w-sm rounded-lg border p-6 shadow-2xl">
                        <h3 class="mb-2 text-base font-semibold">
                            {{ translate('translations.removeAllFailed') }}
                        </h3>
                        <p class="text-secondary-content mb-5 text-sm leading-relaxed">
                            {{ translate('translations.removeAllFailedConfirm') }}
                        </p>
                        <div class="flex justify-end gap-2">
                            <button
                                type="button"
                                class="border-field text-secondary-content hover:bg-secondary hover:text-primary-content focus-visible:ring-accent cursor-pointer rounded-md border px-3 py-1.5 text-sm transition-colors focus-visible:ring-2 focus-visible:outline-hidden"
                                @click="showRemoveConfirm = false">
                                {{ translate('common.cancel') }}
                            </button>
                            <button
                                type="button"
                                class="border-danger/40 bg-danger-soft text-danger hover:bg-danger/25 focus-visible:ring-accent cursor-pointer rounded-md border px-3 py-1.5 text-sm font-medium transition-colors focus-visible:ring-2 focus-visible:outline-hidden"
                                @click="removeAllFailed">
                                {{ translate('common.confirm') }}
                            </button>
                        </div>
                    </div>
                </div>
            </Teleport>

            <TranslationRequestDetail
                :request="selectedRequest"
                :busy="selectedRequest !== null && isRequestBusy(selectedRequest.id)"
                @close="selectedRequestId = null"
                @action="handleAction"
                @review-missing="openCompareForFailed"
                @run-test="runTestForItem" />

            <CompletedTranslationCompareModal
                :is-open="failedCompareModalOpen"
                :translation-request-id="selectedFailedRequestId"
                @close="closeFailedCompareModal"
                @accepted="handleFailedCompareAccepted" />
        </div>
    </PageLayout>
</template>

<script setup lang="ts">
import { ComputedRef, computed, onMounted, onUnmounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import {
    Hub,
    IFilter,
    IPagedResult,
    IRequestProgress,
    ITranslationRequest,
    TRANSLATION_ACTIONS,
    TRANSLATION_STATUS
} from '@/ts'
import { useTranslationRequestStore } from '@/store/translationRequest'
import { useSignalR } from '@/composables/useSignalR'
import useDebounce from '@/composables/useDebounce'
import { useI18n } from '@/plugins/i18n'
import CheckboxComponent from '@/components/common/CheckboxComponent.vue'
import FilterChipBar, { FilterChipOption } from '@/components/common/FilterChipBar.vue'
import PaginationComponent from '@/components/common/PaginationComponent.vue'
import ReloadComponent from '@/components/common/ReloadComponent.vue'
import SearchComponent from '@/components/common/SearchComponent.vue'
import SortControls from '@/components/common/SortControls.vue'
import BlockedMediaTab from '@/components/features/blocked-media/BlockedMediaTab.vue'
import CompletedTranslationCompareModal from '@/components/features/translation-compare/CompletedTranslationCompareModal.vue'
import TranslationRequestDetail from '@/components/features/translations/TranslationRequestDetail.vue'
import TranslationRequestRow from '@/components/features/translations/TranslationRequestRow.vue'
import LoaderCircleIcon from '@/components/icons/LoaderCircleIcon.vue'
import TimesIcon from '@/components/icons/TimesIcon.vue'
import PageLayout from '@/components/layout/PageLayout.vue'

type TranslationTab = 'list' | 'blocked'
type StatusFilterKey = 'all' | 'inProgress' | 'failed' | 'queued'

const REQUEST_RENDER_PAGE_SIZE = 50
const RESUME_SYNC_THROTTLE_MS = 1000

const { translate } = useI18n()
const router = useRouter()
const signalR = useSignalR()
const hubConnection = ref<Hub>()
const translationRequestStore = useTranslationRequestStore()

const activeTab = ref<TranslationTab>('list')
const hasOpenedBlockedTab = ref(false)
const statusFilter = ref<StatusFilterKey>('all')
const initialLoading = ref(true)
const reloading = ref(false)
const retryingFailed = ref(false)
const removingFailed = ref(false)
const showRemoveConfirm = ref(false)
const reenqueuingQueued = ref(false)
const cancellingQueued = ref(false)
const deletingSelected = ref(false)
const isSelectMode = ref(false)
const retryResultBanner = ref<{ retried: number; blocked: number } | null>(null)
const failedCompareModalOpen = ref(false)
const selectedFailedRequestId = ref<number | null>(null)
const selectedRequestId = ref<number | null>(null)
const busyRequestIds = ref<number[]>([])

const visibleInProgressCount = ref(REQUEST_RENDER_PAGE_SIZE)
const visibleFailedCount = ref(REQUEST_RENDER_PAGE_SIZE)

const translationRequests: ComputedRef<IPagedResult<ITranslationRequest>> = computed(
    () => translationRequestStore.getTranslationRequests
)

const inProgressRequests = computed(() => translationRequestStore.getInProgressRequests)
const inProgressTotalCount = computed(() => translationRequestStore.inProgressTotalCount)
const visibleInProgressRequests = computed(() =>
    inProgressRequests.value.slice(0, visibleInProgressCount.value)
)

const failedRequests = computed(() => translationRequestStore.getFailedRequests)
const failedTotalCount = computed(() => translationRequestStore.failedTotalCount)
const visibleFailedRequests = computed(() =>
    failedRequests.value.slice(0, visibleFailedCount.value)
)

const queuedRequests = computed(() =>
    translationRequests.value.items.filter(
        (request) => request.status === TRANSLATION_STATUS.PENDING
    )
)

const totalRequestCount = computed(
    () => inProgressTotalCount.value + failedTotalCount.value + translationRequests.value.totalCount
)

const statusChips = computed<FilterChipOption[]>(() => [
    {
        key: 'all',
        label: translate('translations.allRequests'),
        count: totalRequestCount.value,
        alwaysVisible: true
    },
    {
        key: 'inProgress',
        label: translate('common.statusInProgress'),
        count: inProgressTotalCount.value
    },
    {
        key: 'failed',
        label: translate('common.statusFailed'),
        count: failedTotalCount.value,
        attention: failedTotalCount.value > 0
    },
    {
        key: 'queued',
        label: translate('common.statusPending'),
        count: translationRequests.value.totalCount
    }
])

const showInProgressSection = computed(
    () =>
        (statusFilter.value === 'all' || statusFilter.value === 'inProgress') &&
        inProgressRequests.value.length > 0
)

const showFailedSection = computed(
    () =>
        (statusFilter.value === 'all' || statusFilter.value === 'failed') &&
        failedRequests.value.length > 0
)

const showQueuedSection = computed(
    () =>
        (statusFilter.value === 'all' || statusFilter.value === 'queued') &&
        queuedRequests.value.length > 0
)

const hasAnyVisibleItems = computed(
    () => showInProgressSection.value || showFailedSection.value || showQueuedSection.value
)

const isNarrowed = computed(
    () =>
        statusFilter.value !== 'all' || Boolean(translationRequestStore.filter.searchQuery?.trim())
)

const selectedRequest = computed<ITranslationRequest | null>(() => {
    if (selectedRequestId.value === null) {
        return null
    }
    const id = selectedRequestId.value
    return (
        translationRequestStore.inProgressRequests.find((item) => item.id === id) ??
        translationRequestStore.failedRequests.find((item) => item.id === id) ??
        translationRequestStore.translationRequests.items.find((item) => item.id === id) ??
        null
    )
})

const searchInput = ref(translationRequestStore.filter.searchQuery ?? '')
let filterGeneration = 0

const applyFilter = useDebounce((value: IFilter, generation: number) => {
    if (generation !== filterGeneration) {
        return
    }
    void translationRequestStore.setFilter(value)
}, 300)

const filter: ComputedRef<IFilter> = computed({
    get: () => ({
        ...translationRequestStore.filter,
        searchQuery: searchInput.value
    }),
    set: (value: IFilter) => {
        searchInput.value = value.searchQuery ?? ''
        applyFilter(value, ++filterGeneration)
    }
})

watch(inProgressTotalCount, () => {
    visibleInProgressCount.value = REQUEST_RENDER_PAGE_SIZE
})

watch(failedTotalCount, () => {
    visibleFailedCount.value = REQUEST_RENDER_PAGE_SIZE
})

watch(selectedRequest, (request) => {
    if (selectedRequestId.value !== null && !request) {
        selectedRequestId.value = null
    }
})

watch(queuedRequests, (items) => {
    if (items.length === 0 && isSelectMode.value) {
        isSelectMode.value = false
        translationRequestStore.clearSelection()
    }
})

const isRequestBusy = (id: number): boolean => busyRequestIds.value.includes(id)

const isRequestSelected = (id: number): boolean =>
    translationRequestStore.selectedRequests.some((request) => request.id === id)

const setBusy = (id: number, busy: boolean) => {
    if (busy) {
        if (!busyRequestIds.value.includes(id)) {
            busyRequestIds.value = [...busyRequestIds.value, id]
        }
        return
    }
    busyRequestIds.value = busyRequestIds.value.filter((entry) => entry !== id)
}

const openDetail = (item: ITranslationRequest) => {
    selectedRequestId.value = item.id
}

const setActiveTab = (tab: TranslationTab) => {
    activeTab.value = tab
    if (tab === 'blocked') {
        hasOpenedBlockedTab.value = true
    }
}

const setStatusFilter = (value: string) => {
    statusFilter.value = value as StatusFilterKey
}

const clearFilters = () => {
    ++filterGeneration
    statusFilter.value = 'all'
    searchInput.value = ''
    void translationRequestStore.setFilter({
        ...translationRequestStore.filter,
        searchQuery: '',
        pageNumber: 1
    })
}

const reloadAll = async () => {
    reloading.value = true
    try {
        await translationRequestStore.forceRefreshSections()
    } finally {
        reloading.value = false
    }
}

const showMoreInProgress = () => {
    visibleInProgressCount.value += REQUEST_RENDER_PAGE_SIZE
}

const showMoreFailed = () => {
    visibleFailedCount.value += REQUEST_RENDER_PAGE_SIZE
}

const setRetryResultBanner = (retried: number, blocked: number) => {
    retryResultBanner.value = { retried, blocked }
}

const handleAction = async (
    translationRequest: ITranslationRequest,
    action: TRANSLATION_ACTIONS
) => {
    if (isRequestBusy(translationRequest.id)) {
        return
    }

    setBusy(translationRequest.id, true)
    try {
        switch (action) {
            case TRANSLATION_ACTIONS.CANCEL:
                await translationRequestStore.cancel(translationRequest)
                await translationRequestStore.forceRefreshSections()
                return
            case TRANSLATION_ACTIONS.REMOVE:
                await translationRequestStore.remove(translationRequest)
                await translationRequestStore.forceRefreshSections()
                return
            case TRANSLATION_ACTIONS.RETRY: {
                const result = await translationRequestStore.retry(translationRequest)
                setRetryResultBanner(result.retried ? 1 : 0, result.blockedByActiveRequest ? 1 : 0)
                await translationRequestStore.forceRefreshSections()
                return
            }
            default:
                console.error('unknown translation request action: ' + action)
        }
    } finally {
        setBusy(translationRequest.id, false)
    }
}

const openCompareForFailed = (item: ITranslationRequest) => {
    selectedFailedRequestId.value = item.id
    failedCompareModalOpen.value = true
}

const closeFailedCompareModal = () => {
    failedCompareModalOpen.value = false
    selectedFailedRequestId.value = null
}

const handleFailedCompareAccepted = async () => {
    closeFailedCompareModal()
    await translationRequestStore.forceRefreshSections()
}

const retryAllFailed = async () => {
    if (!failedTotalCount.value || retryingFailed.value) return

    retryingFailed.value = true
    try {
        const result = await translationRequestStore.retryAllFailed()
        setRetryResultBanner(result.retried, result.blockedByActiveRequest)
        await translationRequestStore.forceRefreshSections()
    } finally {
        retryingFailed.value = false
    }
}

const removeAllFailed = async () => {
    if (!failedTotalCount.value || removingFailed.value) return

    showRemoveConfirm.value = false
    removingFailed.value = true
    try {
        await translationRequestStore.removeAllFailed()
        await translationRequestStore.forceRefreshSections()
    } finally {
        removingFailed.value = false
    }
}

const reenqueueQueued = async () => {
    if (!queuedRequests.value.length || reenqueuingQueued.value) return

    reenqueuingQueued.value = true
    try {
        await translationRequestStore.reenqueueQueued(false)
    } catch (error) {
        console.error('Failed to re-enqueue queued translation requests', error)
    } finally {
        reenqueuingQueued.value = false
    }
}

const cancelAllQueued = async () => {
    if (!queuedRequests.value.length || cancellingQueued.value) return

    cancellingQueued.value = true
    try {
        await translationRequestStore.cancelAllQueued(true)
    } catch (error) {
        console.error('Failed to cancel queued translation requests', error)
    } finally {
        cancellingQueued.value = false
    }
}

const toggleSelectMode = () => {
    isSelectMode.value = !isSelectMode.value
    if (!isSelectMode.value) {
        translationRequestStore.clearSelection()
    }
}

const handleDeleteSelected = async () => {
    if (!translationRequestStore.getSelectedRequests.length || deletingSelected.value) {
        return
    }
    deletingSelected.value = true
    try {
        for (const request of translationRequestStore.getSelectedRequests) {
            await translationRequestStore.remove(request)
        }
        translationRequestStore.clearSelection()
        await translationRequestStore.forceRefreshSections()
    } finally {
        deletingSelected.value = false
    }
}

const runTestForItem = (item: ITranslationRequest) => {
    if (!item.subtitleToTranslate && !(item.mediaId && item.mediaType)) return

    selectedRequestId.value = null
    router.push({
        name: 'services-settings',
        query: {
            try: '1',
            subtitlePath: item.subtitleToTranslate,
            mediaId: item.mediaId?.toString(),
            mediaType: item.mediaType,
            sourceLanguage: item.sourceLanguage,
            targetLanguage: item.targetLanguage,
            title: item.title
        }
    })
}

const handleRequestProgress = (requestProgress: IRequestProgress) => {
    translationRequestStore.queueProgressUpdate(requestProgress)
}

const handleRequestActive = ({ count }: { count: number }) => {
    translationRequestStore.handleRequestActive({ count })
}

let lastResumeSyncAt = 0

const syncTranslationPageState = () => {
    const now = Date.now()
    if (now - lastResumeSyncAt < RESUME_SYNC_THROTTLE_MS) {
        return
    }
    lastResumeSyncAt = now

    void signalR.ensureConnected('TranslationRequests')
    void translationRequestStore.forceRefreshSections()
}

const handlePageVisibilityOrOnline = () => {
    if (typeof document !== 'undefined' && document.visibilityState === 'hidden') {
        return
    }

    syncTranslationPageState()
}

const handleSignalRReconnected = () => {
    void translationRequestStore.forceRefreshSections()
}

const handleConfirmEscape = (event: KeyboardEvent) => {
    if (event.key === 'Escape' && showRemoveConfirm.value) {
        showRemoveConfirm.value = false
    }
}

onMounted(async () => {
    try {
        await translationRequestStore.fetchAllSections()
    } finally {
        initialLoading.value = false
    }

    hubConnection.value = await signalR.connect(
        'TranslationRequests',
        '/signalr/TranslationRequests'
    )

    await hubConnection.value.joinGroup({ group: 'TranslationRequests' })
    hubConnection.value.on('RequestProgress', handleRequestProgress)
    hubConnection.value.on('RequestActive', handleRequestActive)
    hubConnection.value.onReconnected?.(handleSignalRReconnected)

    document.addEventListener('visibilitychange', handlePageVisibilityOrOnline)
    document.addEventListener('keydown', handleConfirmEscape)
    window.addEventListener('focus', handlePageVisibilityOrOnline)
    window.addEventListener('online', handlePageVisibilityOrOnline)
})

onUnmounted(async () => {
    hubConnection.value?.off('RequestProgress', handleRequestProgress)
    hubConnection.value?.off('RequestActive', handleRequestActive)
    hubConnection.value?.offReconnected?.(handleSignalRReconnected)
    document.removeEventListener('visibilitychange', handlePageVisibilityOrOnline)
    document.removeEventListener('keydown', handleConfirmEscape)
    window.removeEventListener('focus', handlePageVisibilityOrOnline)
    window.removeEventListener('online', handlePageVisibilityOrOnline)
})
</script>
