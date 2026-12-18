<template>
    <div :id="SECTION_ID">
        <SaveNotification ref="saveNotification" />

        <details :open="startOpen" class="border-field rounded-md border">
            <summary
                class="text-primary-content flex cursor-pointer items-center gap-2 px-4 py-3 text-sm font-semibold">
                {{ translate('settings.integrations.pathMappingLink') }}
                <span
                    v-if="saved.length > 0"
                    class="bg-accent/20 text-primary-content rounded-full px-2 py-0.5 text-xs font-normal">
                    {{ saved.length }}
                </span>
            </summary>

            <div class="border-field space-y-4 border-t p-4">
                <p class="text-secondary-content max-w-prose text-sm">
                    {{ translate('settings.integrations.pathMappingHint') }}
                </p>

                <p v-if="loaded && rows.length === 0" class="text-secondary-content text-sm">
                    {{ translate('settings.integrations.pathMappingEmpty') }}
                </p>

                <div
                    v-for="(row, index) in rows"
                    :key="row.key"
                    class="max-md:border-field grid gap-3 max-md:border-b max-md:pb-4 md:grid-cols-[minmax(0,1fr)_minmax(0,1fr)_9rem_auto] md:items-end">
                    <label class="text-secondary-content block text-xs">
                        {{ translate('settings.integrations.pathMappingFrom') }}
                        <input
                            v-model.trim="row.sourcePath"
                            type="text"
                            :class="[inputClass, 'mt-1']" />
                    </label>
                    <label class="text-secondary-content block text-xs">
                        {{ translate('onboarding.files.to') }}
                        <span class="mt-1 flex gap-2">
                            <input
                                v-model.trim="row.destinationPath"
                                type="text"
                                :class="inputClass" />
                            <button
                                type="button"
                                :class="buttonClass"
                                @click="browsingKey = row.key">
                                {{ translate('onboarding.files.browse') }}
                            </button>
                        </span>
                    </label>
                    <label class="text-secondary-content block text-xs">
                        {{ translate('settings.integrations.pathMappingType') }}
                        <select v-model="row.mediaType" :class="[inputClass, 'mt-1']">
                            <option
                                v-for="option in MEDIA_TYPE_OPTIONS"
                                :key="option.value"
                                :value="option.value">
                                {{ translate(option.label) }}
                            </option>
                        </select>
                    </label>
                    <button
                        type="button"
                        :class="[buttonClass, 'justify-self-end']"
                        :aria-label="translate('common.delete')"
                        :title="translate('common.delete')"
                        @click="remove(index)">
                        <TimesIcon class="size-5" />
                    </button>
                </div>

                <div class="flex flex-wrap items-center gap-3">
                    <button type="button" :class="buttonClass" :disabled="!loaded" @click="add">
                        {{ translate('settings.integrations.pathMappingAdd') }}
                    </button>
                    <template v-if="dirty">
                        <span class="text-secondary-content text-sm">
                            {{ translate('common.unsavedChanges') }}
                        </span>
                        <button
                            type="button"
                            class="text-primary-content hover:bg-accent/20 border-field cursor-pointer rounded-md border px-4 py-2 text-sm transition-colors"
                            @click="discard">
                            {{ translate('common.discard') }}
                        </button>
                        <button
                            type="button"
                            :disabled="isSaving"
                            class="bg-accent text-accent-content cursor-pointer rounded-md px-4 py-2 text-sm font-medium hover:brightness-110 disabled:opacity-50"
                            @click="save">
                            {{
                                isSaving
                                    ? translate('common.saving')
                                    : translate('common.saveChanges')
                            }}
                        </button>
                    </template>
                </div>
                <p v-if="error" class="text-danger text-sm" role="alert">{{ error }}</p>
            </div>
        </details>

        <DirectoryModal
            :is-open="browsingKey !== null"
            @close="browsingKey = null"
            @select="selectDestination" />
    </div>
</template>

