<template>
    <div class="space-y-4">
        <p v-if="types.length === 0" class="text-secondary-content text-sm">
            {{ translate('onboarding.files.nothing') }}
        </p>

        <section
            v-for="type in types"
            :key="type"
            class="space-y-3 rounded-lg border p-4"
            :style="instanceTint(type)">
            <h3 class="text-primary-content font-semibold">
                {{ translate(type === 'radarr' ? 'navigation.movies' : 'navigation.tvShows') }}
            </h3>
            <p class="text-primary-content flex items-start gap-2 text-sm" role="status">
                <span class="mt-1.5 h-2 w-2 shrink-0 rounded-full" :class="state(type).dot"></span>
                <span class="min-w-0 break-words">{{ state(type).text }}</span>
            </p>

            <form
                v-if="!isReading(type) && (summaryOf(type)?.unreadableFolders ?? 0) > 0"
                class="space-y-3"
                @submit.prevent="applyMapping(type)">
                <p class="text-secondary-content text-sm">
                    {{ translate('onboarding.files.mappingHint', { service: serviceName(type) }) }}
                </p>
                <label class="text-secondary-content block text-xs">
                    {{ translate('onboarding.files.from', { service: serviceName(type) }) }}
                    <input v-model.trim="mapping[type].source" type="text" :class="inputClass" />
                </label>
                <label class="text-secondary-content block text-xs">
                    {{ translate('onboarding.files.to') }}
                    <span class="flex gap-2">
                        <input
                            v-model.trim="mapping[type].destination"
                            type="text"
                            :class="inputClass" />
                        <button type="button" :class="buttonClass" @click="browsing = type">
                            {{ translate('onboarding.files.browse') }}
                        </button>
                    </span>
                </label>
                <button
                    type="submit"
                    :class="buttonClass"
                    :disabled="!mapping[type].source || !mapping[type].destination">
                    {{ translate('onboarding.files.apply') }}
                </button>
            </form>
        </section>

        <button v-if="types.length" type="button" :class="buttonClass" @click="recheck">
            {{ translate('onboarding.files.checkAgain') }}
        </button>
        <p v-if="error" role="alert" class="text-sm text-red-500">{{ error }}</p>

        <DirectoryModal :is-open="browsing !== null" @close="browsing = null" @select="selected" />
    </div>
</template>

<script setup lang="ts">
import { computed, onMounted, onUnmounted, reactive, ref } from 'vue'
import services from '@/services'
import { useOnboardingStore } from '@/store/onboarding'
import { useI18n } from '@/plugins/i18n'
import { type IMediaAccess, MEDIA_TYPE } from '@/ts'
import { apiErrorMessage } from '@/utils/apiError'
import { type ArrType, instanceTint } from '@/utils/instanceBrand'
import { ARR_TYPES, INSTANCE_SETTINGS, isCompleteInstance } from '@/utils/instances'
import DirectoryModal from '@/components/features/settings/DirectoryModal.vue'

const POLL_MS = 3000
const MAX_POLLS = 100

const buttonClass =
    'border-field text-primary-content hover:bg-accent/20 shrink-0 cursor-pointer rounded-md border px-3 py-1.5 text-sm disabled:cursor-not-allowed disabled:opacity-60'
const inputClass =
    'bg-primary border-field focus:ring-accent text-primary-content mt-1 w-full rounded-md border px-2 py-1.5 font-mono text-sm outline-hidden focus:ring-2'

const parentOf = (path: string) => path.replace(/[\\/]+$/, '').replace(/[\\/][^\\/]*$/, '')

/** The library folder: a movie sits one level below it, an episode usually in a season folder. */
const libraryFolderOf = (path: string) => {
    const inSeasonFolder = /[\\/](season \d+|specials)[\\/]*$/i.test(path)
    return parentOf(inSeasonFolder ? parentOf(path) : path) || path
}

const { translate } = useI18n()
const onboardingStore = useOnboardingStore()

