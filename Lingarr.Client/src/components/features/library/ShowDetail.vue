<template>
    <LibraryDrawer wide :is-open="!!show" :label="show?.title ?? ''" @close="$emit('close')">
        <template #title>{{ show?.title }}</template>
        <div v-if="show" class="flex flex-col gap-6">
            <div class="flex gap-4">
                <MediaPoster
                    kind="show"
                    :images="show.images"
                    :title="show.title"
                    :instance-id="show.sourceInstanceId"
                    sizes="96px"
                    class="h-36 w-24 shrink-0 rounded-md" />
                <div class="flex min-w-0 flex-col gap-2">
                    <div class="text-secondary-content text-sm">{{ byline }}</div>
                    <TranslationStateBadge
                        :state="show.translationState"
                        show-label
                        class="w-fit" />
                    <p class="text-secondary-content text-sm leading-snug">
                        {{ describeEpisodes(show, translate) }}
                    </p>
                    <p class="text-secondary-content/80 text-xs [overflow-wrap:anywhere]">
                        {{ show.path }}
                    </p>
                </div>
            </div>

            <section class="flex flex-col gap-2">
                <div class="flex flex-wrap gap-2">
                    <button
                        type="button"
                        :disabled="actions.isRunning('translate', show)"
                        :class="PRIMARY_BUTTON"
                        @click="actions.translate(show)">
                        <LoaderCircleIcon
                            v-if="actions.isRunning('translate', show)"
                            class="mr-1.5 size-4 animate-spin" />
                        <LanguageIcon v-else class="mr-1.5 size-4" />
                        {{ translate('tvShows.translateNow') }}
                    </button>
                    <button
                        type="button"
                        :disabled="actions.isRunning('recreate', show)"
                        :class="BUTTON"
                        @click="actions.recreate(show)">
                        <LoaderCircleIcon
                            v-if="actions.isRunning('recreate', show)"
                            class="mr-1.5 size-4 animate-spin" />
                        <ReloadIcon v-else class="mr-1.5 size-4" />
                        {{ translate('common.recreate') }}
                    </button>
                </div>
                <p
                    v-if="outcome"
                    role="status"
                    class="text-sm"
                    :class="outcome.ok ? 'text-success' : 'text-danger'">
                    {{ outcome.message }}
                </p>
            </section>

            <section>
                <h3 class="text-sm font-semibold">{{ translate('library.show.seasons') }}</h3>
                <p v-if="seasons === null" class="text-secondary-content mt-2 text-sm">
                    {{ translate('library.show.loadingSeasons') }}
                </p>
                <p v-else-if="seasons.length === 0" class="text-secondary-content mt-2 text-sm">
                    {{ translate('library.show.noEpisodes') }}
                </p>
                <ShowSeasons v-else :seasons="seasons" />
            </section>

            <section>
                <h3 class="text-sm font-semibold">{{ translate('library.show.rules') }}</h3>
                <SettingRow
                    :label="translate('tvShows.exclude')"
                    :hint="translate('library.show.excludeHint')">
                    <ToggleButton
                        :model-value="show.excludeFromTranslation"
                        :aria-label="translate('tvShows.exclude')"
                        @update:model-value="saveExcluded" />
                </SettingRow>
                <SettingRow
                    :label="translate('tvShows.priority')"
                    :hint="translate('library.show.priorityHint')">
                    <ToggleButton
                        :model-value="show.isPriority"
                        :aria-label="translate('tvShows.priority')"
                        @update:model-value="savePriority" />
                </SettingRow>
                <SettingRow
                    :label="translate('tvShows.ageThreshold')"
                    :hint="translate('library.show.delayHint')">
                    <InputComponent
                        :model-value="show.translationAgeThreshold ?? null"
                        :placeholder="translate('tvShows.hours')"
                        :aria-label="translate('tvShows.ageThreshold')"
                        class="w-20"
                        size="sm"
                        type="number"
                        validation-type="number"
                        @update:value="saveThreshold" />
                </SettingRow>
            </section>
        </div>
    </LibraryDrawer>
</template>

<script setup lang="ts">
import { computed, watch } from 'vue'
import { IShow, ISeason, MEDIA_TYPE } from '@/ts'
import { useI18n } from '@/plugins/i18n'
import { useShowStore } from '@/store/show'
import { useInstanceStore } from '@/store/instance'
import { describeEpisodes, yearFromPath } from '@/utils/library'
import type { MediaActions } from '@/composables/useMediaActions'
import InputComponent from '@/components/common/InputComponent.vue'
import SettingRow from '@/components/common/SettingRow.vue'
import ToggleButton from '@/components/common/ToggleButton.vue'
import TranslationStateBadge from '@/components/common/TranslationStateBadge.vue'
import LanguageIcon from '@/components/icons/LanguageIcon.vue'
import LoaderCircleIcon from '@/components/icons/LoaderCircleIcon.vue'
import ReloadIcon from '@/components/icons/ReloadIcon.vue'
import LibraryDrawer from '@/components/features/library/LibraryDrawer.vue'
import MediaPoster from '@/components/features/library/MediaPoster.vue'
import ShowSeasons from '@/components/features/library/ShowSeasons.vue'

const props = defineProps<{
    show: IShow | null
    /** Null while they are being read. */
    seasons: ISeason[] | null
    /** Names the Sonarr instance when more than one is set up. */
    instanceName?: string
    actions: MediaActions
}>()
defineEmits<{ (e: 'close'): void }>()

const { translate } = useI18n()
const showStore = useShowStore()
const instanceStore = useInstanceStore()

const BUTTON =
    'border-field hover:bg-secondary focus-visible:ring-accent inline-flex cursor-pointer items-center rounded-md border px-3 py-1.5 text-sm focus-visible:ring-2 focus-visible:outline-hidden disabled:cursor-not-allowed disabled:opacity-60'
const PRIMARY_BUTTON =
    'border-accent bg-accent/20 text-primary-content hover:bg-accent/35 focus-visible:ring-accent inline-flex cursor-pointer items-center rounded-md border px-3 py-1.5 text-sm focus-visible:ring-2 focus-visible:outline-hidden disabled:cursor-not-allowed disabled:opacity-60'

const year = computed(() => yearFromPath(props.show?.path))
const byline = computed(() => [year.value, props.instanceName].filter(Boolean).join(' · '))

const outcome = computed(() => {
    const result = props.actions.result.value
    return result && result.mediaId === props.show?.id ? result : null
})

watch(
    () => props.show?.id,
    (id) => {
        if (id !== undefined)
            instanceStore.setPoster({ content: props.show as IShow, type: 'show' })
    },
    { immediate: true }
)

const reportFailure = (error: unknown) => console.error('Could not save the change:', error)

const saveExcluded = (value: string) => {
    if (props.show) {
        showStore.setExcluded(MEDIA_TYPE.SHOW, props.show.id, value).catch(reportFailure)
    }
}
const savePriority = (value: string) => {
    if (props.show) showStore.setPriority(props.show.id, value === 'true').catch(reportFailure)
}
const saveThreshold = (hours: string) => {
    if (props.show) showStore.setThreshold(props.show.id, hours).catch(reportFailure)
}
</script>
