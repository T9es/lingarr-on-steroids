<template>
    <div ref="containerRef" class="relative w-full sm:w-[340px]">
        <button
            type="button"
            class="border-field hover:bg-secondary/50 flex min-h-[228px] w-full cursor-pointer flex-col items-center justify-center rounded-lg border-2 border-dashed px-6 text-center transition-colors"
            :style="tileStyle"
            @click="handleClick">
            <component :is="displayIcon" class="text-primary-content mb-3 h-9 w-9" />
            <span class="text-primary-content text-base font-semibold">
                {{ translate('onboarding.addInstance.addNew') }}
            </span>
            <span v-if="type" class="text-secondary-content mt-2 text-sm">
                {{
                    type === 'radarr'
                        ? translate('onboarding.addInstance.addRadarr')
                        : translate('onboarding.addInstance.addSonarr')
                }}
            </span>
        </button>

        <!-- Dropdown Menu -->
        <Transition
            enter-active-class="transition ease-out duration-100"
            enter-from-class="transform opacity-0 scale-95"
            enter-to-class="transform opacity-100 scale-100"
            leave-active-class="transition ease-in duration-75"
            leave-from-class="transform opacity-100 scale-100"
            leave-to-class="transform opacity-0 scale-95">
            <div
                v-if="isOpen && !type"
                class="border-field bg-primary absolute top-full right-0 left-0 z-10 mt-2 overflow-hidden rounded-md border shadow-lg">
                <button
                    v-if="canAddArr"
                    type="button"
                    class="hover:bg-accent/10 flex w-full cursor-pointer items-center gap-3 px-4 py-3 text-left transition-colors"
                    @click.stop="selectType('radarr')">
                    <RadarrIcon class="h-5 w-5" />
                    <span class="text-primary-content">
                        {{ translate('onboarding.addInstance.addRadarr') }}
                    </span>
                </button>
                <button
                    v-if="canAddArr"
                    type="button"
                    class="hover:bg-accent/10 border-field flex w-full cursor-pointer items-center gap-3 border-t px-4 py-3 text-left transition-colors"
                    @click.stop="selectType('sonarr')">
                    <SonarrIcon class="h-5 w-5" />
                    <span class="text-primary-content">
                        {{ translate('onboarding.addInstance.addSonarr') }}
                    </span>
                </button>
                <button
                    v-if="withFolder"
                    type="button"
                    class="hover:bg-accent/10 border-field flex w-full cursor-pointer items-center gap-3 border-t px-4 py-3 text-left transition-colors"
                    @click.stop="$emit('add-folder'); isOpen = false">
                    <FoldersIcon class="h-5 w-5" />
                    <span class="text-primary-content">
                        {{ translate('folders.addFolder') }}
                    </span>
                </button>
            </div>
        </Transition>
    </div>
</template>

<script setup lang="ts">
import { computed, ref, onMounted, onUnmounted } from 'vue'
import PlusIcon from '@/components/icons/PlusIcon.vue'
import FoldersIcon from '@/components/icons/FoldersIcon.vue'
import RadarrIcon from '@/components/icons/RadarrIcon.vue'
import SonarrIcon from '@/components/icons/SonarrIcon.vue'
import { useI18n } from '@/plugins/i18n'
import { instanceTint } from '@/utils/instanceBrand'

const { translate } = useI18n()

const props = withDefaults(
    defineProps<{
        type?: 'radarr' | 'sonarr'
        canAddArr?: boolean
        /** Offers a folder of videos next to Radarr and Sonarr. */
        withFolder?: boolean
    }>(),
    { type: undefined, canAddArr: true, withFolder: false }
)

const emit = defineEmits<{
    (e: 'add', type: 'radarr' | 'sonarr'): void
    (e: 'add-folder'): void
}>()

const isOpen = ref(false)
const containerRef = ref<HTMLElement | null>(null)

const displayIcon = computed(() => {
    if (props.type === 'radarr') {
        return RadarrIcon
    }

    if (props.type === 'sonarr') {
        return SonarrIcon
    }

    return PlusIcon
})

const tileStyle = computed(() => (props.type ? instanceTint(props.type) : undefined))

const toggleMenu = () => {
    isOpen.value = !isOpen.value
}

const handleClick = () => {
    if (props.type) {
        selectType(props.type)
        return
    }

    toggleMenu()
}

const selectType = (type: 'radarr' | 'sonarr') => {
    emit('add', type)
    isOpen.value = false
}

const handleClickOutside = (event: MouseEvent) => {
    if (containerRef.value && !containerRef.value.contains(event.target as Node)) {
        isOpen.value = false
    }
}

onMounted(() => {
    document.addEventListener('click', handleClickOutside)
})

onUnmounted(() => {
    document.removeEventListener('click', handleClickOutside)
})
</script>
