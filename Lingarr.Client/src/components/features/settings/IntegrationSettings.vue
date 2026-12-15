<template>
    <SaveNotification ref="saveNotification" />

    <!-- Media Servers Section -->
    <CardComponent :title="translate('settings.integrations.title') || 'Media Servers'">
        <template #icon>
            <div class="flex gap-2">
                <RadarrIcon />
                <SonarrIcon />
            </div>
        </template>
        <template #description>
            {{ translate('settings.integrations.description') }}
        </template>
        <template #content>
            <div class="flex flex-wrap items-start gap-4">
                <InstanceCard
                    v-for="item in localInstances"
                    :key="instanceKey(item)"
                    :instance="item.instance"
                    :type="item.type"
                    :connection-status="statusOf(item.type, item.instance.id)"
                    :summary="isSummary(item)"
                    :closable="isSaved(item)"
                    :webhook-url="webhookUrl(item.type, item.instance.id)"
                    :last-sync="lastSynced[item.type]"
                    :syncing="syncing[item.type]"
                    @update:instance="
                        (inst) => updateLocalInstance(item.instance.id, inst, item.type)
                    "
                    @remove="removeLocalInstance(item.instance.id, item.type)"
                    @edit="editing.add(instanceKey(item))"
                    @close="editing.delete(instanceKey(item))"
                    @sync="syncNow(item.type)"
                    @test-connection="test(item.type, item.instance)" />

                <FolderSources ref="folderSources" />

                <AddInstanceButton
                    with-folder
                    :can-add-arr="localInstances.length < 10"
                    @add="handleAddInstance"
                    @add-folder="folderSources?.add()" />
            </div>

            <!-- Save/Discard Button Bar -->
            <div
                v-if="hasChanges"
                class="border-field flex items-center justify-end gap-3 border-t pt-4">
                <span class="text-secondary-content text-sm">
                    {{ translate('common.unsavedChanges') }}
                </span>
                <button
                    class="text-primary-content hover:bg-secondary border-field cursor-pointer rounded-md border px-4 py-2 text-sm transition-colors"
                    @click="discardChanges">
                    {{ translate('common.discard') }}
                </button>
                <button
                    :disabled="isSaving"
                    class="bg-accent text-accent-content cursor-pointer rounded-md px-4 py-2 text-sm font-medium hover:brightness-110 disabled:opacity-50"
                    @click="saveChanges">
                    {{ isSaving ? translate('common.saving') : translate('common.saveChanges') }}
                </button>
            </div>
            <p v-if="saveError" class="text-sm text-red-500" role="alert">{{ saveError }}</p>

            <div class="text-secondary-content space-y-1 text-sm">
                <p v-if="originalInstances.length > 0">
                    {{ translate('settings.integrations.webhookHint') }}
                </p>
                <p>
                    <router-link :to="{ name: 'mapping-settings' }" class="underline">
                        {{ translate('settings.integrations.pathMappingLink') }}
                    </router-link>
                    <span class="text-secondary-content/70">
                        {{ translate('settings.integrations.pathMappingHint') }}
                    </span>
                </p>
            </div>

            <!-- Cleanup Duplicates Section -->
            <div
                v-if="cleanupPreview?.hasCleanupCandidates"
                class="border-secondary-content/20 mt-6 border-t pt-4">
                <div class="flex items-center justify-between">
                    <div>
                        <h4 class="text-primary-content text-sm font-medium">
                            {{
                                translate('settings.integrations.cleanupTitle') ||
                                'Fix Duplicate Instances'
                            }}
                        </h4>
                        <p class="text-secondary-content mt-1 text-xs">
                            {{
                                translate('settings.integrations.cleanupDescription') ||
                                'If you see duplicate movies/shows after onboarding, click this button to consolidate all media to a single instance.'
                            }}
                        </p>
                    </div>
                    <button
                        class="border-field text-primary-content hover:bg-secondary cursor-pointer rounded-md border px-3 py-1.5 text-xs font-medium transition-colors disabled:opacity-50"
                        :disabled="isCleaningUp"
                        @click="cleanupDuplicates">
                        <span v-if="isCleaningUp" class="flex items-center gap-1">
                            <svg class="h-3 w-3 animate-spin" viewBox="0 0 24 24">
                                <circle
                                    class="opacity-25"
                                    cx="12"
                                    cy="12"
                                    r="10"
                                    stroke="currentColor"
                                    stroke-width="4"
                                    fill="none" />
                                <path
                                    class="opacity-75"
                                    fill="currentColor"
                                    d="M4 12a8 8 0 018-8V0C5.373 0 0 5.373 0 12h4zm2 5.291A7.962 7.962 0 014 12H0c0 3.042 1.135 5.824 3 7.938l3-2.647z" />
                            </svg>
                            {{ translate('common.cleaning') || 'Cleaning...' }}
                        </span>
                        <span v-else>
                            {{
                                translate('settings.integrations.cleanupButton') || 'Fix Duplicates'
                            }}
                        </span>
                    </button>
                </div>
                <div
                    v-if="cleanupResult"
                    :class="[
                        'mt-3 rounded-md p-3 text-sm',
                        cleanupResult.success
                            ? 'bg-green-500/10 text-green-600'
                            : 'bg-red-500/10 text-red-500'
                    ]">
                    {{ cleanupResult.message }}
                    <div
                        v-if="
                            cleanupResult.success &&
                            (cleanupResult.moviesReassigned > 0 ||
                                cleanupResult.showsReassigned > 0)
                        "
                        class="mt-1 text-xs opacity-75">
                        {{ cleanupResult.moviesReassigned }}
                        {{ translate('statistics.movies') || 'movies' }},
                        {{ cleanupResult.showsReassigned }}
                        {{ translate('statistics.tvShows') || 'shows' }}
                        <span v-if="cleanupResult.duplicatesRemoved > 0">
                            ({{ cleanupResult.duplicatesRemoved }}
                            {{ translate('statistics.duplicatesRemoved') || 'duplicates removed' }})
                        </span>
                    </div>
                </div>
            </div>
        </template>
    </CardComponent>
