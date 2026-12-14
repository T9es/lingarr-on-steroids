<template>
    <article class="w-full rounded-lg border p-4 sm:w-[340px]" :style="instanceTint(type)">
        <header class="mb-3 flex items-start gap-3">
            <component :is="typeIcon" class="mt-1 h-5 w-5 shrink-0" />
            <div class="min-w-0 flex-1">
                <h3 v-if="summary" class="text-primary-content truncate font-semibold">
                    {{ localInstance.name || typeName }}
                </h3>
                <input
                    v-else
                    v-model="localInstance.name"
                    type="text"
                    :aria-label="translate('onboarding.instanceCard.name')"
                    :placeholder="translate(`onboarding.instanceCard.${type}Placeholder`)"
                    class="text-primary-content bg-primary border-field focus:ring-accent w-full rounded-md border px-2 py-1 text-sm outline-hidden focus:ring-2" />
                <p class="text-secondary-content/70 text-xs">
                    {{ typeName }} ·
                    {{
                        type === 'radarr'
                            ? translate('onboarding.instanceCard.movies')
                            : translate('onboarding.instanceCard.shows')
                    }}
                </p>
            </div>
            <button
                type="button"
                class="text-secondary-content/70 hover:text-primary-content cursor-pointer"
                :aria-label="translate('onboarding.instanceCard.remove')"
                :title="translate('onboarding.instanceCard.remove')"
                @click="$emit('remove')">
                <TimesIcon class="h-5 w-5" />
            </button>
        </header>

        <p class="text-primary-content mb-2 flex items-center gap-2 text-sm" role="status">
            <span class="h-2 w-2 shrink-0 rounded-full" :class="status.dot"></span>
            <span class="min-w-0 break-words">{{ status.text }}</span>
        </p>

        <template v-if="summary">
            <p
                class="bg-primary/70 text-primary-content truncate rounded-md px-3 py-2 font-mono text-xs"
                :title="localInstance.url">
                {{ localInstance.url }}
            </p>
            <p class="text-secondary-content/70 mt-2 text-xs">{{ lastSyncText }}</p>

            <p v-if="webhookUrl" class="text-secondary-content mt-3 mb-1 text-xs">
                {{ translate('onboarding.instanceCard.webhookUrl') }}
            </p>
            <div
                v-if="webhookUrl"
                class="bg-primary/70 flex items-center gap-2 rounded-md py-1 pr-1 pl-3">
                <code
                    class="text-primary-content min-w-0 flex-1 truncate text-xs"
                    :title="webhookUrl">
                    {{ webhookUrl }}
                </code>
                <button type="button" :class="buttonClass" @click="copyWebhook">
                    {{
                        copied
                            ? translate('onboarding.instanceCard.copied')
                            : translate('onboarding.instanceCard.copy')
                    }}
                </button>
            </div>
        </template>

        <template v-else>
            <InputComponent
                v-model="localInstance.url"
                validation-type="url"
                :label="translate('onboarding.instanceCard.url')"
                @update:validation="(val) => (isValid.url = val)" />
            <InputComponent
                v-model="localInstance.apiKey"
                type="password"
                validation-type="string"
                :min-length="32"
                :max-length="32"
                :label="translate('onboarding.instanceCard.apiKey')"
                @update:validation="(val) => (isValid.apiKey = val)" />
        </template>

        <footer class="mt-4 flex flex-wrap gap-2">
            <button
                v-if="summary"
                type="button"
                :class="buttonClass"
                :disabled="syncing"
                @click="$emit('sync')">
                {{
                    syncing
                        ? translate('onboarding.instanceCard.syncing')
                        : translate('onboarding.instanceCard.syncNow')
                }}
            </button>
            <button
                type="button"
                :class="buttonClass"
                :disabled="connectionStatus.testing || !canTest"
                @click="$emit('test-connection')">
                {{ translate('onboarding.instanceCard.testConnection') }}
            </button>
            <button v-if="summary" type="button" :class="buttonClass" @click="$emit('edit')">
                {{ translate('onboarding.instanceCard.edit') }}
            </button>
            <button v-else-if="closable" type="button" :class="buttonClass" @click="$emit('close')">
                {{ translate('onboarding.instanceCard.done') }}
            </button>
        </footer>
    </article>
