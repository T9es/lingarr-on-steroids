<template>
    <CardComponent :title="translate('libraryCheck.title')">
        <template #description>{{ translate('libraryCheck.description') }}</template>
        <template #content>
            <div class="flex flex-wrap items-center gap-x-4 gap-y-2">
                <button
                    type="button"
                    class="bg-accent text-accent-content cursor-pointer rounded-md px-5 py-2 text-sm font-semibold disabled:cursor-not-allowed disabled:opacity-60"
                    :disabled="progress?.isRunning ?? true"
                    @click="start">
                    {{ buttonLabel }}
                </button>
                <p class="text-secondary-content text-sm">{{ summary }}</p>
            </div>

            <div
                v-if="progress?.isRunning && progress.total > 0"
                class="bg-secondary h-1.5 overflow-hidden rounded-full">
                <div
                    class="bg-accent h-full transition-all duration-500"
                    :style="{ width: `${(progress.processed / progress.total) * 100}%` }"></div>
            </div>

            <p v-if="progress?.failed" role="alert" class="text-sm text-red-500">
                {{ translate('libraryCheck.stopped') }}
            </p>
            <p v-if="result?.notCompared" class="text-secondary-content text-sm">
                {{ translate('libraryCheck.notCompared', { count: result.notCompared }) }}
            </p>
            <p v-if="result?.failed" class="text-sm text-yellow-500">
                {{ translate('libraryCheck.unreadable', { count: result.failed }) }}
            </p>
            <p
                v-if="message"
                role="status"
                class="text-sm"
                :class="message.failed ? 'text-red-500' : 'text-primary-content'">
                {{ message.text }}
            </p>

            <template v-if="findings.length">
                <div class="flex flex-wrap gap-2">
                    <button
                        v-for="chip in chips"
                        :key="chip.group ?? 'all'"
                        type="button"
                        class="cursor-pointer rounded-md border px-3 py-1 text-sm"
                        :class="
                            filter === chip.group
                                ? 'border-accent bg-accent/20 text-primary-content'
                                : 'border-field text-secondary-content hover:bg-accent/10'
                        "
                        :aria-pressed="filter === chip.group"
                        @click="filter = chip.group">
                        {{ chip.label }} · {{ chip.count }}
                    </button>
                </div>

                <section v-for="section in sections" :key="section.group" class="pt-2">
                    <div class="flex flex-wrap items-end justify-between gap-2">
                        <div>
                            <h3 class="text-primary-content font-semibold">
                                {{ translate(`libraryCheck.group.${section.group}.name`) }}
                            </h3>
                            <p class="text-secondary-content text-xs">
                                {{ translate(`libraryCheck.group.${section.group}.hint`) }}
                            </p>
                        </div>
                        <button
                            v-if="section.translatable.length > 1"
                            type="button"
                            :class="actionClass"
                            :disabled="busy"
                            @click="requeueMany(section.translatable)">
                            {{ translate('libraryCheck.translateShown') }}
                        </button>
                    </div>

                    <ul class="mt-1">
                        <li
                            v-for="finding in section.shown"
                            :key="finding.id"
                            class="border-secondary/40 flex flex-wrap items-start justify-between gap-2 border-b py-3 last:border-b-0">
                            <div class="min-w-0 flex-1 basis-64">
                                <p class="text-primary-content text-sm font-semibold">
                                    {{ finding.title }}
                                </p>
                                <p class="text-primary-content text-sm">{{ describe(finding) }}</p>
                                <p
                                    v-if="finding.targetPath"
                                    class="text-secondary-content truncate text-xs"
                                    :title="finding.targetPath">
                                    {{ fileName(finding.targetPath) }}
                                </p>
                                <details
                                    v-if="finding.detail"
                                    class="text-secondary-content text-xs">
                                    <summary class="text-accent w-fit cursor-pointer select-none">
                                        {{ translate('common.details') }}
                                    </summary>
                                    <p class="mt-1">{{ finding.detail }}</p>
                                    <p
                                        v-for="(sample, index) in finding.samples"
                                        :key="index"
                                        class="truncate font-mono">
                                        {{ sample }}
                                    </p>
                                </details>
                            </div>
                            <div class="flex shrink-0 flex-wrap gap-2">
                                <span
                                    v-if="finding.isQueued"
                                    class="text-accent self-center text-sm font-medium">
                                    {{ translate('libraryCheck.queued') }}
                                </span>
                                <span
                                    v-else-if="finding.translatedSince"
                                    class="text-secondary-content self-center text-sm">
                                    {{ translate('libraryCheck.translatedSince') }}
                                </span>
                                <button
                                    v-else-if="finding.group !== 'BadSource'"
                                    type="button"
                                    :class="actionClass"
                                    :disabled="busy"
                                    @click="requeue([finding.id])">
                                    {{ translate('libraryCheck.translateAgain') }}
                                </button>
                                <button
                                    type="button"
                                    :class="actionClass"
                                    @click="picking = finding">
                                    {{ translate('libraryCheck.chooseSource') }}
                                </button>
                                <button
                                    type="button"
                                    :class="actionClass"
                                    :disabled="busy"
                                    @click="ignore(finding)">
                                    {{ translate('libraryCheck.ignore') }}
                                </button>
                            </div>
                        </li>
                    </ul>
                    <button
                        v-if="section.total > section.shown.length"
                        type="button"
                        :class="actionClass"
                        @click="limit += PAGE">
                        {{ translate('common.showMore') }}
                    </button>
                </section>
            </template>
            <p v-else-if="result && !progress?.isRunning" class="text-primary-content text-sm">
                {{ translate('libraryCheck.noProblems') }}
            </p>

            <p v-if="result?.ignoredCount" class="text-secondary-content text-sm">
                {{ translate('libraryCheck.ignoredCount', { count: result.ignoredCount }) }}
                <button type="button" class="text-accent cursor-pointer underline" @click="restore">
                    {{ translate('libraryCheck.restore') }}
                </button>
            </p>

            <SourcePicker
                v-if="picking"
                :finding="picking"
                @close="picking = null"
                @queued="sourceQueued" />
        </template>
    </CardComponent>
