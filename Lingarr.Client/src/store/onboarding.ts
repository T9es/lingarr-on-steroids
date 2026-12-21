import { acceptHMRUpdate, defineStore } from 'pinia'
import { computed, ref } from 'vue'
import { useSettingStore } from '@/store/setting'
import services from '@/services'
import { type ILanguage, type IProviderTest, SETTINGS } from '@/ts'
import config from '@/config/onboarding-config.json'
import { apiErrorMessage } from '@/utils/apiError'
import type { ArrType, InstanceWrapper } from '@/utils/instanceBrand'
import {
    ARR_TYPES,
    duplicateUrls,
    INSTANCE_SETTINGS,
    isCompleteInstance,
    newInstance,
    savedInstances,
    storedInstances
} from '@/utils/instances'

export const useOnboardingStore = defineStore('onboarding', () => {
    const isActive = ref(false)
    const currentStep = ref(0)
    const firstRun = ref(false)
    const autoModeOffered = ref(false)
    const instances = ref<InstanceWrapper[]>([])
    const providerTest = ref<IProviderTest | null>(null)
    const busy = ref(false)
    // A failed request: the server's own words, or nothing beyond the fact that it failed.
    const error = ref<string | null>(null)

    const steps = computed(() => config.steps)
    const currentStepData = computed(() => steps.value[currentStep.value])

    /** Why the current step cannot be left yet, as a translation key. */
    const blocker = computed(() => {
        const settingStore = useSettingStore()
        if (currentStepData.value.id === 'media') {
            const half = instances.value.some(
                ({ instance }) =>
                    !isCompleteInstance(instance) && !!(instance.url || instance.apiKey)
            )
            if (half) return 'onboarding.media.incomplete'
            if (duplicateUrls(instances.value).length) return 'onboarding.media.duplicate'
        }
        if (currentStepData.value.id === 'languages') {
            const chosen = (
                key: typeof SETTINGS.SOURCE_LANGUAGES | typeof SETTINGS.TARGET_LANGUAGES
            ) => ((settingStore.getSetting(key) as ILanguage[]) ?? []).length > 0
            const manual = settingStore.getSetting(SETTINGS.SOURCE_LANGUAGE_MODE) !== 'auto'
            if (manual && !chosen(SETTINGS.SOURCE_LANGUAGES))
                return 'onboarding.language.needSource'
            if (!chosen(SETTINGS.TARGET_LANGUAGES)) return 'onboarding.language.needTarget'
        }
        return ''
    })

    function start(): void {
        const settingStore = useSettingStore()
        firstRun.value = settingStore.getSetting(SETTINGS.ONBOARDING_COMPLETED) !== 'true'
        autoModeOffered.value = false
        // Read afresh every time: they may have changed in Settings since the last run.
        instances.value = ARR_TYPES.flatMap((type) =>
            savedInstances(settingStore.getSetting, type).map((instance) => ({ type, instance }))
        )
        providerTest.value = null
        error.value = null
        currentStep.value = 0
        isActive.value = true
    }

    function addInstance(type: ArrType): void {
        const existing = instances.value.filter((item) => item.type === type).length
        instances.value.push({ type, instance: newInstance(type, existing) })
    }

    /** Saves changed instance lists and reads the libraries behind them. */
    async function saveInstances(): Promise<void> {
        const settingStore = useSettingStore()
        for (const type of ARR_TYPES) {
            const list = instances.value
                .filter((item) => item.type === type && isCompleteInstance(item.instance))
                .map(({ instance }) => ({
                    ...instance,
                    name: instance.name || INSTANCE_SETTINGS[type].name
                }))
            const stored = storedInstances(settingStore.getSetting, type)
            const removedAll =
                list.length === 0 && savedInstances(settingStore.getSetting, type).length > 0
            if (!removedAll && JSON.stringify(list) === JSON.stringify(stored)) continue

            await settingStore.saveInstances(type, list)
            if (list.length > 0) await sync(type)
        }
    }

    async function sync(type: ArrType): Promise<void> {
        if (type === 'radarr') await services.schedule.indexMovies()
        else await services.schedule.indexShows()
    }

    /** Runs an action, keeping the wizard open and showing what went wrong if it fails. */
    async function attempt(action: () => Promise<void>): Promise<boolean> {
        busy.value = true
        error.value = null
        try {
            await action()
            return true
        } catch (failure) {
            error.value = apiErrorMessage(failure, '')
            return false
        } finally {
            busy.value = false
        }
    }

    async function next(): Promise<boolean> {
        if (blocker.value || busy.value || currentStep.value >= steps.value.length - 1) {
            return false
        }
        const left = await attempt(async () => {
            if (currentStepData.value.id === 'media') await saveInstances()
        })
        if (left) currentStep.value++
        return left
    }

    function previous(): void {
        error.value = null
        if (currentStep.value > 0) currentStep.value--
    }

    /** Going forward passes every step in between, so none of their checks is skipped. */
    async function goToStep(index: number): Promise<void> {
        if (index < currentStep.value) {
            error.value = null
            currentStep.value = index
            return
        }
        while (currentStep.value < index) {
            if (!(await next())) return
        }
    }

    async function close(
        key: typeof SETTINGS.ONBOARDING_COMPLETED | typeof SETTINGS.ONBOARDING_SKIPPED
    ) {
        const settingStore = useSettingStore()
        await settingStore.saveSetting(key, 'true')
        settingStore.storeSetting(key, 'true')
        isActive.value = false
    }

    const skip = () => attempt(() => close(SETTINGS.ONBOARDING_SKIPPED))

    /** Ends the wizard, starting the first translation run if automation is on. */
    const finish = () =>
        attempt(async () => {
            const automation = useSettingStore().getSetting(SETTINGS.AUTOMATION_ENABLED) === 'true'
            if (automation) await services.schedule.runAutomation()
            await close(SETTINGS.ONBOARDING_COMPLETED)
        })

    return {
        isActive,
        currentStep,
        firstRun,
        autoModeOffered,
        instances,
        providerTest,
        busy,
        error,
        steps,
        currentStepData,
        blocker,
        start,
        addInstance,
        sync,
        next,
        previous,
        goToStep,
        skip,
        finish
    }
})

if (import.meta.hot) {
    import.meta.hot.accept(acceptHMRUpdate(useOnboardingStore, import.meta.hot))
}
