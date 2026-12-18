<template>
    <PageLayout>
        <div class="flex flex-col gap-4 p-4">
            <CardComponent :title="translate('help.problems.title')">
                <template #content>
                    <div>
                        <details
                            v-for="problem in PROBLEMS"
                            :key="problem.key"
                            class="border-secondary/40 border-b py-3 first:pt-0">
                            <summary
                                class="text-primary-content cursor-pointer text-sm font-semibold">
                                {{ translate(`help.problems.${problem.key}.question`) }}
                            </summary>
                            <p class="text-secondary-content mt-2 max-w-prose text-sm">
                                {{ translate(`help.problems.${problem.key}.answer`) }}
                            </p>
                            <router-link
                                :to="{ name: problem.route, hash: problem.hash }"
                                class="text-accent mt-1 inline-block text-sm underline">
                                {{ translate(problem.link) }}
                            </router-link>
                        </details>
                    </div>
                    <SettingRow :label="translate('help.setup.label')" :hint="setupState">
                        <button type="button" :class="buttonClass" @click="onboardingStore.start()">
                            {{ translate('help.setup.run') }}
                        </button>
                    </SettingRow>
                </template>
            </CardComponent>

            <CardComponent :title="translate('help.pages.title')">
                <template #content>
                    <dl
                        class="grid grid-cols-1 gap-x-6 text-sm sm:grid-cols-[max-content_minmax(0,1fr)] sm:gap-y-2">
                        <template v-for="page in PAGES" :key="page.key">
                            <dt>
                                <router-link
                                    :to="{ name: page.route }"
                                    class="text-accent underline">
                                    {{ translate(page.link) }}
                                </router-link>
                            </dt>
                            <dd class="text-secondary-content mb-3 sm:mb-0">
                                {{ translate(`help.pages.${page.key}`) }}
                            </dd>
                        </template>
                    </dl>
                </template>
            </CardComponent>

            <CardComponent :title="translate('help.install.title')">
                <template #content>
                    <dl class="grid grid-cols-[max-content_minmax(0,1fr)] gap-x-6 gap-y-2 text-sm">
                        <template v-for="fact in facts" :key="fact.label">
                            <dt class="text-secondary-content">{{ translate(fact.label) }}</dt>
                            <dd class="text-primary-content break-words">{{ fact.value }}</dd>
                        </template>
                    </dl>
                    <p role="status" class="text-sm" :class="update.tone">{{ update.text }}</p>
                    <div class="flex flex-wrap items-center gap-x-5 gap-y-2 text-sm">
                        <button
                            type="button"
                            :class="buttonClass"
                            :disabled="checking"
                            @click="checkForUpdates">
                            {{ translate(checking ? 'common.loading' : 'help.install.check') }}
                        </button>
                        <a
                            :href="`${REPOSITORY}#readme`"
                            target="_blank"
                            rel="noopener noreferrer"
                            class="text-accent underline">
                            {{ translate('help.install.documentation') }}
                        </a>
                        <a
                            :href="REPOSITORY"
                            target="_blank"
                            rel="noopener noreferrer"
                            class="text-accent underline">
                            GitHub
                        </a>
                    </div>
                </template>
            </CardComponent>
        </div>
    </PageLayout>
</template>

<script setup lang="ts">
import { computed, ref } from 'vue'
import { useI18n } from '@/plugins/i18n'
import { useInstanceStore } from '@/store/instance'
import { useOnboardingStore } from '@/store/onboarding'
import { useSettingStore } from '@/store/setting'
import { SETTINGS } from '@/ts'
import PageLayout from '@/components/layout/PageLayout.vue'
import CardComponent from '@/components/common/CardComponent.vue'
import SettingRow from '@/components/common/SettingRow.vue'

const REPOSITORY = 'https://github.com/T9es/lingarr-on-steroids'

const PAGES = [
    { key: 'dashboard', route: 'dashboard', link: 'navigation.dashboard' },
    { key: 'movies', route: 'movies', link: 'navigation.movies' },
    { key: 'shows', route: 'shows', link: 'navigation.tvShows' },
    { key: 'translations', route: 'translations', link: 'navigation.translations' },
    { key: 'upload', route: 'upload', link: 'navigation.upload' },
    { key: 'integrations', route: 'integration-settings', link: 'navigation.integrations' },
    { key: 'services', route: 'services-settings', link: 'navigation.services' },
    { key: 'subtitle', route: 'subtitle-settings', link: 'navigation.subtitle' },
    { key: 'integrity', route: 'integrity-settings', link: 'navigation.integrity' },
    { key: 'tasks', route: 'tasks-settings', link: 'navigation.tasks' },
    { key: 'logs', route: 'logs-settings', link: 'navigation.logs' }
]

const PROBLEMS = [
    { key: 'missing', route: 'integration-settings', link: 'navigation.integrations' },
    {
        key: 'folders',
        route: 'integration-settings',
        hash: '#path-mapping',
        link: 'settings.integrations.pathMappingLink'
    },
    { key: 'nothing', route: 'tasks-settings', link: 'navigation.tasks' },
    { key: 'failing', route: 'logs-settings', link: 'navigation.logs' },
    { key: 'wrong', route: 'integrity-settings', link: 'navigation.integrity' }
]

const buttonClass =
    'border-field text-primary-content hover:bg-accent/20 cursor-pointer rounded-md border px-4 py-1.5 text-sm disabled:cursor-not-allowed disabled:opacity-60'

const { translate } = useI18n()
const instanceStore = useInstanceStore()
const onboardingStore = useOnboardingStore()
const settingStore = useSettingStore()
const checking = ref(false)

const setupState = computed(() => {
    if (settingStore.getSetting(SETTINGS.ONBOARDING_COMPLETED) === 'true') {
        return translate('help.setup.completed')
    }
    if (settingStore.getSetting(SETTINGS.ONBOARDING_SKIPPED) === 'true') {
        return translate('help.setup.skipped')
    }
    return translate('help.setup.pending')
})

const version = computed(() => instanceStore.version)

const facts = computed(() => {
    const { currentVersion, displayVersion, latestVersion, commitSha, branchName } = version.value
    const { commitsSinceTag, baseTag } = version.value
    let installed = displayVersion || currentVersion
    if (commitsSinceTag) {
        const tag = baseTag || currentVersion
        installed += ` (${translate('help.install.commitsPast', { count: commitsSinceTag, tag })})`
    }

    return [
        { label: 'help.install.version', value: installed },
        { label: 'help.install.latest', value: latestVersion || currentVersion },
        { label: 'help.install.commit', value: commitSha },
        { label: 'help.install.branch', value: branchName }
    ].filter((fact) => fact.value)
})

const update = computed(() => {
    if (version.value.newVersion) {
        return { text: translate('help.install.available'), tone: 'text-success' }
    }
    const key = version.value.isDevBuild ? 'help.install.ahead' : 'help.install.upToDate'
    return { text: translate(key), tone: 'text-secondary-content' }
})

const checkForUpdates = async () => {
    checking.value = true
    try {
        await instanceStore.applyVersionOnLoad()
    } finally {
        checking.value = false
    }
}
</script>
