import { AxiosStatic } from 'axios'
import { ITestTranslationService } from '@/ts'

export const testTranslationService = (
    axios: AxiosStatic,
    resource = '/api/test-translation'
): ITestTranslationService => ({
    search: async (query) =>
        (await axios.get(`${resource}/search-hierarchical`, { params: { query } })).data,
    upload: async (file) => {
        const form = new FormData()
        form.append('file', file)
        return (await axios.post(`${resource}/upload`, form)).data
    }
})
