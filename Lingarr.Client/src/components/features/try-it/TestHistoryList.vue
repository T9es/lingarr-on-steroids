<template>
    <div>
        <p v-if="loading" class="text-secondary-content text-sm">
            {{ translate('translationTest.loadingHistory') }}
        </p>
        <p v-else-if="!results.length" class="text-secondary-content text-sm">
            {{ translate('translationTest.noHistory') }}
        </p>
        <template v-else>
            <ul>
                <li
                    v-for="item in results"
                    :key="item.id"
                    class="border-secondary/40 flex items-center gap-3 border-b">
                    <button
                        type="button"
                        class="hover:bg-accent/10 min-w-0 flex-1 cursor-pointer px-1 py-2 text-left"
                        @click="emit('select', item.id)">
                        <span class="text-primary-content block truncate text-sm">
                            {{ item.title || fileNameOf(item.subtitlePath) }}
                        </span>
                        <span class="text-secondary-content text-xs">
                            {{ item.sourceLanguage }} → {{ item.targetLanguage }} ·
                            <span v-if="item.success">
                                {{ item.translatedLines }}/{{ item.totalLines }}
                            </span>
                            <span v-else class="text-red-500">{{ translate('tryIt.failed') }}</span>
                            · {{ new Date(item.createdAt).toLocaleString() }}
                        </span>
                    </button>
                    <button
                        type="button"
                        class="text-secondary-content cursor-pointer text-xs hover:text-red-500"
                        @click="remove(item.id)">
                        {{ translate('common.delete') }}
                    </button>
                </li>
            </ul>
            <div class="mt-2 flex justify-between gap-3 text-sm">
                <button
                    v-if="page < totalPages"
                    type="button"
                    class="text-accent cursor-pointer underline"
                    @click="loadHistory(false)">
                    {{ translate('common.showMore') }}
                </button>
                <button
                    type="button"
                    class="text-secondary-content ml-auto cursor-pointer hover:text-red-500"
                    @click="clearAll">
                    {{ translate('translationTest.clearAll') }}
                </button>
            </div>
        </template>
    </div>
</template>

<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { useI18n } from '@/plugins/i18n'
import { fileNameOf } from './trySource'

interface HistoryItem {
    id: number
    subtitlePath: string
    title?: string
    sourceLanguage: string
    targetLanguage: string
    success: boolean
    totalLines: number
    translatedLines: number
    createdAt: string
}

const PAGE_SIZE = 10

const emit = defineEmits<{ select: [id: number] }>()

const { translate } = useI18n()
const results = ref<HistoryItem[]>([])
const loading = ref(true)
const page = ref(1)
const totalPages = ref(1)

/** With `reset`, starts over at the newest run; otherwise adds the next page. */
const loadHistory = async (reset = true) => {
    const wanted = reset ? 1 : page.value + 1
    const response = await fetch(`/api/test-results?page=${wanted}&pageSize=${PAGE_SIZE}`)
    loading.value = false
    if (!response.ok) return

    const data = await response.json()
    results.value = reset ? data.items : [...results.value, ...data.items]
    page.value = wanted
    totalPages.value = data.totalPages
}

const remove = async (id: number) => {
    const response = await fetch(`/api/test-results/${id}`, { method: 'DELETE' })
    if (response.ok) results.value = results.value.filter((item) => item.id !== id)
}

const clearAll = async () => {
    if (!confirm(translate('translationTest.confirmClearAll'))) return

    const response = await fetch('/api/test-results/all', { method: 'DELETE' })
    if (response.ok) results.value = []
}

onMounted(() => loadHistory())

defineExpose({ loadHistory })
</script>
