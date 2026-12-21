<template>
    <div class="space-y-2">
        <dl v-if="timings.length" class="text-secondary-content flex flex-wrap gap-x-5 text-xs">
            <div v-for="[step, milliseconds] in timings" :key="step" class="flex gap-1">
                <dt>{{ step }}</dt>
                <dd class="text-primary-content">{{ milliseconds }} ms</dd>
            </div>
        </dl>
        <details v-for="(call, index) in calls" :key="index">
            <summary class="text-accent w-fit cursor-pointer text-xs">
                {{
                    translate('tryIt.call', { number: index + 1, ms: Math.round(call.durationMs) })
                }}
            </summary>
            <template v-for="part in ['requestBody', 'responseBody'] as const" :key="part">
                <p class="text-secondary-content mt-2 text-xs">{{ translate(`tryIt.${part}`) }}</p>
                <pre
                    class="bg-secondary max-h-40 overflow-auto rounded-md p-2 text-xs whitespace-pre-wrap"
                    >{{ call[part] }}</pre>
            </template>
        </details>
    </div>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from '@/plugins/i18n'
import type { TestRunResult } from '@/composables/useTestRun'

interface ApiCall {
    durationMs: number
    requestBody?: string
    responseBody?: string
}

const props = defineProps<{ result: TestRunResult }>()

const { translate } = useI18n()

const parse = <T,>(json: string | undefined, fallback: T): T => {
    try {
        return json ? JSON.parse(json) : fallback
    } catch {
        return fallback
    }
}

// Results saved by older versions use capitalised names.
const camelCased = (record: object) =>
    Object.fromEntries(
        Object.entries(record).map(([key, value]) => [
            key.charAt(0).toLowerCase() + key.slice(1),
            value
        ])
    ) as unknown as ApiCall

const calls = computed(() => parse<object[]>(props.result.apiCallsJson, []).map(camelCased))
const timings = computed(() =>
    Object.entries(parse<Record<string, number>>(props.result.timingJson, {}))
)
</script>
