import { reactive } from 'vue'
import { HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr'
import { EventCallbacks, Hub, SignalRState, SignalRStore } from '@/ts/composables/signalR'

const RECONNECT_RETRY_DELAYS_MS = [0, 2000, 5000, 10000, 30000]
const MAX_RECONNECT_DELAY_MS = 60000

let signalRInstance: SignalRStore | null = null

export const createSignalRStore = (): SignalRStore => {
    const state = reactive<SignalRState>({
        hubs: {}
    })

    const connectionPromises = new Map<string, Promise<void>>()
    const joinedGroups = new Map<string, Map<string, { group: string }>>()
    const reconnectedListeners = new Map<string, Set<() => void>>()
    let lifecycleListenersAttached = false

    const getJoinedGroups = (hubName: string): Map<string, { group: string }> => {
        const existing = joinedGroups.get(hubName)
        if (existing) {
            return existing
        }

        const groups = new Map<string, { group: string }>()
        joinedGroups.set(hubName, groups)
        return groups
    }

    const getReconnectedListeners = (hubName: string): Set<() => void> => {
        const existing = reconnectedListeners.get(hubName)
        if (existing) {
            return existing
        }

        const listeners = new Set<() => void>()
        reconnectedListeners.set(hubName, listeners)
        return listeners
    }

    const notifyReconnected = (hubName: string): void => {
        for (const callback of getReconnectedListeners(hubName)) {
            try {
                callback()
            } catch (err) {
                console.error(`Error in reconnect callback for hub ${hubName}:`, err)
            }
        }
    }

    const rejoinGroups = async (hubName: string): Promise<void> => {
        const hubConnection = state.hubs[hubName]
        if (!hubConnection?.connection) {
            return
        }

        for (const groupName of getJoinedGroups(hubName).values()) {
            try {
                await hubConnection.connection.invoke('JoinGroup', groupName)
            } catch (err) {
                console.error(`Error rejoining group ${groupName.group} in hub ${hubName}:`, err)
            }
        }
    }

    const startHubConnection = async (hubName: string, notifyOnConnect: boolean): Promise<void> => {
        const hubEntry = state.hubs[hubName]
        if (!hubEntry) {
            return
        }

        if (hubEntry.connection.state !== HubConnectionState.Disconnected) {
            const pending = connectionPromises.get(hubName)
            if (pending) {
                await pending
            }
            return
        }

        if (!connectionPromises.has(hubName)) {
            const startPromise = (async () => {
                try {
                    await hubEntry.connection.start()
                    hubEntry.isConnected = true
                    hubEntry.lastError = null
                    await rejoinGroups(hubName)
                    if (notifyOnConnect) {
                        notifyReconnected(hubName)
                    }
                } catch (error) {
                    hubEntry.isConnected = false
                    hubEntry.lastError = error as Error
                    console.error(`SignalR ${hubName} Connection Error:`, error)
                } finally {
                    connectionPromises.delete(hubName)
                }
            })()

            connectionPromises.set(hubName, startPromise)
        }

        await connectionPromises.get(hubName)
    }

    const handleClientResume = (): void => {
        if (typeof document !== 'undefined' && document.visibilityState === 'hidden') {
            return
        }

        for (const hubName of Object.keys(state.hubs)) {
            const hubEntry = state.hubs[hubName]
            if (hubEntry?.connection.state === HubConnectionState.Disconnected) {
                void startHubConnection(hubName, true)
            }
        }
    }

    const attachLifecycleListeners = (): void => {
        if (lifecycleListenersAttached) {
            return
        }

        lifecycleListenersAttached = true
        if (typeof document !== 'undefined') {
            document.addEventListener('visibilitychange', () => {
                if (document.visibilityState === 'visible') {
                    handleClientResume()
                }
            })
        }
        if (typeof window !== 'undefined') {
            window.addEventListener('focus', handleClientResume)
            window.addEventListener('online', handleClientResume)
        }
    }

    const ensureConnected = async (hubName: string): Promise<void> => {
        const hubEntry = state.hubs[hubName]
        if (!hubEntry) {
            return
        }

        if (hubEntry.connection.state === HubConnectionState.Disconnected) {
            await startHubConnection(hubName, true)
        } else if (connectionPromises.has(hubName)) {
            await connectionPromises.get(hubName)
        }
    }

    const connect = async (hubName: string, url: string): Promise<Hub> => {
        attachLifecycleListeners()

        if (!state.hubs[hubName]) {
            const connection = new HubConnectionBuilder()
                .withUrl(url)
                .configureLogging(LogLevel.None)
                .withAutomaticReconnect({
                    nextRetryDelayInMilliseconds: (retryContext) =>
                        RECONNECT_RETRY_DELAYS_MS[retryContext.previousRetryCount] ??
                        MAX_RECONNECT_DELAY_MS
                })
                .build()

            state.hubs[hubName] = {
                connection,
                isConnected: false,
                lastError: null
            }

            connection.onreconnecting(() => {
                state.hubs[hubName].isConnected = false
            })

            connection.onreconnected(() => {
                state.hubs[hubName].isConnected = true
                state.hubs[hubName].lastError = null
                void rejoinGroups(hubName).finally(() => notifyReconnected(hubName))
            })

            connection.onclose((error) => {
                state.hubs[hubName].isConnected = false
                if (error) {
                    state.hubs[hubName].lastError = error
                }
            })

            await startHubConnection(hubName, false)
        } else if (state.hubs[hubName].connection.state === HubConnectionState.Disconnected) {
            await startHubConnection(hubName, true)
        } else if (connectionPromises.has(hubName)) {
            await connectionPromises.get(hubName)
        }

        const hubConnection = state.hubs[hubName]

        return {
            joinGroup: async (groupName: { group: string }): Promise<void> => {
                getJoinedGroups(hubName).set(groupName.group, groupName)
                if (
                    hubConnection.connection &&
                    hubConnection.connection.state === HubConnectionState.Connected
                ) {
                    try {
                        await hubConnection.connection.invoke('JoinGroup', groupName)
                    } catch (err) {
                        console.error(
                            `Error joining group ${groupName.group} in hub ${hubName}:`,
                            err
                        )
                    }
                }
            },
            leaveGroup: async (groupName: { group: string }): Promise<void> => {
                getJoinedGroups(hubName).delete(groupName.group)
                if (
                    hubConnection.connection &&
                    hubConnection.connection.state === HubConnectionState.Connected
                ) {
                    try {
                        await hubConnection.connection.invoke('LeaveGroup', groupName)
                    } catch (err) {
                        console.error(
                            `Error leaving group ${groupName.group} in hub ${hubName}:`,
                            err
                        )
                    }
                }
            },
            send: async (event: string, ...args: unknown[]): Promise<void> => {
                if (
                    hubConnection.connection &&
                    hubConnection.connection.state === HubConnectionState.Connected
                ) {
                    try {
                        await hubConnection.connection.invoke(event, ...args)
                    } catch (err) {
                        console.error(`Error sending ${event} to hub ${hubName}:`, err)
                    }
                }
            },
            on: <K extends keyof EventCallbacks>(event: K, callback: EventCallbacks[K]): void => {
                if (hubConnection.connection) {
                    hubConnection.connection.on(event, callback)
                }
            },
            off: <K extends keyof EventCallbacks>(event: K, callback: EventCallbacks[K]): void => {
                if (hubConnection.connection) {
                    hubConnection.connection.off(event, callback)
                }
            },
            onReconnected: (callback: () => void): void => {
                getReconnectedListeners(hubName).add(callback)
            },
            offReconnected: (callback: () => void): void => {
                getReconnectedListeners(hubName).delete(callback)
            }
        }
    }

    return {
        state,
        connect,
        ensureConnected
    }
}

export const useSignalR = (): SignalRStore => {
    if (!signalRInstance) {
        signalRInstance = createSignalRStore()
    }
    return signalRInstance
}
