<template>
    <div class="space-y-3">
        <p v-if="running" role="status" class="text-secondary-content text-sm break-words">
            {{ logs.at(-1)?.message || translate('tryIt.working') }}
        </p>
        <p v-if="error !== null" role="alert" class="text-sm break-words text-red-500">
            {{ error || translate('tryIt.failed') }}
        </p>

        <template v-if="result?.success">
            <p class="text-primary-content text-sm">
                {{
                    translate('tryIt.summary', {
                        translated: result.translatedLines,
                        total: result.totalLines,
                        seconds: result.durationSeconds.toFixed(1)
                    })
                }}
                <span v-if="tokens" class="text-secondary-content">
                    {{ translate('tryIt.tokens', { count: tokens }) }}
                </span>
            </p>
            <table v-if="lines.length" class="w-full table-fixed text-sm">
                <thead>
                    <tr class="text-secondary-content border-secondary/40 border-b text-left">
                        <th class="w-1/2 py-1 pr-3 font-normal">
                            {{ translate('tryIt.original') }}
                        </th>
                        <th class="py-1 font-normal">{{ translate('tryIt.translation') }}</th>
                    </tr>
                </thead>
                <tbody>
                    <tr
                        v-for="line in lines"
                        :key="line.position"
                        class="border-secondary/40 border-b align-top">
                        <td class="text-secondary-content py-1.5 pr-3 break-words">
                            {{ line.original }}
                        </td>
                        <td
                            class="py-1.5 break-words"
                            :class="line.success ? 'text-primary-content' : 'text-red-500'">
                            {{ line.success ? line.translated : translate('tryIt.notTranslated') }}
                        </td>
                    </tr>
                </tbody>
            </table>
        </template>

        <details v-if="logs.length || result" class="text-sm">
            <summary class="text-accent w-fit cursor-pointer select-none">
                {{ translate('tryIt.details') }}
            </summary>
            <div class="mt-3 space-y-3">
                <ul
                    v-if="logs.length"
                    class="bg-secondary max-h-60 overflow-y-auto rounded-md p-2 font-mono text-xs">
                    <li v-for="(log, index) in logs" :key="index" class="break-words">
                        <span :class="levelClass(log.level)">{{ log.level }}</span>
                        {{ log.message }}
                    </li>
                </ul>
                <TryItDebug v-if="result" :result="result" />
            </div>
        </details>
    </div>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from '@/plugins/i18n'
import type { TestRunLog, TestRunResult } from '@/composables/useTestRun'
import TryItDebug from './TryItDebug.vue'

interface Line {
    position: number
    original: string
    translated: string
    success: boolean
}

const props = defineProps<{
    running: boolean
    logs: TestRunLog[]
    result: TestRunResult | null
    error: string | null
}>()

const { translate } = useI18n()

const lines = computed<Line[]>(() => {
    try {
        return JSON.parse(props.result?.lineResultsJson || '[]')
    } catch {
        return []
    }
})

const tokens = computed(
    () => (props.result?.tokenUsagePrompt ?? 0) + (props.result?.tokenUsageCompletion ?? 0)
)

const levelClass = (level: string) => {
    if (level.toUpperCase() === 'ERROR') return 'text-red-500'
    if (level.toUpperCase() === 'WARNING') return 'text-yellow-500'
    return 'text-secondary-content'
}
</script>
