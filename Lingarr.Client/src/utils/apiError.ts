import axios from 'axios'

interface ProblemBody {
    message?: string
    title?: string
    detail?: string
    errors?: Record<string, string[]>
}

/**
 * The most useful text of a failed request. Services reject with either the response or the
 * Axios error.
 */
export const apiErrorMessage = (error: unknown, fallback: string): string => {
    const data = axios.isAxiosError(error)
        ? error.response?.data
        : (error as { data?: unknown } | undefined)?.data
    if (typeof data === 'string' && data.trim()) {
        return data
    }

    const body = data as ProblemBody | undefined
    const fieldError = Object.values(body?.errors ?? {})[0]?.[0]
    return fieldError ?? body?.detail ?? body?.message ?? body?.title ?? fallback
}
