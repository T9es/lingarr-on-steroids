import { AxiosError, AxiosResponse, AxiosStatic } from 'axios'
import {
    IRetryFailedRequestsResponse,
    IRetryTranslationRequestResponse,
    ITranslationRequest,
    ITranslationRequestLog,
    ITranslationRequestsOverview,
    ITranslationRequestService,
    RequestCallOptions
} from '@/ts'

const DEFAULT_READ_TIMEOUT_MS = 15000
const DEFAULT_ACTION_TIMEOUT_MS = 30000

const buildReadConfig = (options?: RequestCallOptions) => ({
    timeout: options?.timeout ?? DEFAULT_READ_TIMEOUT_MS,
    signal: options?.signal
})

const unwrapError = (error: AxiosError) => error.response ?? error

const service = (
    http: AxiosStatic,
    resource = '/api/translationRequest'
): ITranslationRequestService => ({
    getActiveCount<T>(options?: RequestCallOptions): Promise<T> {
        return new Promise((resolve, reject) => {
            http.get(`${resource}/active`, buildReadConfig(options))
                .then((response: AxiosResponse<T>) => {
                    resolve(response.data)
                })
                .catch((error: AxiosError) => {
                    reject(unwrapError(error))
                })
        })
    },
    getFailedRequests<T>(options?: RequestCallOptions): Promise<T> {
        return new Promise((resolve, reject) => {
            http.get(`${resource}/failed`, buildReadConfig(options))
                .then((response: AxiosResponse<T>) => {
                    resolve(response.data)
                })
                .catch((error: AxiosError) => {
                    reject(unwrapError(error))
                })
        })
    },
    getInProgressRequests<T>(options?: RequestCallOptions): Promise<T> {
        return new Promise((resolve, reject) => {
            http.get(`${resource}/inprogress`, buildReadConfig(options))
                .then((response: AxiosResponse<T>) => {
                    resolve(response.data)
                })
                .catch((error: AxiosError) => {
                    reject(unwrapError(error))
                })
        })
    },
    overview(
        pageNumber: number,
        searchQuery: string,
        orderBy: string,
        ascending: boolean,
        pageSize = 20,
        sectionLimit = 100,
        options?: RequestCallOptions
    ): Promise<ITranslationRequestsOverview> {
        return new Promise((resolve, reject) => {
            http.get(
                `${resource}/overview`.addParams({
                    pageNumber,
                    searchQuery,
                    orderBy,
                    ascending,
                    pageSize,
                    sectionLimit
                }),
                buildReadConfig(options)
            )
                .then((response: AxiosResponse<ITranslationRequestsOverview>) => {
                    resolve(response.data)
                })
                .catch((error: AxiosError) => {
                    reject(unwrapError(error))
                })
        })
    },
    getRecentCompleted<T>(offset = 0, limit = 10, options?: RequestCallOptions): Promise<T> {
        return new Promise((resolve, reject) => {
            http.get(`${resource}/recent`.addParams({ offset, limit }), buildReadConfig(options))
                .then((response: AxiosResponse<T>) => {
                    resolve(response.data)
                })
                .catch((error: AxiosError) => {
                    reject(unwrapError(error))
                })
        })
    },
    requests<T>(
        pageNumber: number,
        searchQuery: string,
        orderBy: string,
        ascending: boolean,
        options?: RequestCallOptions
    ): Promise<T> {
        return new Promise((resolve, reject) => {
            http.get(
                `${resource}/requests`.addParams({
                    pageNumber: pageNumber,
                    searchQuery: searchQuery,
                    orderBy: orderBy,
                    ascending: ascending
                }),
                buildReadConfig(options)
            )
                .then((response: AxiosResponse<T>) => {
                    resolve(response.data)
                })
                .catch((error: AxiosError) => {
                    reject(unwrapError(error))
                })
        })
    },
    cancel<T>(translationRequest: ITranslationRequest): Promise<T> {
        return new Promise((resolve, reject) => {
            http.post(`${resource}/cancel`, translationRequest, {
                timeout: DEFAULT_ACTION_TIMEOUT_MS
            })
                .then((response: AxiosResponse<T>) => {
                    resolve(response.data)
                })
                .catch((error: AxiosError) => {
                    reject(unwrapError(error))
                })
        })
    },
    remove<T>(translationRequest: ITranslationRequest): Promise<T> {
        return new Promise((resolve, reject) => {
            http.post(`${resource}/remove`, translationRequest, {
                timeout: DEFAULT_ACTION_TIMEOUT_MS
            })
                .then((response: AxiosResponse<T>) => {
                    resolve(response.data)
                })
                .catch((error: AxiosError) => {
                    reject(unwrapError(error))
                })
        })
    },
    retry(translationRequest: ITranslationRequest): Promise<IRetryTranslationRequestResponse> {
        return new Promise((resolve, reject) => {
            http.post(`${resource}/retry`, translationRequest, {
                timeout: DEFAULT_ACTION_TIMEOUT_MS
            })
                .then((response: AxiosResponse<IRetryTranslationRequestResponse>) => {
                    resolve(response.data)
                })
                .catch((error: AxiosError) => {
                    reject(unwrapError(error))
                })
        })
    },
    retryAllFailed(): Promise<IRetryFailedRequestsResponse> {
        return new Promise((resolve, reject) => {
            http.post(`${resource}/retry-all-failed`, undefined, {
                timeout: DEFAULT_ACTION_TIMEOUT_MS
            })
                .then((response: AxiosResponse<IRetryFailedRequestsResponse>) => {
                    resolve(response.data)
                })
                .catch((error: AxiosError) => {
                    reject(unwrapError(error))
                })
        })
    },
    removeAllFailed<T>(): Promise<T> {
        return new Promise((resolve, reject) => {
            http.post(`${resource}/remove-all-failed`, undefined, {
                timeout: DEFAULT_ACTION_TIMEOUT_MS
            })
                .then((response: AxiosResponse<T>) => {
                    resolve(response.data)
                })
                .catch((error: AxiosError) => {
                    reject(unwrapError(error))
                })
        })
    },
    reenqueueQueued<T>(includeInProgress = false): Promise<T> {
        return new Promise((resolve, reject) => {
            http.post(`${resource}/reenqueue`.addParams({ includeInProgress }), null, {
                timeout: DEFAULT_ACTION_TIMEOUT_MS
            })
                .then((response: AxiosResponse<T>) => {
                    resolve(response.data)
                })
                .catch((error: AxiosError) => {
                    reject(unwrapError(error))
                })
        })
    },
    cancelAll<T>(includeInProgress = false): Promise<T> {
        return new Promise((resolve, reject) => {
            http.post(`${resource}/cancel-all`.addParams({ includeInProgress }), null, {
                timeout: DEFAULT_ACTION_TIMEOUT_MS
            })
                .then((response: AxiosResponse<T>) => {
                    resolve(response.data)
                })
                .catch((error: AxiosError) => {
                    reject(unwrapError(error))
                })
        })
    },

    logs<T extends ITranslationRequestLog[]>(
        translationRequestId: number,
        options?: RequestCallOptions
    ): Promise<T> {
        return new Promise((resolve, reject) => {
            http.get(`${resource}/logs/${translationRequestId}`, buildReadConfig(options))
                .then((response: AxiosResponse<T>) => {
                    resolve(response.data)
                })
                .catch((error: AxiosError) => {
                    reject(unwrapError(error))
                })
        })
    }
})

export const translationRequestService = (axios: AxiosStatic): ITranslationRequestService => {
    return service(axios)
}