</template>

<script setup lang="ts">
import { computed, ref, reactive, onMounted, onUnmounted } from 'vue'
import { useSettingStore } from '@/store/setting'
import { useOnboardingStore } from '@/store/onboarding'
import SaveNotification from '@/components/common/SaveNotification.vue'
import { SETTINGS } from '@/ts'
import type { IInstance } from '@/ts/setting'
import type { ArrType, InstanceWrapper } from '@/utils/instanceBrand'
import {
    ARR_TYPES,
    duplicateUrls,
    INSTANCE_SETTINGS,
    isCompleteInstance,
    newInstance,
    savedInstances,
    storedInstances,
    webhookUrl
} from '@/utils/instances'
import { useInstanceConnections } from '@/composables/useInstanceConnections'
import CardComponent from '@/components/common/CardComponent.vue'
import RadarrIcon from '@/components/icons/RadarrIcon.vue'
import SonarrIcon from '@/components/icons/SonarrIcon.vue'
import InstanceCard from '@/components/features/onboarding/InstanceCard.vue'
import AddInstanceButton from '@/components/features/onboarding/AddInstanceButton.vue'
import FolderSources from '@/components/features/folders/FolderSources.vue'
import services from '@/services'
import { useI18n } from '@/plugins/i18n'

interface CleanupResult {
    success: boolean
    message: string
    moviesReassigned: number
    showsReassigned: number
    episodesReassigned: number
    duplicatesRemoved: number
    episodeDuplicatesRemoved: number
    instancesConsolidated: number
    reassignedInstanceIds: string[]
}

interface CleanupPreviewResult {
    hasCleanupCandidates: boolean
    hasDuplicateBackendConfigurations: boolean
    duplicateBackendConfigurations: number
    nonDefaultMovieCount: number
    nonDefaultShowCount: number
    nonDefaultEpisodeCount: number
}

const { translate } = useI18n()

const saveNotification = ref<InstanceType<typeof SaveNotification> | null>(null)
const settingsStore = useSettingStore()
const folderSources = ref<InstanceType<typeof FolderSources> | null>(null)

// Local state for unsaved changes
const localInstances = ref<InstanceWrapper[]>([])
const originalInstances = ref<InstanceWrapper[]>([])
const isSaving = ref(false)
const saveError = ref('')