const access = ref<IMediaAccess | null>(null)
const lastSync = reactive<Record<ArrType, string>>({ radarr: '', sonarr: '' })
// The last-sync time from before a sync started here, until a newer one replaces it.
const awaiting = reactive<Record<ArrType, string | null>>({ radarr: null, sonarr: null })
const mapping = reactive({
    radarr: { source: '', destination: '' },
    sonarr: { source: '', destination: '' }
})
const browsing = ref<ArrType | null>(null)
const error = ref('')
const polls = ref(0)
let timer: number | undefined
let unmounted = false

const types = computed(() =>
    ARR_TYPES.filter((type) =>
        onboardingStore.instances.some(
            (item) => item.type === type && isCompleteInstance(item.instance)
        )
    )
)

const serviceName = (type: ArrType) => INSTANCE_SETTINGS[type].name
const summaryOf = (type: ArrType) =>
    type === 'radarr' ? access.value?.movies : access.value?.episodes

// Waiting ends after MAX_POLLS, so a sync that never succeeds does not look busy for ever.
const isReading = (type: ArrType) =>
    polls.value < MAX_POLLS &&
    (awaiting[type] !== null || (summaryOf(type)?.items === 0 && !lastSync[type]))

const state = (type: ArrType) => {
    const summary = summaryOf(type)
    if (!summary || isReading(type)) {
        return {
            dot: 'bg-secondary-content/50 animate-pulse',
            text: translate('onboarding.files.reading')
        }
    }
    if (summary.items === 0) {
        return {
            dot: 'bg-yellow-500',
            text: translate('onboarding.files.empty', { service: serviceName(type) })
        }
    }
    if (summary.unreadableFolders > 0) {
        return {
            dot: 'bg-red-500',
            text: translate('onboarding.files.unreadable', {
                count: summary.unreadableFolders,
                total: summary.checkedFolders,
                path: summary.unreadableExample ?? ''
            })
        }
    }
    if (summary.canWrite === false) {
        return { dot: 'bg-red-500', text: translate('onboarding.files.readOnly') }
    }
    return {
        dot: 'bg-green-500',
        text: translate('onboarding.files.ok', { count: summary.items })
    }
}

const load = async () => {
    window.clearTimeout(timer)
    error.value = ''
    try {
        const keys = ARR_TYPES.map((type) => INSTANCE_SETTINGS[type].lastSync)
        const [result, settings] = await Promise.all([
            services.media.access(),
            services.setting.getSettings<Record<string, string>>(keys)
        ])
        access.value = result
        for (const type of ARR_TYPES) {
            lastSync[type] = settings[INSTANCE_SETTINGS[type].lastSync] ?? ''
            if (awaiting[type] !== lastSync[type]) awaiting[type] = null

            const example = summaryOf(type)?.unreadableExample
            if (example && !mapping[type].source) {
                mapping[type].source = libraryFolderOf(example)
            }
        }
    } catch (failure) {
        error.value = apiErrorMessage(failure, translate('onboarding.failed'))
    }
    if (!unmounted && types.value.some(isReading)) {
        polls.value++
        timer = window.setTimeout(load, POLL_MS)
    }
}

const recheck = () => {
    polls.value = 0
    return load()
}

const applyMapping = async (type: ArrType) => {
    const added = {
        sourcePath: mapping[type].source,
        destinationPath: mapping[type].destination,
        mediaType: type === 'radarr' ? MEDIA_TYPE.MOVIE : MEDIA_TYPE.SHOW
    }
    try {
        // An earlier attempt for the same path would keep winning, so it is replaced.
        const others = (await services.mapping.getMappings()).filter(
            (other) => other.sourcePath !== added.sourcePath || other.mediaType !== added.mediaType
        )
        await services.mapping.setMappings([...others, added])
        awaiting[type] = lastSync[type]
        await onboardingStore.sync(type)
    } catch (failure) {
        awaiting[type] = null
        error.value = apiErrorMessage(failure, translate('onboarding.failed'))
        return
    }
    await recheck()
}

const selected = (path: string) => {
    if (browsing.value) mapping[browsing.value].destination = path
    browsing.value = null
}

onMounted(load)
onUnmounted(() => {
    unmounted = true
    window.clearTimeout(timer)
})
</script>
