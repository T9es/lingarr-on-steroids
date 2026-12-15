import { AxiosStatic } from 'axios'
import { ILibraryCheckService } from '@/ts'

export const libraryCheckService = (
    axios: AxiosStatic,
    resource = '/api/library-check'
): ILibraryCheckService => ({
    get: async () => (await axios.get(resource)).data,
    start: async () => {
        await axios.post(resource)
    },
    ignore: async (ids) => {
        await axios.post(`${resource}/ignore`, { ids })
    },
    restoreIgnored: async () => {
        await axios.delete(`${resource}/ignored`)
    },
    requeue: async (ids) => (await axios.post(`${resource}/requeue`, { ids })).data
})
