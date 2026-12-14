import type { IInstance } from '@/ts/setting'

export type ArrType = 'radarr' | 'sonarr'

export interface InstanceWrapper {
    type: ArrType
    instance: IInstance
}

const BRAND_COLORS: Record<ArrType, string> = {
    radarr: '#ffc230',
    sonarr: '#00ccff'
}

/** A card surface lightly tinted with the service's colour, on top of the current theme. */
export const instanceTint = (type: ArrType) => ({
    backgroundColor: `color-mix(in oklab, var(--secondary) 89%, ${BRAND_COLORS[type]})`,
    borderColor: `color-mix(in oklab, var(--secondary) 55%, ${BRAND_COLORS[type]})`
})
