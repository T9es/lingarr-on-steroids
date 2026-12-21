import { SETTINGS } from '@/ts'
import type { IInstance, ISettings } from '@/ts/setting'
import type { ArrType, InstanceWrapper } from '@/utils/instanceBrand'

type GetSetting = (key: keyof ISettings) => unknown

export const ARR_TYPES: ArrType[] = ['radarr', 'sonarr']

export const INSTANCE_SETTINGS = {
    radarr: {
        name: 'Radarr',
        list: SETTINGS.RADARR_INSTANCES,
        url: SETTINGS.RADARR_URL,
        apiKey: SETTINGS.RADARR_API_KEY,
        lastSync: 'radarr_last_synced_at'
    },
    sonarr: {
        name: 'Sonarr',
        list: SETTINGS.SONARR_INSTANCES,
        url: SETTINGS.SONARR_URL,
        apiKey: SETTINGS.SONARR_API_KEY,
        lastSync: 'sonarr_last_synced_at'
    }
} as const

export const isCompleteInstance = (instance: IInstance) => !!(instance.url && instance.apiKey)

/** The complete instances in the instance list setting. */
export const storedInstances = (getSetting: GetSetting, type: ArrType): IInstance[] => {
    const value = getSetting(INSTANCE_SETTINGS[type].list)
    if (!value) return []
    try {
        const parsed = typeof value === 'string' ? JSON.parse(value) : value
        // A copy, so that editing a form does not change the stored setting.
        return Array.isArray(parsed)
            ? (JSON.parse(JSON.stringify(parsed)) as IInstance[]).filter(isCompleteInstance)
            : []
    } catch {
        return []
    }
}

/** Stored instances, or the single server configured by older versions. */
export const savedInstances = (getSetting: GetSetting, type: ArrType): IInstance[] => {
    const stored = storedInstances(getSetting, type)
    if (stored.length > 0) return stored

    const url = getSetting(INSTANCE_SETTINGS[type].url) as string | undefined
    const apiKey = getSetting(INSTANCE_SETTINGS[type].apiKey) as string | undefined
    // "default" is the ID the server assumes for that older configuration.
    return url && apiKey ? [{ id: 'default', name: INSTANCE_SETTINGS[type].name, url, apiKey }] : []
}

export const newInstance = (type: ArrType, existing: number): IInstance => ({
    id: existing === 0 ? 'default' : `${Date.now()}-${Math.random().toString(36).substring(2, 9)}`,
    name: `${INSTANCE_SETTINGS[type].name} ${existing + 1}`,
    url: '',
    apiKey: ''
})

const normalizeUrl = (url: string): string => {
    const trimmed = url.trim()
    try {
        const parsed = new URL(trimmed)
        const path = parsed.pathname.replace(/\/+$/, '')
        return `${parsed.protocol.toLowerCase()}//${parsed.host.toLowerCase()}${path}`
    } catch {
        return trimmed.replace(/\/+$/, '').toLowerCase()
    }
}

/** Addresses entered twice for the same type, which would sync one library twice. */
export const duplicateUrls = (items: InstanceWrapper[]): string[] => {
    const seen = new Set<string>()
    return items
        .filter(({ instance }) => isCompleteInstance(instance))
        .filter(({ type, instance }) => {
            const key = `${type} ${normalizeUrl(instance.url)}`
            const duplicate = seen.has(key)
            seen.add(key)
            return duplicate
        })
        .map(({ instance }) => instance.url)
}

export const webhookUrl = (type: ArrType, instanceId: string) =>
    `${window.location.origin}/api/webhook/${type}/${encodeURIComponent(instanceId)}`
