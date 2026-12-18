import { createRouter, createWebHistory, RouteRecordRaw } from 'vue-router'

const routes: RouteRecordRaw[] = [
    {
        path: '/',
        component: () => import('@/pages/DashboardPage.vue'),
        name: 'dashboard'
    },
    {
        path: '/shows',
        component: () => import('@/pages/ShowPage.vue'),
        name: 'shows'
    },
    {
        path: '/movies',
        component: () => import('@/pages/MoviePage.vue'),
        name: 'movies'
    },
    {
        name: 'translations',
        path: '/translations',
        component: () => import('@/pages/TranslationPage.vue')
    },
    {
        name: 'upload',
        path: '/upload',
        component: () => import('@/pages/UploadPage.vue')
    },
    {
        path: '/translation-test',
        // The test tool is a panel on the Services page. What to try stays in the query.
        redirect: (to) => ({ name: 'services-settings', query: { ...to.query, try: '1' } })
    },
    {
        path: '/settings',
        component: () => import('@/pages/SettingPage.vue'),
        name: 'settings',
        children: [
            {
                name: 'services-settings',
                path: 'services',
                component: () => import('@/pages/settings/ServicesPage.vue')
            },
            {
                name: 'integration-settings',
                path: 'integration',
                component: () => import('@/pages/settings/IntegrationPage.vue')
            },
            {
                name: 'subtitle-settings',
                path: 'subtitle',
                component: () => import('@/pages/settings/SubtitlePage.vue')
            },
            {
                name: 'integrity-settings',
                path: 'integrity',
                component: () => import('@/pages/settings/IntegrityCheckPage.vue')
            },
            {
                // path mapping is a section on Integrations; keeps old bookmarks working
                path: 'mapping',
                redirect: { name: 'integration-settings', hash: '#path-mapping' }
            },
            {
                // folders are managed on Integrations; keeps old bookmarks working
                path: 'custom-sources',
                redirect: { name: 'integration-settings' }
            },
            {
                // the upload settings live on the Upload page now
                path: 'upload-workspace',
                redirect: { name: 'upload' }
            },
            {
                name: 'tasks-settings',
                path: 'tasks',
                component: () => import('@/pages/settings/TasksPage.vue')
            },
            {
                name: 'logs-settings',
                path: 'logs',
                component: () => import('@/pages/settings/LogsPage.vue')
            }
        ]
    },
    {
        path: '/help',
        component: () => import('@/pages/HelpPage.vue'),
        name: 'help'
    },
    // Help was two tabs; old links still lead there.
    {
        path: '/help/:section(onboarding|about)',
        // A path, so that the section is not passed on to a route that has no such parameter.
        redirect: '/help'
    }
] as RouteRecordRaw[]

const router = createRouter({
    history: createWebHistory(),
    routes
})

export default router
