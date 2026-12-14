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
                    :connection-status="getConnectionStatus(item.type, item.instance.id)"
                    :summary="isSummary(item)"
                    :closable="isSaved(item)"
                    :webhook-url="buildWebhookUrl(item.type, item.instance.id)"
                    :last-sync="lastSynced[item.type]"
                    :syncing="syncing[item.type]"
                    @update:instance="
                        (inst) => updateLocalInstance(item.instance.id, inst, item.type)
                    "
                    @remove="removeLocalInstance(item.instance.id, item.type)"
                    @edit="editing.add(instanceKey(item))"
                    @close="editing.delete(instanceKey(item))"
                    @sync="syncNow(item.type)"
                    @test-connection="testConnection(item.type, item.instance)" />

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
import CardComponent from '@/components/common/CardComponent.vue'
import RadarrIcon from '@/components/icons/RadarrIcon.vue'
import SonarrIcon from '@/components/icons/SonarrIcon.vue'
import InstanceCard from '@/components/features/onboarding/InstanceCard.vue'
import AddInstanceButton from '@/components/features/onboarding/AddInstanceButton.vue'
import FolderSources from '@/components/features/folders/FolderSources.vue'
import services from '@/services'
import { useI18n } from '@/plugins/i18n'

interface ConnectionStatus {
    testing: boolean
    tested: boolean
    connected: boolean
    message: string
    version: string | null
}

interface ConnectionTestResult {
    isConnected: boolean
    message?: string
    version?: string
}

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

const LAST_SYNC_KEYS: Record<ArrType, string> = {
    radarr: 'radarr_last_synced_at',
    sonarr: 'sonarr_last_synced_at'
}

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

// Connection status per instance
const connectionStatuses = reactive<Record<string, Record<string, ConnectionStatus>>>({
    radarr: {},
    sonarr: {}
})

// Generate unique ID
const generateId = (): string => {
    return `${Date.now()}-${Math.random().toString(36).substring(2, 9)}`
}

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

// Get connection status for an instance
const getConnectionStatus = (type: 'radarr' | 'sonarr', id: string): ConnectionStatus => {
    return (
        connectionStatuses[type][id] || {
            testing: false,
            tested: false,
            connected: false,
            message: '',
            version: null
        }
    )
}

// Initialize connection status for an instance
const initConnectionStatus = (type: 'radarr' | 'sonarr', id: string): void => {
    if (!connectionStatuses[type][id]) {
        connectionStatuses[type][id] = {
            testing: false,
            tested: false,
            connected: false,
            message: '',
            version: null
        }
    }
}

// Parse instances from settings (handle both string and array formats)
const parseInstances = (value: string | IInstance[]): IInstance[] => {
    if (Array.isArray(value)) {
        return JSON.parse(JSON.stringify(value)) // Deep clone
    }
    if (typeof value === 'string' && value) {
        try {
            const parsed = JSON.parse(value)
            return Array.isArray(parsed) ? JSON.parse(JSON.stringify(parsed)) : []
        } catch {
            return []
        }
    }
    return []
}

// Validate that an instance has required fields
const isValidInstance = (instance: IInstance): boolean => {
    return !!(instance.url && instance.apiKey)
}

const normalizeInstanceUrl = (url: string): string => {
    const trimmed = url.trim()

    try {
        const parsed = new URL(trimmed)
        const path = parsed.pathname.replace(/\/+$/, '')
        return `${parsed.protocol.toLowerCase()}//${parsed.host.toLowerCase()}${path}`
    } catch {
        return trimmed.replace(/\/+$/, '').toLowerCase()
    }
}

const findDuplicateBackendUrls = (): string[] => {
    const duplicateUrls: string[] = []

    ;(['radarr', 'sonarr'] as const).forEach((type) => {
        const seen = new Map<string, string>()

        localInstances.value
            .filter((wrapper) => wrapper.type === type)
            .map((wrapper) => wrapper.instance)
            .filter(isValidInstance)
            .forEach((instance) => {
                const normalizedUrl = normalizeInstanceUrl(instance.url)
                if (seen.has(normalizedUrl)) {
                    duplicateUrls.push(instance.url)
                } else {
                    seen.set(normalizedUrl, instance.id)
                }
            })
    })

    return duplicateUrls
}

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

    const duplicateUrls = findDuplicateBackendUrls()
    if (duplicateUrls.length > 0) {
        return translate('settings.integrations.duplicateUrls', { list: duplicateUrls.join(', ') })
    }

    return null
}

