<template>
    <div class="flex h-full flex-col">
        <div class="mb-3 flex items-center justify-between gap-2">
            <div class="flex min-w-0 items-center gap-2">
                <h3 class="text-primary-content/70 truncate text-sm font-medium">
                    {{ translate('statistics.activeTranslations') }}
                </h3>
                <span
                    v-if="translations.length > 0"
                    class="text-secondary-content text-xs tabular-nums">
                    {{ translations.length }}
                </span>
                <span
                    class="inline-flex shrink-0 items-center gap-1.5 text-xs"
                    :title="
                        isConnected
                            ? translate('statistics.connected')
                            : translate('statistics.disconnected')
                    ">
                    <span
                        class="size-2 rounded-full"
                        :class="isConnected ? 'bg-success' : 'bg-danger'"
                        aria-hidden="true" />
                    <span class="text-secondary-content hidden sm:inline">
                        {{
                            isConnected
                                ? translate('statistics.connected')
                                : translate('statistics.disconnected')
                        }}
                    </span>
                </span>
            </div>
            <router-link
                to="/translations"
                class="text-secondary-content hover:text-primary-content shrink-0 text-xs transition-colors">
                {{ translate('statistics.viewAll') }}
            </router-link>
        </div>

        <div
            v-if="translations.length === 0"
            class="text-secondary-content flex flex-1 items-center justify-center text-sm">
            {{ translate('statistics.noActiveTranslations') }}
        </div>

        <div v-else class="divide-field min-h-0 flex-1 divide-y overflow-y-auto pr-1">
            <router-link
                v-for="item in translations"
                :key="item.id"
                to="/translations"
                class="hover:bg-primary/50 flex flex-col gap-1.5 rounded px-1.5 py-2 transition-colors first:pt-1 last:pb-1">
                <div class="flex items-center justify-between gap-3">
                    <span class="text-primary-content min-w-0 flex-1 truncate text-sm font-medium">
                        {{ item.title || `Translation #${item.id}` }}
                    </span>
                    <div class="flex shrink-0 items-center gap-2">
                        <span
                            v-if="item.sourceLanguage && item.targetLanguage"
                            class="border-field bg-primary text-secondary-content w-16 shrink-0 rounded border px-1.5 py-0.5 text-center text-[11px] tabular-nums">
                            {{ item.sourceLanguage.toUpperCase() }} →
                            {{ item.targetLanguage.toUpperCase() }}
                        </span>
                        <TranslationRequestStatusBadge
                            :status="asTranslationStatus(item.status)"
                            class="shrink-0" />
                    </div>
                </div>

                <div class="flex items-center gap-2.5">
                    <TranslationProgress
                        :progress="item.progress"
                        :aria-label="`${item.title}: ${Math.round(item.progress)}%`" />
                    <span
                        class="text-secondary-content w-9 shrink-0 text-right text-xs tabular-nums">
                        {{ Math.round(item.progress) }}%
                    </span>
                </div>
            </router-link>
        </div>
    </div>
</template>

<script setup lang="ts">
import { TRANSLATION_STATUS, TranslationStatus } from '@/ts'
import { useI18n } from '@/plugins/i18n'
import type { ActiveTranslation } from '@/composables/useDashboardSignalR'
import TranslationProgress from '@/components/common/TranslationProgress.vue'
import TranslationRequestStatusBadge from '@/components/features/translations/TranslationRequestStatusBadge.vue'

defineProps<{
    isConnected: boolean
    translations: ActiveTranslation[]
}>()

const { translate } = useI18n()

const VALID_STATUSES = new Set<string>(Object.values(TRANSLATION_STATUS))

const asTranslationStatus = (status: string): TranslationStatus =>
    VALID_STATUSES.has(status) ? (status as TranslationStatus) : TRANSLATION_STATUS.INPROGRESS
</script>
