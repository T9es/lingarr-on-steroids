const UNITS = ['B', 'KB', 'MB', 'GB', 'TB']

export const formatBytes = (value: number): string => {
    if (!Number.isFinite(value) || value <= 0) {
        return '0 B'
    }

    const index = Math.min(Math.floor(Math.log(value) / Math.log(1024)), UNITS.length - 1)
    const size = value / 1024 ** index
    return `${size.toFixed(size >= 100 || index === 0 ? 0 : 1)} ${UNITS[index]}`
}
