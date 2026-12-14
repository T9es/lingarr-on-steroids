/**
 * Formats a date string into a more readable format.
 * @example
 * formatDate("2025-01-01") // "1 Jan 2025"
 */
export const formatDate = (dateString: string | Date) => {
    const options: Intl.DateTimeFormatOptions = {
        year: 'numeric',
        month: 'short',
        day: 'numeric'
    }

    const locale = navigator.language || 'en-US'
    return new Date(dateString).toLocaleDateString(locale, options)
}

/**
 * Formats a date string into a more readable format.
 * @example
 * formatDate("2025-01-01") // "1 Jan 2025"
 */
export const formatDateTime = (dateString: string | Date) => {
    const options: Intl.DateTimeFormatOptions = {
        year: 'numeric',
        month: 'short',
        day: 'numeric',
        hour: 'numeric',
        minute: 'numeric'
    }

    const locale = navigator.language || 'en-US'
    return new Date(dateString).toLocaleDateString(locale, options)
}

/**
 * Describes a past or future moment relative to now, e.g. "2 hours ago".
 */
export const formatRelativeTime = (dateString: string | Date, locale?: string) => {
    const seconds = (new Date(dateString).getTime() - Date.now()) / 1000
    const formatter = new Intl.RelativeTimeFormat(locale || navigator.language, { numeric: 'auto' })
    const units: [Intl.RelativeTimeFormatUnit, number][] = [
        ['day', 86400],
        ['hour', 3600],
        ['minute', 60]
    ]
    const [unit, size] = units.find(([, size]) => Math.abs(seconds) >= size) ?? ['second', 1]
    return formatter.format(Math.round(seconds / size), unit)
}
