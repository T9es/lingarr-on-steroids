import { AxiosError, AxiosResponse, AxiosStatic } from 'axios'
import { ILanguage, ISubtitle, ITranslateService, MediaType } from '@/ts'

const service = (http: AxiosStatic, resource = '/api/translate'): ITranslateService => ({
    translateSubtitle<T>(
        mediaId: number,
        subtitle: ISubtitle,
        source: string,
        target: ILanguage,
        mediaType: MediaType
    ): Promise<T> {
        return new Promise((resolve, reject) => {
            http.post(`${resource}/file`, {
                mediaId: mediaId,
                subtitlePath: subtitle.path,
                subtitleFormat: subtitle.format,
                sourceLanguage: source,
                targetLanguage: target.code,
                mediaType: mediaType
            })

                .then((response: AxiosResponse<T>) => {
                    resolve(response.data)
                })
                .catch((error: AxiosError) => {
                    reject(error.response)
                })
        })
    },
    translateMedia<T>(mediaId: number, mediaType: MediaType, forceRecreate = false): Promise<T> {
        return new Promise((resolve, reject) => {
            http.post(`${resource}/media`, {
                mediaId: mediaId,
                mediaType: mediaType,
                forceRecreate: forceRecreate
            })
                .then((response: AxiosResponse<T>) => {
                    resolve(response.data)
                })
                .catch((error: AxiosError) => {
                    reject(error.response)
                })
        })
    },
    recreateAllMedia<T>(): Promise<T> {
        return new Promise((resolve, reject) => {
            http.post(`${resource}/recreate-all`)
                .then((response: AxiosResponse<T>) => {
                    resolve(response.data)
                })
                .catch((error: AxiosError) => {
                    reject(error.response)
                })
        })
    },
    reconcileOutputs<T>(): Promise<T> {
        return new Promise((resolve, reject) => {
            http.post(`${resource}/reconcile-outputs`)
                .then((response: AxiosResponse<T>) => {
                    resolve(response.data)
                })
                .catch((error: AxiosError) => {
                    reject(error.response)
                })
        })
    },
    getLanguages<T>(): Promise<T> {
        return new Promise((resolve, reject) => {
            http.get(`${resource}/languages`)
                .then((response: AxiosResponse<T>) => {
                    resolve(response.data)
                })
                .catch((error: AxiosError) => {
                    reject(error.response)
                })
        })
    },
    async translateLine(subtitleLine: string, sourceLanguage: string, targetLanguage: string) {
        const request = { subtitleLine, sourceLanguage, targetLanguage }
        return (await http.post(`${resource}/line`, request)).data
    },
    getModels<T>(): Promise<T> {
        return new Promise((resolve, reject) => {
            http.get(`${resource}/models`)
                .then((response: AxiosResponse<T>) => {
                    resolve(response.data)
                })
                .catch((error: AxiosError) => {
                    reject(error.response)
                })
        })
    }
})

export const translateService = (axios: AxiosStatic): ITranslateService => {
    return service(axios)
}