</template>

<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from 'vue'
import services from '@/services'
import { useI18n } from '@/plugins/i18n'
import {
    ILibraryCheckFinding,
    ILibraryCheckStatus,
    LIBRARY_CHECK_GROUPS,
    LibraryCheckGroup
} from '@/ts'
import { apiErrorMessage } from '@/utils/apiError'
import { formatDateTime } from '@/utils/date'
import { fileName } from '@/utils/fileName'
import { languageNames } from '@/utils/languageName'
import CardComponent from '@/components/common/CardComponent.vue'
import SourcePicker from '@/components/features/integrity/SourcePicker.vue'

// The server queues at most this many per request.
const REQUEUE_LIMIT = 50
const PAGE = 50
const POLL_MS = 1500

const actionClass =
    'border-field text-primary-content hover:bg-accent/20 cursor-pointer rounded-md border px-3 py-1 text-sm disabled:cursor-not-allowed disabled:opacity-60'

const { translate, locale } = useI18n()
const status = ref<ILibraryCheckStatus | null>(null)
const filter = ref<LibraryCheckGroup | null>(null)
const limit = ref(PAGE)
const busy = ref(false)
const picking = ref<ILibraryCheckFinding | null>(null)
const message = ref<{ text: string; failed: boolean } | null>(null)
let timer: number | undefined
let unmounted = false

const progress = computed(() => status.value?.progress)
const result = computed(() => status.value?.result ?? null)
const findings = computed(() => result.value?.findings ?? [])
const languageName = computed(() => languageNames(locale.value))

const buttonLabel = computed(() => {
    if (!progress.value?.isRunning) return translate('libraryCheck.title')
    if (progress.value.total === 0) return translate('libraryCheck.checking')
    return translate('libraryCheck.running', {
        processed: progress.value.processed,
        total: progress.value.total
    })
})

const summary = computed(() => {
    if (!status.value) return ''
    if (!result.value) return translate('libraryCheck.never')
    return translate('libraryCheck.summary', {
        date: formatDateTime(result.value.completedAt),
        checked: result.value.checked,
        count: findings.value.length
    })
})

const groups = computed(() =>
    LIBRARY_CHECK_GROUPS.map((group) => ({
        group,
        all: findings.value.filter((finding) => finding.group === group)
    })).filter(({ all }) => all.length > 0)
)

const chips = computed(() => [
    { group: null, label: translate('libraryCheck.all'), count: findings.value.length },
    ...groups.value.map(({ group, all }) => ({
        group,
        label: translate(`libraryCheck.group.${group}.name`),
        count: all.length
    }))
])

const sections = computed(() =>
    groups.value
        .filter(({ group }) => filter.value === null || filter.value === group)
        .map(({ group, all }) => {
            const shown = all.slice(0, limit.value)
            const translatable = shown
                .filter(
                    (finding) =>
                        group !== 'BadSource' && !finding.isQueued && !finding.translatedSince
                )
                .map((finding) => finding.id)
            return { group, shown, translatable, total: all.length }
        })
)

const describe = (finding: ILibraryCheckFinding) =>
    translate(`libraryCheck.problem.${finding.code}`, {
        language: languageName.value(finding.targetLanguage || finding.sourceLanguage),
        format: (finding.format ?? '').toUpperCase(),
        source: finding.sourceEntries ?? 0,
        target: finding.targetEntries ?? 0
    })

const load = async () => {
    window.clearTimeout(timer)
    try {
        status.value = await services.libraryCheck.get()
    } catch (error) {
        fail(error)
    }
    if (!unmounted && status.value?.progress.isRunning) {
        timer = window.setTimeout(load, POLL_MS)
    }
}

const fail = (error: unknown) => {
    message.value = {
        text: apiErrorMessage(error, translate('libraryCheck.failed')),
        failed: true
    }
}

const act = async (work: () => Promise<void>) => {
    busy.value = true
    message.value = null
    try {
        await work()
    } catch (error) {
        fail(error)
    } finally {
        busy.value = false
        await load()
    }
}

const reportQueued = (count: number) => {
    message.value = {
        text: count
            ? translate('libraryCheck.queuedCount', { count })
            : translate('libraryCheck.nothingQueued'),
        failed: false
    }
}

const start = () => act(() => services.libraryCheck.start())

const requeue = (ids: string[]) =>
    act(async () => reportQueued((await services.libraryCheck.requeue(ids)).queued))

const requeueMany = (ids: string[]) => {
    const picked = ids.slice(0, REQUEUE_LIMIT)
    if (window.confirm(translate('libraryCheck.confirm', { count: picked.length }))) {
        requeue(picked)
    }
}

const ignore = (finding: ILibraryCheckFinding) =>
    act(() => services.libraryCheck.ignore([finding.id]))

const restore = () => act(() => services.libraryCheck.restoreIgnored())

const sourceQueued = async (count: number) => {
    picking.value = null
    reportQueued(count)
    await load()
}

onMounted(load)
onUnmounted(() => {
    unmounted = true
    window.clearTimeout(timer)
})
</script>
