import { reactive } from 'vue'
import services from '@/services'
import { useI18n } from '@/plugins/i18n'
import type { IInstance } from '@/ts/setting'
import type { ArrType } from '@/utils/instanceBrand'

export interface ConnectionStatus {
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

const UNTESTED: ConnectionStatus = {
    testing: false,
    tested: false,
    connected: false,
    message: '',
    version: null
}

/** Connection tests of instance cards. Testing never saves anything. */
export const useInstanceConnections = () => {
    const { translate } = useI18n()
    const statuses = reactive<Record<string, ConnectionStatus>>({})
    const keyOf = (type: ArrType, id: string) => `${type}-${id}`

    const statusOf = (type: ArrType, id: string) => statuses[keyOf(type, id)] ?? UNTESTED

    const forget = (type: ArrType, id: string) => {
        delete statuses[keyOf(type, id)]
    }

    const test = async (type: ArrType, instance: IInstance) => {
        const key = keyOf(type, instance.id)
        statuses[key] = { ...UNTESTED, testing: true }
        const request = { url: instance.url, apiKey: instance.apiKey }
        try {
            const result =
                type === 'radarr'
                    ? await services.setting.testRadarrInstance<ConnectionTestResult>(request)
                    : await services.setting.testSonarrInstance<ConnectionTestResult>(request)
            statuses[key] = {
                testing: false,
                tested: true,
                connected: result.isConnected,
                message: result.message || '',
                version: result.version || null
            }
        } catch {
            statuses[key] = {
                ...UNTESTED,
                tested: true,
                message: translate('settings.integrations.connectionFailed')
            }
        }
    }

    return { statusOf, test, forget }
}