const buildWebhookUrl = (type: ArrType, instanceId: string): string => {
    return `${window.location.origin}/api/webhook/${type}/${encodeURIComponent(instanceId)}`
}

const fetchLastSynced = async (): Promise<void> => {
    const values = await services.setting.getSettings<Record<string, string>>(
        Object.values(LAST_SYNC_KEYS)
    )
    lastSynced.radarr = values[LAST_SYNC_KEYS.radarr] ?? ''
    lastSynced.sonarr = values[LAST_SYNC_KEYS.sonarr] ?? ''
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
        .filter((item) => !getConnectionStatus(item.type, item.instance.id).tested)
        .forEach((item) => testConnection(item.type, item.instance))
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
    let radarrInsts = parseInstances(
        settingsStore.getSetting(SETTINGS.RADARR_INSTANCES) as string | IInstance[]
    )
    let sonarrInsts = parseInstances(
        settingsStore.getSetting(SETTINGS.SONARR_INSTANCES) as string | IInstance[]
    )

    // Filter to only valid instances (non-empty URL and ApiKey)
    radarrInsts = radarrInsts.filter(isValidInstance)
    sonarrInsts = sonarrInsts.filter(isValidInstance)

    // Fallback to legacy settings if no valid instances exist
    if (radarrInsts.length === 0) {
        const legacyUrl = settingsStore.getSetting(SETTINGS.RADARR_URL) as string
        const legacyKey = settingsStore.getSetting(SETTINGS.RADARR_API_KEY) as string
        if (legacyUrl && legacyKey) {
            radarrInsts = [
                {
                    id: 'default',
                    name: 'Radarr',
                    url: legacyUrl,
                    apiKey: legacyKey
                }
            ]
        }
    }

    if (sonarrInsts.length === 0) {
        const legacyUrl = settingsStore.getSetting(SETTINGS.SONARR_URL) as string
        const legacyKey = settingsStore.getSetting(SETTINGS.SONARR_API_KEY) as string
        if (legacyUrl && legacyKey) {
            sonarrInsts = [
                {
                    id: 'default',
                    name: 'Sonarr',
                    url: legacyUrl,
                    apiKey: legacyKey
                }
            ]
        }
    }

    const combined: InstanceWrapper[] = [
        ...radarrInsts.map((i) => ({ type: 'radarr' as const, instance: i })),
        ...sonarrInsts.map((i) => ({ type: 'sonarr' as const, instance: i }))
    ]

    localInstances.value = combined
    originalInstances.value = JSON.parse(JSON.stringify(combined))

    // Initialize connection statuses
    radarrInsts.forEach((inst) => initConnectionStatus('radarr', inst.id))
    sonarrInsts.forEach((inst) => initConnectionStatus('sonarr', inst.id))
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
            item.instance.name ||= item.type === 'radarr' ? 'Radarr' : 'Sonarr'
        })
        const instancesOf = (type: ArrType) =>
            localInstances.value
                .filter((item) => item.type === type && isValidInstance(item.instance))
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

        localInstances.value = localInstances.value.filter((item) => isValidInstance(item.instance))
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
    localInstances.value = JSON.parse(JSON.stringify(originalInstances.value))
    saveError.value = ''

    // Re-initialize connection statuses for current instances
    connectionStatuses.radarr = {}
    connectionStatuses.sonarr = {}
    localInstances.value.forEach((wrapper) =>
        initConnectionStatus(wrapper.type, wrapper.instance.id)
    )
    editing.clear()
    testSavedInstances()
}

// Handle add instance from unified button
const handleAddInstance = (type: 'radarr' | 'sonarr'): void => {
    const currentCount = localInstances.value.filter((i) => i.type === type).length
    const id = currentCount === 0 ? 'default' : generateId()
    const namePrefix = type === 'radarr' ? 'Radarr' : 'Sonarr'

    const instance: IInstance = {
        id,
        name: `${namePrefix} ${currentCount + 1}`,
        url: '',
        apiKey: ''
    }

    initConnectionStatus(type, id)
    localInstances.value.push({ type, instance })
}