// Saved instances show as status until their Edit button is used
const editing = reactive(new Set<string>())
const lastSynced = reactive<Record<ArrType, string>>({ radarr: '', sonarr: '' })
const syncing = reactive<Record<ArrType, boolean>>({ radarr: false, sonarr: false })
const syncTimers: Partial<Record<ArrType, ReturnType<typeof setTimeout>>> = {}

// Cleanup state
const isCleaningUp = ref(false)
const cleanupResult = ref<CleanupResult | null>(null)
const cleanupPreview = ref<CleanupPreviewResult | null>(null)

const { statusOf, test, forget } = useInstanceConnections()

// Deep equality check for instances
const instancesEqual = (a: InstanceWrapper[], b: InstanceWrapper[]): boolean => {
    if (a.length !== b.length) return false
    return JSON.stringify(a) === JSON.stringify(b)
}

// Computed to check if there are unsaved changes
const hasChanges = computed(() => {
    return !instancesEqual(localInstances.value, originalInstances.value)
})

const instanceKey = (item: InstanceWrapper): string => `${item.type}-${item.instance.id}`

const isSaved = (item: InstanceWrapper): boolean =>
    originalInstances.value.some((saved) => instanceKey(saved) === instanceKey(item))

const isSummary = (item: InstanceWrapper): boolean =>
    isSaved(item) && !editing.has(instanceKey(item))

const findDuplicateInstanceIds = (): string[] => {
    const duplicateIds: string[] = []

    ;(['radarr', 'sonarr'] as const).forEach((type) => {
        const seen = new Set<string>()

        localInstances.value
            .filter((wrapper) => wrapper.type === type)
            .forEach((wrapper) => {
                if (seen.has(wrapper.instance.id)) {
                    duplicateIds.push(`${type}:${wrapper.instance.id}`)
                    return
                }

                seen.add(wrapper.instance.id)
            })
    })

    return duplicateIds
}

const validateBeforeSave = (): string | null => {
    const duplicateIds = findDuplicateInstanceIds()
    if (duplicateIds.length > 0) {
        return translate('settings.integrations.duplicateIds', { list: duplicateIds.join(', ') })
    }

    const repeated = duplicateUrls(localInstances.value)
    if (repeated.length > 0) {
        return translate('settings.integrations.duplicateUrls', { list: repeated.join(', ') })
    }

    return null
}

const fetchLastSynced = async (): Promise<void> => {
    const values = await services.setting.getSettings<Record<string, string>>(
        ARR_TYPES.map((type) => INSTANCE_SETTINGS[type].lastSync)
    )
    for (const type of ARR_TYPES) {
        lastSynced[type] = values[INSTANCE_SETTINGS[type].lastSync] ?? ''
    }
}

// Starts the library sync and follows it for up to a minute
const syncNow = async (type: ArrType): Promise<void> => {
    const previous = lastSynced[type]
    syncing[type] = true
    const start = type === 'radarr' ? services.schedule.indexMovies : services.schedule.indexShows
    await start().catch((error) => {
        syncing[type] = false
        throw error
    })

    let attempts = 0
    const check = async () => {
        await fetchLastSynced()
        if (lastSynced[type] !== previous || ++attempts >= 30) {
            syncing[type] = false
            return
        }
        syncTimers[type] = setTimeout(check, 2000)
    }
    syncTimers[type] = setTimeout(check, 2000)
}

const testSavedInstances = (): void => {
    originalInstances.value
        .filter((item) => !statusOf(item.type, item.instance.id).tested)
        .forEach((item) => test(item.type, item.instance))
}

const fetchCleanupPreview = async (): Promise<void> => {
    try {
        cleanupPreview.value =
            await services.setting.getCleanupDuplicatePreview<CleanupPreviewResult>()
    } catch {
        cleanupPreview.value = null
    }
}

// Load instances from store into local state
const loadInstancesFromStore = (): void => {
    const combined: InstanceWrapper[] = ARR_TYPES.flatMap((type) =>
        savedInstances(settingsStore.getSetting, type).map((instance) => ({ type, instance }))
    )
    localInstances.value = combined
    originalInstances.value = JSON.parse(JSON.stringify(combined))
}

