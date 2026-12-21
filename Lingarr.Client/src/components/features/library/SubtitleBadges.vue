<template>
    <div class="flex flex-wrap items-center gap-2">
        <template v-for="item in visibleItems" :key="item.key">
            <ContextMenu
                v-if="item.type === 'external'"
                :subtitle="item.data"
                :media="media"
                :media-type="mediaType">
                <BadgeComponent :title="item.data.fileName">
                    {{ formatLanguage(item.data) }}
                    <span v-if="item.data.caption" class="text-secondary-content">
                        - {{ item.data.caption.toUpperCase() }}
                    </span>
                </BadgeComponent>
            </ContextMenu>
            <ContextMenu
                v-else
                v-slot="{ isExtracting }"
                :embedded-subtitle="item.data"
                :media="media"
                :media-type="mediaType">
                <BadgeComponent :classes="embeddedClasses(item.data)">
                    <PackageIcon class="mr-1 inline size-3.5 align-text-bottom" />
                    {{ embeddedLanguage(item.data) }}
                    <span v-if="item.data.title" class="ml-1 opacity-70">
                        ({{ truncate(item.data.title, 14) }})
                    </span>
                    <span
                        v-if="item.data.isForced"
                        :title="translate('library.detail.forced')"
                        class="ml-1 text-xs opacity-70">
                        F
                    </span>
                    <span
                        v-if="item.data.isDefault"
                        :title="translate('library.detail.default')"
                        class="ml-1 text-xs opacity-70">
                        D
                    </span>
                    <LoaderCircleIcon v-if="isExtracting" class="ml-1 size-3 animate-spin" />
                </BadgeComponent>
            </ContextMenu>
        </template>
        <button
            v-if="hiddenCount > 0 || showingAll"
            type="button"
            class="border-field text-secondary-content hover:bg-secondary hover:text-primary-content focus-visible:ring-accent cursor-pointer rounded-full border px-3 py-0.5 text-xs font-semibold focus-visible:ring-2 focus-visible:outline-hidden"
            @click="showingAll = !showingAll">
            {{
                showingAll
                    ? translate('library.detail.showFewer')
                    : translate('library.detail.showMore').format({ count: hiddenCount })
            }}
        </button>
    </div>
</template>

<script setup lang="ts">
import { computed, ref } from 'vue'
import { IEmbeddedSubtitle, ISubtitle, MediaType } from '@/ts'
import { useI18n } from '@/plugins/i18n'
import BadgeComponent from '@/components/common/BadgeComponent.vue'
import ContextMenu from '@/components/layout/ContextMenu.vue'
import LoaderCircleIcon from '@/components/icons/LoaderCircleIcon.vue'
import PackageIcon from '@/components/icons/PackageIcon.vue'

type SubtitleItem =
    | { type: 'external'; key: string; data: ISubtitle }
    | { type: 'embedded'; key: string; data: IEmbeddedSubtitle }

const props = defineProps<{
    media: { id: number }
    mediaType: MediaType
    /** The subtitle files found next to the video. */
    subtitles: ISubtitle[]
    /** The tracks inside the video. */
    embedded: IEmbeddedSubtitle[]
    /** Shows this many, and the rest on request. */
    limit?: number
}>()

const { translate } = useI18n()

// An embedded track that was extracted to a file is already listed among the files.
const embeddedStillNeeded = computed(() => {
    const fileLanguages = new Set(props.subtitles.map((s) => s.language?.toLowerCase()))
    return props.embedded.filter((track) => {
        if (!track.isExtracted) return true
        const language = track.language?.toLowerCase()
        return !language || !fileLanguages.has(language)
    })
})

const items = computed<SubtitleItem[]>(() => [
    ...props.subtitles.map((data, index): SubtitleItem => ({
        type: 'external',
        key: `file-${index}-${data.fileName}`,
        data
    })),
    ...embeddedStillNeeded.value.map((data): SubtitleItem => ({
        type: 'embedded',
        key: `track-${data.id}`,
        data
    }))
])

const showingAll = ref(false)
const visibleItems = computed(() =>
    props.limit && !showingAll.value ? items.value.slice(0, props.limit) : items.value
)
const hiddenCount = computed(() => items.value.length - visibleItems.value.length)

// A file with no language in its name has none to show.
const formatLanguage = (subtitle: ISubtitle): string =>
    subtitle.language.toUpperCase() || translate('common.unknownLanguage')

const embeddedLanguage = (track: IEmbeddedSubtitle): string =>
    track.language ? track.language.toUpperCase() : `#${track.streamIndex}`

const truncate = (text: string, length: number): string =>
    text.length > length ? `${text.substring(0, length)}...` : text

const SUCCESS = 'cursor-pointer border-success/40 bg-success-soft text-success'
const INFO = 'cursor-pointer border-info/40 bg-info-soft text-info'
const DANGER = 'cursor-pointer border-danger/40 bg-danger-soft text-danger'
const UNAVAILABLE = 'cursor-not-allowed border-field bg-secondary text-secondary-content opacity-60'

// Green: ready to use. Blue: can be made ready, or is being. Red: OCR gave up.
const embeddedClasses = (track: IEmbeddedSubtitle): string => {
    if (track.isTextBased) return track.isExtracted ? SUCCESS : INFO
    if (track.ocrStatus === 'Queued' || track.ocrStatus === 'Processing') return INFO
    if (track.isOcrUsable) return SUCCESS
    if (track.ocrStatus === 'BlockedLowQuality' || track.ocrStatus === 'Failed') return DANGER
    return track.isOcrSupported ? INFO : UNAVAILABLE
}
</script>
