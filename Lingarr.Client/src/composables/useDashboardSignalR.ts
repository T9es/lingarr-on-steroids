import { ref } from 'vue'
import { useSignalR } from './useSignalR'
import services from '@/services'
import { useTranslationRequestStore } from '@/store/translationRequest'
import type { IRequestProgress, ITranslationRequest } from '@/ts'

export interface ActiveTranslation {
    id: number
    jobId: string
    title: string
    mediaType: string
    sourceLanguage: string
    targetLanguage: string
    progress: number
    status: string
    startedAt: Date
}

export interface DashboardRealtimeState {
    isConnected: boolean
    activeTranslations: Map<number, ActiveTranslation>
    activeCount: number
    lastUpdate: Date | null
    lastCompletedRequestId: number | null
}

export function useDashboardSignalR() {
    const signalR = useSignalR()
    const translationRequestStore = useTranslationRequestStore()

    const state = ref<DashboardRealtimeState>({
        isConnected: false,
        activeTranslations: new Map(),
        activeCount: 0,
        lastUpdate: null,
        lastCompletedRequestId: null
    })

    const handleRequestProgress = (progress: IRequestProgress) => {
        const existing = state.value.activeTranslations.get(progress.id)
        const isCompleted = progress.status === 'Completed'
        const isTerminal =
            isCompleted ||
            progress.status === 'Failed' ||
            progress.status === 'Cancelled' ||
            progress.status === 'Interrupted'

        if (isTerminal) {
            state.value.activeTranslations.delete(progress.id)
            state.value.activeCount = state.value.activeTranslations.size
            if (isCompleted) {
                state.value.lastCompletedRequestId = progress.id
            }
        } else {
            const translation: ActiveTranslation = {
                id: progress.id,
                jobId: progress.jobId,
                title: progress.title,
                mediaType: progress.mediaType,
                sourceLanguage: progress.sourceLanguage,
                targetLanguage: progress.targetLanguage,
                progress: progress.progress,
                status: progress.status,
                startedAt:
                    existing?.startedAt ||
                    (progress.startedAt ? new Date(progress.startedAt) : new Date())
            }
            state.value.activeTranslations.set(progress.id, translation)
            state.value.activeCount = state.value.activeTranslations.size
        }

        state.value.lastUpdate = new Date()
    }

    const handleRequestActive = (request: { count: number }) => {
        state.value.activeCount = request.count
        state.value.lastUpdate = new Date()
        translationRequestStore.setActiveCount(request.count)
    }

    /**
     * Loads initial running translations from the REST API.
     * This seeds the activeTranslations Map with currently running jobs
     * that were already in progress before the page loaded.
     * Called once on mount, before SignalR events start arriving.
     */
    const loadInitialTranslations = async () => {
        try {
            const requests =
                await services.translationRequest.getInProgressRequests<ITranslationRequest[]>()

            if (!Array.isArray(requests) || requests.length === 0) {
                return
            }

            let addedCount = 0
            for (const request of requests) {
                const numericId = request.id
                if (!numericId) continue

                if (state.value.activeTranslations.has(numericId)) {
                    continue
                }

                const translation: ActiveTranslation = {
                    id: numericId,
                    jobId: String(numericId),
                    title: request.title ?? `Translation #${numericId}`,
                    mediaType: request.mediaType ?? 'Movie',
                    sourceLanguage: request.sourceLanguage ?? '',
                    targetLanguage: request.targetLanguage ?? '',
                    progress: request.progress ?? 0,
                    status: request.status ?? 'InProgress',
                    startedAt: request.startedAt ? new Date(request.startedAt) : new Date()
                }

                state.value.activeTranslations.set(numericId, translation)
                addedCount++
            }

            if (addedCount > 0) {
                state.value.activeCount = state.value.activeTranslations.size
                state.value.lastUpdate = new Date()
            }
        } catch (error) {
            console.warn('Failed to load initial translations:', error)
        }
    }

    const handleReconnected = () => {
        state.value.isConnected = true
        void loadInitialTranslations()
    }

    const connect = async () => {
        try {
            const hub = await signalR.connect('TranslationRequests', '/signalr/TranslationRequests')

            await hub.joinGroup({ group: 'TranslationRequests' })

            hub.on('RequestProgress', handleRequestProgress)
            hub.on('RequestActive', handleRequestActive)
            hub.onReconnected?.(handleReconnected)

            state.value.isConnected = true
        } catch (error) {
            console.error('Failed to connect to dashboard SignalR:', error)
            state.value.isConnected = false
        }
    }

    const disconnect = async () => {
        const hubState = signalR.state.hubs['TranslationRequests']
        if (hubState?.connection) {
            const hub = {
                on: hubState.connection.on.bind(hubState.connection),
                off: hubState.connection.off.bind(hubState.connection)
            }
            hub.off('RequestProgress', handleRequestProgress)
            hub.off('RequestActive', handleRequestActive)
        }
        state.value.isConnected = false
    }

    const getActiveTranslations = (): ActiveTranslation[] => {
        return Array.from(state.value.activeTranslations.values())
    }

    return {
        state,
        connect,
        disconnect,
        getActiveTranslations,
        loadInitialTranslations
    }
}