// Save changes to store
const saveChanges = async (): Promise<void> => {
    isSaving.value = true
    saveError.value = ''
    try {
        const validationError = validateBeforeSave()
        if (validationError) {
            saveError.value = validationError
            return
        }

        // A blank name would make the whole list be rejected, so fall back to the service name
        localInstances.value.forEach((item) => {
            item.instance.name ||= INSTANCE_SETTINGS[item.type].name
        })
        const instancesOf = (type: ArrType) =>
            localInstances.value
                .filter((item) => item.type === type && isCompleteInstance(item.instance))
                .map((item) => ({ ...item.instance }))

        await settingsStore.updateSetting(
            SETTINGS.RADARR_INSTANCES,
            instancesOf('radarr'),
            true,
            true
        )
        await settingsStore.updateSetting(
            SETTINGS.SONARR_INSTANCES,
            instancesOf('sonarr'),
            true,
            true
        )

        localInstances.value = localInstances.value.filter((item) =>
            isCompleteInstance(item.instance)
        )
        originalInstances.value = JSON.parse(JSON.stringify(localInstances.value))
        editing.clear()
        testSavedInstances()
        await fetchCleanupPreview()

        saveNotification.value?.show()
    } catch (error) {
        const reason = (error as { data?: unknown })?.data
        saveError.value =
            typeof reason === 'string' ? reason : translate('settings.integrations.saveFailed')
    } finally {
        isSaving.value = false
    }
}

// Discard changes and reset to original
const discardChanges = (): void => {
    // Edited instances must be tested again with what is saved
    localInstances.value.forEach(({ type, instance }) => forget(type, instance.id))
    localInstances.value = JSON.parse(JSON.stringify(originalInstances.value))
    saveError.value = ''
    editing.clear()
    testSavedInstances()
}

// Handle add instance from unified button
const handleAddInstance = (type: ArrType): void => {
    const existing = localInstances.value.filter((item) => item.type === type).length
    localInstances.value.push({ type, instance: newInstance(type, existing) })
}

// Update local instance
const updateLocalInstance = (id: string, updatedInstance: IInstance, type: ArrType): void => {
    const item = localInstances.value.find(
        (wrapper) => wrapper.instance.id === id && wrapper.type === type
    )
    if (!item) return

    const { url, apiKey } = item.instance
    if (url !== updatedInstance.url || apiKey !== updatedInstance.apiKey) forget(type, id)
    item.instance = updatedInstance
}

// Remove local instance
const removeLocalInstance = (id: string, type: ArrType): void => {
    forget(type, id)
    localInstances.value = localInstances.value.filter(
        (wrapper) => !(wrapper.instance.id === id && wrapper.type === type)
    )
}

// Migrate legacy single instance to instances array
// Only runs if onboarding is NOT active (prevents race condition)
const migrateLegacySettings = (): void => {
    // Don't migrate if onboarding is active - let onboarding handle it
    if (useOnboardingStore().isActive) return

    for (const type of ARR_TYPES) {
        if (storedInstances(settingsStore.getSetting, type).length > 0) continue

        const legacy = savedInstances(settingsStore.getSetting, type)
        if (legacy.length > 0) {
            settingsStore.updateSetting(INSTANCE_SETTINGS[type].list, legacy, true, true)
        }
    }
}

// Cleanup duplicate instances
const cleanupDuplicates = async (): Promise<void> => {
    if (
        typeof window !== 'undefined' &&
        !window.confirm(translate('settings.integrations.cleanupConfirm'))
    ) {
        return
    }

    isCleaningUp.value = true
    cleanupResult.value = null

    try {
        const result = await services.setting.cleanupDuplicateInstances<CleanupResult>()
        cleanupResult.value = result

        // Reload instances from store after cleanup
        if (result.success) {
            loadInstancesFromStore()
            await fetchCleanupPreview()
        }
    } catch (error) {
        cleanupResult.value = {
            success: false,
            message: translate('settings.integrations.connectionFailed'),
            moviesReassigned: 0,
            showsReassigned: 0,
            episodesReassigned: 0,
            duplicatesRemoved: 0,
            episodeDuplicatesRemoved: 0,
            instancesConsolidated: 0,
            reassignedInstanceIds: []
        }
    } finally {
        isCleaningUp.value = false
    }
}

onMounted(async () => {
    migrateLegacySettings()
    loadInstancesFromStore()
    testSavedInstances()
    await Promise.all([fetchLastSynced(), fetchCleanupPreview()])
})

onUnmounted(() => Object.values(syncTimers).forEach(clearTimeout))
</script>
