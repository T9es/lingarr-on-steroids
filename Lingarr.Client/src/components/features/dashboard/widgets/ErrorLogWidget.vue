<script setup lang="ts">
import { computed, ref, onMounted, onUnmounted, nextTick } from 'vue'
import { useI18n } from '@/plugins/i18n'
import CaretDownIcon from '@/components/icons/CaretDownIcon.vue'
import RefreshIcon from '@/components/icons/RefreshIcon.vue'
import axios from 'axios'

const { translate, locale } = useI18n()
const PAGE_SIZE = 20

interface ErrorLog {
    id: number
    timestamp: string
    type: 'error' | 'warning' | 'info'
    message: string
    source?: string
    details?: string
}

const errors = ref<ErrorLog[]>([])
const isLoading = ref(false)
const localLoading = ref(false)
const loadError = ref<string | null>(null)
const expandedId = ref<number | null>(null)
const hasMore = ref(true)
const isLoadingMore = ref(false)
const scrollContainer = ref<HTMLElement | null>(null)
const sentinel = ref<HTMLElement | null>(null)
let observer: IntersectionObserver | null = null

const fetchErrors = async (reset = false) => {
    if (reset) {
        isLoading.value = true
        localLoading.value = true
        loadError.value = null
        errors.value = []
        hasMore.value = true
    }

    try {
        const offset = reset ? 0 : errors.value.length
        const response = await axios.get('/api/dashboard/errors', {
            params: {
                limit: PAGE_SIZE,
                offset
            }
        })
        const newErrors = response.data || []

        if (reset) {
            errors.value = newErrors
        } else {
            const existingIds = new Set(errors.value.map((error) => error.id))
            const dedupedErrors = newErrors.filter((error: ErrorLog) => !existingIds.has(error.id))
            errors.value = [...errors.value, ...dedupedErrors]
        }

        hasMore.value = newErrors.length === PAGE_SIZE
    } catch (e) {
        console.error('Failed to fetch error log:', e)
        if (reset) {
            loadError.value = translate('statistics.fetchFailed')
        }
    } finally {
        isLoading.value = false
        isLoadingMore.value = false
        if (reset) {
            setTimeout(() => {
                localLoading.value = false
            }, 500)
        }
    }
}

const loadMore = async () => {
    if (isLoadingMore.value || !hasMore.value) return
    isLoadingMore.value = true
    await fetchErrors(false)
}

const setupObserver = () => {
    if (observer) observer.disconnect()

    observer = new IntersectionObserver(
        (entries) => {
            if (entries[0].isIntersecting && hasMore.value && !isLoadingMore.value) {
                loadMore()
            }
        },
        { root: scrollContainer.value, threshold: 0.1 }
    )

    if (sentinel.value) {
        observer.observe(sentinel.value)
    }
}

onMounted(async () => {
    await fetchErrors(true)
    await nextTick()
    setupObserver()
})

onUnmounted(() => {
    if (observer) {
        observer.disconnect()
    }
})

const badgeClass = (type: string): string => {
    switch (type) {
        case 'error':
            return 'bg-danger-soft text-danger border-danger/40'
        case 'warning':
            return 'bg-warning-soft text-warning border-warning/40'
        case 'info':
            return 'bg-info-soft text-info border-info/40'
        default:
            return 'bg-primary text-secondary-content border-field'
    }
}

const formatTimestamp = (value: string): string => {
    const parsed = new Date(value)
    return Number.isNaN(parsed.getTime()) ? value : parsed.toLocaleString(locale.value)
}

const toggleExpand = (id: number) => {
    expandedId.value = expandedId.value === id ? null : id
}

const errorCount = computed(() => errors.value.filter((e) => e.type === 'error').length)
const warningCount = computed(() => errors.value.filter((e) => e.type === 'warning').length)
</script>

