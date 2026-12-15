<template>
    <div class="border-field flex flex-col gap-1.5 border-b py-2.5 pr-1 pl-2 last:border-b-0">
        <div class="flex flex-wrap items-center gap-x-2 gap-y-1.5">
            <span class="text-secondary-content w-7 shrink-0 text-right text-sm tabular-nums">
                {{ episode.episodeNumber }}
            </span>
            <span class="min-w-[7rem] flex-1 truncate text-sm">{{ episode.title }}</span>
            <div class="ml-auto flex items-center gap-2">
                <TranslationStateBadge :state="episode.translationState" class="shrink-0" />
                <button
                    v-for="button in buttons"
                    :key="button.key"
                    type="button"
                    :disabled="button.busy"
                    :title="button.label"
                    :aria-label="`${button.label}: ${episodeName}`"
                    :class="ICON_BUTTON"
                    @click="button.run()">
                    <LoaderCircleIcon v-if="button.busy" class="size-4 animate-spin" />
                    <component :is="button.icon" v-else class="size-4" />
                </button>
                <ToggleButton
                    :model-value="episode.excludeFromTranslation"
                    size="small"
                    :aria-label="`${translate('tvShows.exclude')}: ${episodeName}`"
                    @update:model-value="(value: string) => $emit('exclude', value)" />
            </div>
        </div>
        <div v-if="episode.fileName" class="pl-9">
            <SubtitleBadges
                :media="episode"
                :media-type="MEDIA_TYPE.EPISODE"
                :subtitles="subtitles"
                :embedded="embedded"
                :limit="4" />
        </div>
        <p
            v-if="outcome"
            role="status"
            class="pl-9 text-xs"
            :class="outcome.ok ? 'text-success' : 'text-danger'">
            {{ outcome.message }}
        </p>
    </div>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import { IEmbeddedSubtitle, IEpisode, ISubtitle, MEDIA_TYPE } from '@/ts'
import { useI18n } from '@/plugins/i18n'
import type { MediaActions } from '@/composables/useMediaActions'
import ToggleButton from '@/components/common/ToggleButton.vue'
import TranslationStateBadge from '@/components/common/TranslationStateBadge.vue'
import CheckMarkCicleIcon from '@/components/icons/CheckMarkCicleIcon.vue'
import LanguageIcon from '@/components/icons/LanguageIcon.vue'
import LoaderCircleIcon from '@/components/icons/LoaderCircleIcon.vue'
import ReloadIcon from '@/components/icons/ReloadIcon.vue'
import SubtitleBadges from '@/components/features/library/SubtitleBadges.vue'

const props = defineProps<{
    episode: IEpisode
    subtitles: ISubtitle[]
    embedded: IEmbeddedSubtitle[]
    actions: MediaActions
}>()
defineEmits<{ (e: 'exclude', value: string): void }>()

const { translate } = useI18n()

const ICON_BUTTON =
    'border-field hover:bg-secondary focus-visible:ring-accent inline-flex shrink-0 cursor-pointer items-center rounded border p-1 focus-visible:ring-2 focus-visible:outline-hidden disabled:cursor-not-allowed disabled:opacity-60'

const episodeName = computed(() => `${props.episode.episodeNumber} ${props.episode.title}`)

const buttons = computed(() => [
    {
        key: 'translate',
        label: translate('tvShows.translateNow'),
        icon: LanguageIcon,
        busy: props.actions.isRunning('translate', props.episode),
        run: () => props.actions.translate(props.episode)
    },
    {
        key: 'recreate',
        label: translate('common.recreate'),
        icon: ReloadIcon,
        busy: props.actions.isRunning('recreate', props.episode),
        run: () => props.actions.recreate(props.episode)
    },
    {
        key: 'integrity',
        label: translate('tvShows.integrityCheck'),
        icon: CheckMarkCicleIcon,
        busy: props.actions.isRunning('integrity', props.episode),
        run: () => props.actions.checkIntegrity(props.episode)
    }
])

const outcome = computed(() => {
    const result = props.actions.result.value
    return result && result.mediaId === props.episode.id ? result : null
})
</script>