</template>

<script setup lang="ts">
import { computed, reactive, ref, watch } from 'vue'
import type { IInstance } from '@/ts/setting'
import InputComponent from '@/components/common/InputComponent.vue'
import RadarrIcon from '@/components/icons/RadarrIcon.vue'
import SonarrIcon from '@/components/icons/SonarrIcon.vue'
import TimesIcon from '@/components/icons/TimesIcon.vue'
import { useI18n } from '@/plugins/i18n'
import { copyText } from '@/utils/clipboard'
import { formatRelativeTime } from '@/utils/date'
import { instanceTint, type ArrType } from '@/utils/instanceBrand'

const { translate, locale } = useI18n()

interface ConnectionStatus {
    testing: boolean
    tested: boolean
    connected: boolean
    message: string
    version: string | null
}

interface Props {
    instance: IInstance
    type: ArrType
    connectionStatus: ConnectionStatus
    /** Shows a saved instance as status instead of as a form. */
    summary?: boolean
    /** Offers a way back from the form to the summary. */
    closable?: boolean
    webhookUrl?: string
    /** ISO timestamp of the last time the library was read, empty if never */
    lastSync?: string
    syncing?: boolean
}

const props = withDefaults(defineProps<Props>(), {
    summary: false,
    closable: false,
    webhookUrl: '',
    lastSync: '',
    syncing: false
})

const emit = defineEmits<{
    (e: 'update:instance', value: IInstance): void
    (e: 'remove'): void
    (e: 'test-connection'): void
    (e: 'edit'): void
    (e: 'close'): void
    (e: 'sync'): void
}>()

const buttonClass =
    'border-field text-primary-content hover:bg-primary shrink-0 cursor-pointer rounded-md border px-3 py-1 text-sm transition-colors disabled:cursor-not-allowed disabled:opacity-50'

const isValid = reactive({
    url: false,
    apiKey: false
})

// Create a local copy that syncs with parent
const localInstance = reactive<IInstance>({ ...props.instance })

// Watch for changes and emit update
watch(
    localInstance,
    (newValue) => {
        emit('update:instance', { ...newValue })
    },
    { deep: true }
)

// Watch for external changes to instance prop
watch(
    () => props.instance,
    (newValue) => {
        Object.assign(localInstance, newValue)
    },
    { deep: true }
)

const typeIcon = computed(() => (props.type === 'radarr' ? RadarrIcon : SonarrIcon))
const typeName = computed(() => (props.type === 'radarr' ? 'Radarr' : 'Sonarr'))

// A saved instance is testable as it is; typed values must pass field validation first.
const canTest = computed(() => props.summary || (isValid.url && isValid.apiKey))

const status = computed(() => {
    const { testing, tested, connected, message, version } = props.connectionStatus
    if (testing) {
        return {
            dot: 'bg-secondary-content/50 animate-pulse',
            text: translate('onboarding.instanceCard.testing')
        }
    }
    if (!tested) {
        return {
            dot: 'bg-secondary-content/50',
            text: translate('onboarding.instanceCard.notTested')
        }
    }
    if (!connected) {
        return {
            dot: 'bg-red-500',
            text: message || translate('onboarding.instanceCard.connectionFailed')
        }
    }

    const connectedText = translate('onboarding.instanceCard.connected')
    return { dot: 'bg-green-500', text: version ? `${connectedText} · v${version}` : connectedText }
})

const lastSyncText = computed(() => {
    if (props.syncing) return translate('onboarding.instanceCard.syncing')
    if (!props.lastSync) return translate('onboarding.instanceCard.neverSynced')

    return translate('onboarding.instanceCard.lastSync', {
        time: formatRelativeTime(props.lastSync, locale.value)
    })
})

const copied = ref(false)
const copyWebhook = async () => {
    copied.value = await copyText(props.webhookUrl)
    setTimeout(() => (copied.value = false), 2000)
}
</script>
