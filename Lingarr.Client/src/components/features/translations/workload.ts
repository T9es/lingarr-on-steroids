import { ITranslationRequest, TRANSLATION_WORKLOAD_KIND } from '@/ts'

type TranslateFn = (key: string, params?: Record<string, string | number>) => string

export const workloadLabel = (workloadKind: string | undefined, translate: TranslateFn): string => {
    switch (workloadKind) {
        case TRANSLATION_WORKLOAD_KIND.CUSTOM_SOURCE:
            return translate('translations.workloadCustomSource')
        case TRANSLATION_WORKLOAD_KIND.UPLOAD:
            return translate('translations.workloadUpload')
        default:
            return translate('translations.workloadLibrary')
    }
}

export const nonLibraryWorkloadLabel = (
    workloadKind: string | undefined,
    translate: TranslateFn
): string | null => {
    if (
        workloadKind === TRANSLATION_WORKLOAD_KIND.CUSTOM_SOURCE ||
        workloadKind === TRANSLATION_WORKLOAD_KIND.UPLOAD
    ) {
        return workloadLabel(workloadKind, translate)
    }
    return null
}

const normalizeWorkloadSourceValue = (value?: string): string | null => {
    if (!value) {
        return null
    }

    const trimmed = value.trim()
    if (!trimmed) {
        return null
    }

    const prefixedValue = /^(upload|custom):(.+)$/i.exec(trimmed)
    if (!prefixedValue) {
        return trimmed
    }

    const strippedValue = prefixedValue[2]?.trim()
    return strippedValue || null
}

export const workloadSourceLabel = (
    item: ITranslationRequest,
    translate: TranslateFn
): string | null => {
    const sourceValue =
        normalizeWorkloadSourceValue(item.workloadSourceLabel) ||
        normalizeWorkloadSourceValue(item.workloadItemKey)

    if (!sourceValue) {
        return null
    }

    const isUploadSource =
        item.workloadKind === TRANSLATION_WORKLOAD_KIND.UPLOAD ||
        /^upload:/i.test(item.workloadItemKey || '')
    const isCustomSource =
        item.workloadKind === TRANSLATION_WORKLOAD_KIND.CUSTOM_SOURCE ||
        /^custom:/i.test(item.workloadItemKey || '')

    if (isUploadSource) {
        return translate('translations.batchLabel', { value: sourceValue })
    }

    if (isCustomSource) {
        return translate('translations.sourceLabel', { value: sourceValue })
    }

    return null
}

export const formatTimestamp = (value?: string | null): string | null => {
    if (!value) {
        return null
    }
    const parsed = new Date(value)
    if (Number.isNaN(parsed.getTime())) {
        return null
    }
    return parsed.toLocaleString()
}