<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRoute } from 'vue-router'
import services from '@/services'
import { useI18n } from '@/plugins/i18n'
import { type IPathMapping, MEDIA_TYPE, type MediaType } from '@/ts'
import { apiErrorMessage } from '@/utils/apiError'
import DirectoryModal from '@/components/features/settings/DirectoryModal.vue'
import SaveNotification from '@/components/common/SaveNotification.vue'
import TimesIcon from '@/components/icons/TimesIcon.vue'

/** An editable copy of a saved mapping; `key` keeps a row's inputs steady when others are removed. */
interface MappingRow {
    key: number
    sourcePath: string
    destinationPath: string
    mediaType: MediaType
}

// The Help page links here, and the old /settings/mapping address redirects here.
const SECTION_ID = 'path-mapping'

// Only movies and shows take part in a sync, so those are the only types worth offering.
const MEDIA_TYPE_OPTIONS = [
    { value: MEDIA_TYPE.MOVIE, label: 'navigation.movies' },
    { value: MEDIA_TYPE.SHOW, label: 'navigation.tvShows' }
]

const inputClass =
    'bg-primary border-field focus:ring-accent text-primary-content w-full rounded-md border px-2 py-1.5 font-mono text-sm outline-hidden focus:ring-2'
const buttonClass =
    'border-field text-primary-content hover:bg-accent/20 shrink-0 cursor-pointer rounded-md border px-3 py-1.5 text-sm disabled:cursor-not-allowed disabled:opacity-60'

const { translate } = useI18n()
const startOpen = useRoute().hash === `#${SECTION_ID}`

const saveNotification = ref<InstanceType<typeof SaveNotification> | null>(null)
const rows = ref<MappingRow[]>([])
const saved = ref<IPathMapping[]>([])
// Saving replaces every stored mapping, so nothing may be saved over a list that failed to load.
const loaded = ref(false)
const isSaving = ref(false)
const error = ref('')
const browsingKey = ref<number | null>(null)

let nextKey = 0
const toRow = (mapping?: Partial<IPathMapping>): MappingRow => ({
    key: nextKey++,
    sourcePath: mapping?.sourcePath ?? '',
    destinationPath: mapping?.destinationPath ?? '',
    mediaType: mapping?.mediaType ?? MEDIA_TYPE.MOVIE
})

const isBlank = (row: MappingRow): boolean => !row.sourcePath && !row.destinationPath

const snapshot = (list: Partial<IPathMapping>[]): string =>
    JSON.stringify(list.map((item) => [item.sourcePath, item.destinationPath, item.mediaType]))

// A row that was added and left empty is not a change.
const dirty = computed(
    () => snapshot(rows.value.filter((row) => !isBlank(row))) !== snapshot(saved.value)
)

const load = async (): Promise<void> => {
    try {
        saved.value = await services.mapping.getMappings()
        rows.value = saved.value.map(toRow)
        loaded.value = true
    } catch (failure) {
        error.value = apiErrorMessage(failure, translate('settings.integrations.pathMappingFailed'))
    }
}

const add = (): void => {
    rows.value.push(toRow())
}

const remove = (index: number): void => {
    rows.value.splice(index, 1)
}

const discard = (): void => {
    rows.value = saved.value.map(toRow)
    error.value = ''
}

const selectDestination = (path: string): void => {
    const row = rows.value.find((item) => item.key === browsingKey.value)
    if (row) row.destinationPath = path
    browsingKey.value = null
}

const save = async (): Promise<void> => {
    const filled = rows.value.filter((row) => !isBlank(row))
    if (filled.some((row) => !row.sourcePath || !row.destinationPath)) {
        error.value = translate('settings.integrations.pathMappingIncomplete')
        return
    }

    isSaving.value = true
    error.value = ''
    const payload = filled.map(({ sourcePath, destinationPath, mediaType }) => ({
        sourcePath,
        destinationPath,
        mediaType
    }))
    try {
        await services.mapping.setMappings(payload)
        saved.value = payload
        rows.value = payload.map(toRow)
        saveNotification.value?.show()
    } catch (failure) {
        error.value = apiErrorMessage(failure, translate('settings.integrations.pathMappingFailed'))
    } finally {
        isSaving.value = false
    }
}

onMounted(load)
</script>
