import { AxiosError, AxiosResponse, AxiosStatic } from 'axios'
import { ILibraryCounts, IMediaService, LIBRARY_FILTER, LibraryFilterKey, MediaType } from '@/ts'

const service = (http: AxiosStatic, resource = '/api/media'): IMediaService => ({
    movies<T>(
        pageNumber: number,
        searchQuery: string,
        orderBy: string,
        ascending: boolean,
        group: LibraryFilterKey = LIBRARY_FILTER.ALL,
        pageSize?: number
    ): Promise<T> {
        return new Promise((resolve, reject) => {
            http.get(
                `${resource}/movies`.addParams({
                    pageNumber: pageNumber,
                    searchQuery: searchQuery,
                    orderBy: orderBy,
                    ascending: ascending,
                    filter: group,
                    ...(pageSize ? { pageSize: pageSize } : {})
                })
            )
                .then((response: AxiosResponse<T>) => {
                    resolve(response.data)
                })
                .catch((error: AxiosError) => {
                    reject(error.response)
                })
        })
    },
    async movie<T>(id: number): Promise<T> {
        return (await http.get(`${resource}/movies/${id}`)).data
    },
    async movieCounts(): Promise<ILibraryCounts> {
        return (await http.get(`${resource}/movies/counts`)).data
    },
    show<T>(id: number): Promise<T> {
        return new Promise((resolve, reject) => {
            http.get(`${resource}/shows/${id}`)
                .then((response: AxiosResponse<T>) => {
                    resolve(response.data)
                })
                .catch((error: AxiosError) => {
                    reject(error.response)
                })
        })
    },
    async showCounts(): Promise<ILibraryCounts> {
        return (await http.get(`${resource}/shows/counts`)).data
    },
    shows<T>(
        pageNumber: number,
        searchQuery: string,
        orderBy: string,
        ascending: boolean,
        group: LibraryFilterKey = LIBRARY_FILTER.ALL,
        pageSize?: number
    ): Promise<T> {
        return new Promise((resolve, reject) => {
            http.get(
                `${resource}/shows`.addParams({
                    pageNumber: pageNumber,
                    searchQuery: searchQuery,
                    orderBy: orderBy,
                    ascending: ascending,
                    filter: group,
                    ...(pageSize ? { pageSize: pageSize } : {})
                })
            )
                .then((response: AxiosResponse<T>) => {
                    resolve(response.data)
                })
                .catch((error: AxiosError) => {
                    reject(error.response)
                })
        })
    },
    exclude<T>(mediaType: MediaType, id: number): Promise<T> {
        return new Promise((resolve, reject) => {
            http.post(`${resource}/exclude`, {
                mediaType: mediaType,
                id: id
            })
                .then((response: AxiosResponse<T>) => {
                    resolve(response.data)
                })
                .catch((error: AxiosError) => {
                    reject(error.response)
                })
        })
    },
    threshold<T>(mediaType: MediaType, id: number, hours: string): Promise<T> {
        return new Promise((resolve, reject) => {
            http.post(`${resource}/threshold`, {
                mediaType: mediaType,
                id: id,
                hours: hours === '' ? null : hours
            })
                .then((response: AxiosResponse<T>) => {
                    resolve(response.data)
                })
                .catch((error: AxiosError) => {
                    reject(error.response)
                })
        })
    },
    priority<T>(mediaType: MediaType, id: number): Promise<T> {
        return new Promise((resolve, reject) => {
            http.post(`${resource}/priority`, {
                mediaType: mediaType,
                id: id
            })
                .then((response: AxiosResponse<T>) => {
                    resolve(response.data)
                })
                .catch((error: AxiosError) => {
                    reject(error.response)
                })
        })
    },
    async access() {
        return (await http.get(`${resource}/access`)).data
    },
    integrityCheck<T>(mediaType: MediaType, id: number): Promise<T> {
        return new Promise((resolve, reject) => {
            http.post(`${resource}/integrity-check`, {
                mediaType: mediaType,
                id: id
            })
                .then((response: AxiosResponse<T>) => {
                    resolve(response.data)
                })
                .catch((error: AxiosError) => {
                    reject(error.response)
                })
        })
    }
})

export const mediaService = (axios: AxiosStatic): IMediaService => {
    return service(axios)
}
