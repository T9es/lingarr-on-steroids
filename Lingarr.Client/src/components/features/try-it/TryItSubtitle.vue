<template>
    <div v-if="source" class="space-y-2">
        <div class="flex items-start justify-between gap-3">
            <p class="text-primary-content min-w-0 text-sm font-semibold break-words">
                {{ source.label }}
            </p>
            <button
                type="button"
                class="text-accent cursor-pointer text-sm underline"
                @click="reset">
                {{ translate('tryIt.change') }}
            </button>
        </div>
        <div v-if="source.choices.length" class="flex flex-wrap gap-2" role="group">
            <button
                v-for="item in source.choices"
                :key="item.key"
                type="button"
                class="max-w-full cursor-pointer truncate rounded-md border px-3 py-1.5 text-xs"
                :class="
                    choice?.key === item.key
                        ? 'border-accent bg-accent/20 text-primary-content'
                        : 'border-field text-secondary-content hover:bg-accent/10'
                "
                :aria-pressed="choice?.key === item.key"
                :title="item.label"
                @click="choice = item">
                {{ item.label }}
            </button>
        </div>
        <p v-else class="text-secondary-content text-sm">{{ translate('tryIt.byLanguage') }}</p>
    </div>

    <div v-else class="space-y-3">
        <input
            v-model="query"
            type="search"
            class="bg-primary border-field focus:ring-accent text-primary-content w-full rounded-md border px-3 py-2 text-sm outline-hidden focus:ring-2"
            :aria-label="translate('tryIt.search')"
            :placeholder="translate('tryIt.search')" />

        <ul v-if="found.length" class="max-h-64 overflow-y-auto">
            <li v-for="item in found" :key="item.key" class="border-secondary/40 border-b">
                <button
                    type="button"
                    class="hover:bg-accent/10 flex w-full cursor-pointer items-baseline justify-between gap-3 px-1 py-2 text-left"
                    @click="pick(item.source)">
                    <span class="text-primary-content text-sm">{{ item.source.label }}</span>
                    <span class="text-secondary-content shrink-0 text-xs uppercase">
                        {{ item.languages }}
                    </span>
                </button>
            </li>
        </ul>
        <p v-else-if="searched" class="text-secondary-content text-sm">
            {{ translate('tryIt.noResults') }}
        </p>

        <label
            class="border-field text-secondary-content hover:bg-accent/10 focus-within:ring-accent block cursor-pointer rounded-md border border-dashed px-4 py-4 text-center text-sm focus-within:ring-2"
            @dragover.prevent
            @drop.prevent="upload($event.dataTransfer?.files[0])">
            {{ translate('tryIt.drop') }}
            <input
                type="file"
                class="sr-only"
                accept=".srt,.ass,.ssa,.vtt"
                @change="onFilePicked" />
        </label>
        <p v-if="problem" role="alert" class="text-sm text-red-500">{{ problem }}</p>
    </div>
</template>

<script setup lang="ts">
import { ref, watch } from 'vue'
import useDebounce from '@/composables/useDebounce'
import { useI18n } from '@/plugins/i18n'
import services from '@/services'
import type { IFoundVideo, ITestSearchResponse } from '@/ts'
import { apiErrorMessage } from '@/utils/apiError'
import {
    fileChoice,
    preferredFirst,
    type SubtitleChoice,
    trackChoice,
    type TrySource
} from './trySource'

interface Found {
    key: string
    languages: string
    source: TrySource
}

const MAX_RESULTS = 40

const props = defineProps<{ preferred: string[] }>()
const source = defineModel<TrySource | null>('source', { required: true })
const choice = defineModel<SubtitleChoice | null>('choice', { required: true })

const { translate } = useI18n()
const query = ref('')
const found = ref<Found[]>([])
const searched = ref(false)
const problem = ref('')

const toFound = (
    key: string,
    label: string,
    video: IFoundVideo,
    mediaId: number,
    mediaType: 'Movie' | 'Episode'
): Found => {
    const choices = [
        ...video.subtitles.map(fileChoice),
        ...(video.embeddedSubtitles ?? [])
            .filter((track) => track.isTextBased)
            .map((track) => trackChoice(track, translate('tryIt.builtIn')))
    ]
    const languages = [...new Set(choices.map((item) => item.language).filter(Boolean))]
    return {
        key,
        languages: languages.join(' '),
        source: { label, mediaId, mediaType, choices }
    }
}

const twoDigits = (value: number) => String(value).padStart(2, '0')

const toResults = ({ movies, shows }: ITestSearchResponse) => {
    const foundMovies = movies.map((movie) =>
        toFound(`movie-${movie.movieId}`, movie.title, movie, movie.movieId, 'Movie')
    )
    const foundEpisodes = shows.flatMap((show) =>
        show.seasons
            .flatMap((season) => season.episodes)
            .map((episode) => {
                const number = `S${twoDigits(episode.seasonNumber)}E${twoDigits(episode.episodeNumber)}`
                const label = `${show.title} · ${number} · ${episode.title}`
                const id = episode.episodeId
                return toFound(`episode-${id}`, label, episode, id, 'Episode')
            })
    )
    return [...foundMovies, ...foundEpisodes]
        .filter((item) => item.source.choices.length)
        .slice(0, MAX_RESULTS)
}

const search = useDebounce(async (value: string) => {
    try {
        const response = await services.testTranslation.search(value)
        // An older request can answer after a newer one was typed.
        if (value !== query.value.trim()) return

        found.value = toResults(response)
        searched.value = true
    } catch (failure) {
        problem.value = apiErrorMessage(failure, translate('tryIt.failed'))
    }
}, 300)

watch(query, (value) => {
    searched.value = false
    problem.value = ''
    if (value.trim().length >= 2) search(value.trim())
    else found.value = []
})

const pick = (picked: TrySource) => {
    const choices = preferredFirst(picked.choices, props.preferred)
    source.value = { ...picked, choices }
    choice.value = choices[0] ?? null
}

const reset = () => {
    source.value = null
    choice.value = null
}

const upload = async (file: File | undefined) => {
    if (!file) return

    problem.value = ''
    try {
        const data = await services.testTranslation.upload(file)
        pick({ label: data.fileName, choices: [fileChoice(data)] })
    } catch (failure) {
        problem.value = apiErrorMessage(failure, translate('tryIt.failed'))
    }
}

const onFilePicked = (event: Event) => {
    const input = event.target as HTMLInputElement
    upload(input.files?.[0])
    input.value = ''
}
</script>