// Update local instance
const updateLocalInstance = (
    id: string,
    updatedInstance: IInstance,
    type: 'radarr' | 'sonarr'
): void => {
    const index = localInstances.value.findIndex(
        (wrapper) => wrapper.instance.id === id && wrapper.type === type
    )
    if (index !== -1) {
        const previous = localInstances.value[index].instance
        const status = connectionStatuses[type][id]
        if (
            status &&
            (previous.url !== updatedInstance.url || previous.apiKey !== updatedInstance.apiKey)
        ) {
            status.tested = false
        }
        const newInstances = [...localInstances.value]
        newInstances[index].instance = updatedInstance
        localInstances.value = newInstances
    }
}

// Remove local instance
const removeLocalInstance = (id: string, type: 'radarr' | 'sonarr'): void => {
    delete connectionStatuses[type][id]
    localInstances.value = localInstances.value.filter(
        (wrapper) => !(wrapper.instance.id === id && wrapper.type === type)
    )
}

// Test Radarr connection
const testRadarrConnection = async (instance: IInstance): Promise<void> => {
    const status = connectionStatuses.radarr[instance.id]
    if (!status) return

    status.testing = true
    status.tested = false

    try {
        const result = await services.setting.testRadarrInstance<ConnectionTestResult>({
            url: instance.url,
            apiKey: instance.apiKey
        })
        status.connected = result.isConnected
        status.message = result.message || ''
        status.version = result.version || null
    } catch (error) {
        status.connected = false
        status.message = translate('settings.integrations.connectionFailed')
    } finally {
        status.testing = false
        status.tested = true
    }
}

// Test Sonarr connection
const testSonarrConnection = async (instance: IInstance): Promise<void> => {
    const status = connectionStatuses.sonarr[instance.id]
    if (!status) return

    status.testing = true
    status.tested = false

    try {
        const result = await services.setting.testSonarrInstance<ConnectionTestResult>({
            url: instance.url,
            apiKey: instance.apiKey
        })
        status.connected = result.isConnected
        status.message = result.message || ''
        status.version = result.version || null
    } catch (error) {
        status.connected = false
        status.message = translate('settings.integrations.connectionFailed')
    } finally {
        status.testing = false
        status.tested = true
    }
}

// Test connection
const testConnection = async (type: 'radarr' | 'sonarr', instance: IInstance): Promise<void> => {
    if (type === 'radarr') {
        await testRadarrConnection(instance)
    } else {
        await testSonarrConnection(instance)
    }
}

// Migrate legacy single instance to instances array
// Only runs if onboarding is NOT active (prevents race condition)
const migrateLegacySettings = (): void => {
    const onboardingStore = useOnboardingStore()

    // Don't migrate if onboarding is active - let onboarding handle it
    if (onboardingStore.isActive) {
        return
    }

    const radarrUrl = settingsStore.getSetting(SETTINGS.RADARR_URL) as string
    const radarrApiKey = settingsStore.getSetting(SETTINGS.RADARR_API_KEY) as string
    const sonarrUrl = settingsStore.getSetting(SETTINGS.SONARR_URL) as string
    const sonarrApiKey = settingsStore.getSetting(SETTINGS.SONARR_API_KEY) as string

    const existingRadarrInstances = parseInstances(
        settingsStore.getSetting(SETTINGS.RADARR_INSTANCES) as string | IInstance[]
    ).filter(isValidInstance)
    const existingSonarrInstances = parseInstances(
        settingsStore.getSetting(SETTINGS.SONARR_INSTANCES) as string | IInstance[]
    ).filter(isValidInstance)

    // Only migrate if no valid instances exist AND legacy settings are complete
    if (existingRadarrInstances.length === 0 && radarrUrl && radarrApiKey) {
        const instance: IInstance = {
            id: 'default',
            name: 'Radarr',
            url: radarrUrl,
            apiKey: radarrApiKey
        }
        initConnectionStatus('radarr', 'default')
        settingsStore.updateSetting(SETTINGS.RADARR_INSTANCES, [instance], true, true)
    }

    if (existingSonarrInstances.length === 0 && sonarrUrl && sonarrApiKey) {
        const instance: IInstance = {
            id: 'default',
            name: 'Sonarr',
            url: sonarrUrl,
            apiKey: sonarrApiKey
        }
        initConnectionStatus('sonarr', 'default')
        settingsStore.updateSetting(SETTINGS.SONARR_INSTANCES, [instance], true, true)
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
