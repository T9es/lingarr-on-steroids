import { acceptHMRUpdate, defineStore } from 'pinia'
import { IUseInstanceStore, ITheme, THEMES, IMovie, IShow, IVersion } from '@/ts'
import { useLocalStorage } from '@/composables/useLocalStorage'
import services from '@/services'

const localStorage = useLocalStorage()

export const useInstanceStore = defineStore('instance', {
    state: (): IUseInstanceStore => ({
        version: {
            newVersion: false,
            isDevBuild: false,
            currentVersion: '',
            latestVersion: ''
        },
        isOpen: localStorage.getItem('isOpen') === 'true',
        theme: THEMES.LINGARR,
        poster: ''
    }),
    getters: {
        getVersion: (state: IUseInstanceStore): IVersion => state.version,
        getTheme: (state: IUseInstanceStore): ITheme => state.theme,
        getIsOpen: (state: IUseInstanceStore): boolean => state.isOpen,
        getPoster: (state: IUseInstanceStore): string => state.poster
    },
    actions: {
        setIsOpen(isOpen: boolean): void {
            localStorage.setItem('isOpen', String(isOpen))
            this.isOpen = isOpen
        },
        setPoster({ content, type }: { content: IMovie | IShow; type: string }): void {
            if (!content || !Array.isArray(content.images)) {
                this.poster = ''
                return
            }
            const posterImage = content.images.find((image) => image.type === 'poster')
            if (!posterImage) {
                this.poster = ''
                return
            }
            // A title from a second Radarr/Sonarr has its poster there, not on the default one.
            const instance = content.sourceInstanceId
            const fromInstance =
                instance && instance !== 'default'
                    ? `?instance=${encodeURIComponent(instance)}`
                    : ''
            this.poster = `${type}${posterImage.path}${fromInstance}`
        },
        async applyVersionOnLoad(): Promise<void> {
            let version = localStorage.getItem<IVersion>('version')
            version = (await services.version.getVersion<IVersion>()) ?? version
            this.setVersion(version)
        },
        setVersion(version: IVersion): void {
            localStorage.setItem('version', version)
            this.version = version
        },
        setTheme(theme: ITheme): void {
            localStorage.setItem('theme', theme)
            this.theme = theme
            document.documentElement.className = theme
        },
        storeTheme(theme: ITheme): void {
            services.setting.setSetting('theme', theme)
            this.setTheme(theme)
        }
    }
})

if (import.meta.hot) {
    import.meta.hot.accept(acceptHMRUpdate(useInstanceStore, import.meta.hot))
}