<template>
    <div class="flex h-full flex-col">
        <div class="mb-3 flex items-center justify-between gap-2">
            <div class="flex min-w-0 items-center gap-2.5">
                <h3 class="text-primary-content/70 truncate text-sm font-medium">
                    {{ translate('statistics.errorLog') }}
                </h3>
                <div class="flex shrink-0 gap-2 text-xs tabular-nums">
                    <span v-if="errorCount > 0" class="text-danger">
                        {{ errorCount }} {{ translate('statistics.errors') }}
                    </span>
                    <span v-if="warningCount > 0" class="text-warning">
                        {{ warningCount }} {{ translate('statistics.warnings') }}
                    </span>
                </div>
            </div>
            <div class="flex shrink-0 items-center gap-2">
                <router-link
                    to="/settings/logs"
                    class="text-secondary-content hover:text-primary-content text-xs transition-colors">
                    {{ translate('statistics.viewAll') }}
                </router-link>
                <button
                    type="button"
                    :disabled="isLoading"
                    class="text-secondary-content hover:text-primary-content cursor-pointer p-1 transition-colors"
                    :aria-label="translate('statistics.refresh')"
                    :title="translate('statistics.refresh')"
                    @click="fetchErrors(true)">
                    <RefreshIcon
                        class="size-4"
                        :class="{ 'animate-spin': localLoading || isLoading }" />
                </button>
            </div>
        </div>

        <div v-if="loadError" class="text-danger py-4 text-center text-sm">
            {{ loadError }}
        </div>

        <div
            v-else-if="isLoading && errors.length === 0"
            class="text-secondary-content flex flex-1 items-center justify-center text-sm">
            {{ translate('common.loading') }}
        </div>

        <div
            v-else-if="errors.length === 0"
            class="text-secondary-content flex flex-1 items-center justify-center text-sm">
            {{ translate('statistics.noErrors') }}
        </div>

        <div
            v-else
            ref="scrollContainer"
            class="divide-field min-h-0 flex-1 divide-y overflow-y-auto pr-1">
            <div v-for="entry in errors" :key="entry.id" class="py-2 first:pt-1 last:pb-1">
                <button
                    type="button"
                    :aria-expanded="expandedId === entry.id"
                    class="hover:bg-primary/50 focus-visible:ring-accent flex w-full cursor-pointer items-start justify-between gap-2 rounded px-1.5 py-1 text-left transition-colors focus-visible:ring-2 focus-visible:outline-hidden"
                    @click="toggleExpand(entry.id)">
                    <div class="min-w-0 flex-1">
                        <div
                            class="text-primary-content truncate text-xs font-medium"
                            :title="entry.message">
                            {{ entry.message }}
                        </div>
                        <div class="text-secondary-content mt-0.5 text-[11px] tabular-nums">
                            <span>{{ formatTimestamp(entry.timestamp) }}</span>
                            <template v-if="entry.source">
                                <span class="mx-1" aria-hidden="true">·</span>
                                <span>{{ entry.source }}</span>
                            </template>
                        </div>
                    </div>
                    <div class="flex shrink-0 items-center gap-1.5">
                        <span
                            class="rounded border px-1.5 py-0.5 text-[10px] font-medium uppercase"
                            :class="badgeClass(entry.type)">
                            {{ entry.type }}
                        </span>
                        <CaretDownIcon
                            v-if="entry.details"
                            class="text-secondary-content size-3.5 transition-transform"
                            :class="{ 'rotate-180': expandedId === entry.id }"
                            aria-hidden="true" />
                    </div>
                </button>

                <div
                    v-if="expandedId === entry.id && entry.details"
                    class="border-field bg-primary text-secondary-content mx-1.5 mt-1.5 rounded border p-2 font-mono text-[11px] [overflow-wrap:anywhere] whitespace-pre-wrap">
                    {{ entry.details }}
                </div>
            </div>

            <div ref="sentinel" class="py-1">
                <div v-if="isLoadingMore" class="text-secondary-content text-center text-xs">
                    {{ translate('common.loading') }}
                </div>
                <div
                    v-else-if="!hasMore && errors.length > 20"
                    class="text-secondary-content/60 text-center text-xs">
                    {{ translate('common.noMoreErrors') }}
                </div>
            </div>
        </div>
    </div>
</template>
