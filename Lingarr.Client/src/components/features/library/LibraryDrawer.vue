<template>
    <Teleport to="body">
        <Transition name="drawer">
            <div v-if="isOpen" class="fixed inset-0 z-40 flex justify-end">
                <div
                    class="absolute inset-0 bg-black/50"
                    aria-hidden="true"
                    @click="$emit('close')" />
                <section
                    ref="panel"
                    role="dialog"
                    aria-modal="true"
                    :aria-label="label"
                    tabindex="-1"
                    :class="wide ? 'max-w-2xl' : 'max-w-lg'"
                    class="drawer-panel bg-primary text-primary-content border-field relative flex h-full w-full flex-col overflow-hidden border-l shadow-2xl outline-hidden">
                    <header
                        class="border-field flex items-center justify-between border-b px-4 py-3">
                        <h2 class="min-w-0 truncate text-base font-semibold">
                            <slot name="title" />
                        </h2>
                        <button
                            type="button"
                            class="text-secondary-content hover:text-primary-content focus-visible:ring-accent -mr-1 cursor-pointer rounded p-1 focus-visible:ring-2 focus-visible:outline-hidden"
                            :aria-label="translate('library.detail.close')"
                            @click="$emit('close')">
                            <TimesIcon class="size-5" />
                        </button>
                    </header>
                    <div data-menu-boundary class="flex-1 overflow-y-auto px-4 py-4">
                        <slot />
                    </div>
                </section>
            </div>
        </Transition>
    </Teleport>
</template>

<script setup lang="ts">
import { nextTick, onBeforeUnmount, ref, watch } from 'vue'
import { useI18n } from '@/plugins/i18n'
import TimesIcon from '@/components/icons/TimesIcon.vue'

const props = defineProps<{ isOpen: boolean; label: string; wide?: boolean }>()
const emit = defineEmits<{ (e: 'close'): void }>()

const { translate } = useI18n()
const panel = ref<HTMLElement | null>(null)
let returnFocusTo: HTMLElement | null = null

const closeOnEscape = (event: KeyboardEvent) => {
    if (event.key === 'Escape') emit('close')
}

watch(
    () => props.isOpen,
    async (isOpen) => {
        if (isOpen) {
            returnFocusTo = document.activeElement as HTMLElement | null
            document.addEventListener('keydown', closeOnEscape)
            await nextTick()
            panel.value?.focus()
            return
        }
        document.removeEventListener('keydown', closeOnEscape)
        returnFocusTo?.focus()
    }
)

onBeforeUnmount(() => document.removeEventListener('keydown', closeOnEscape))
</script>

<style scoped>
.drawer-enter-active,
.drawer-leave-active {
    transition: opacity 0.2s ease;
}
.drawer-enter-active .drawer-panel,
.drawer-leave-active .drawer-panel {
    transition: transform 0.25s cubic-bezier(0.22, 1, 0.36, 1);
}
.drawer-enter-from,
.drawer-leave-to {
    opacity: 0;
}
.drawer-enter-from .drawer-panel,
.drawer-leave-to .drawer-panel {
    transform: translateX(2rem);
}
@media (prefers-reduced-motion: reduce) {
    .drawer-enter-active .drawer-panel,
    .drawer-leave-active .drawer-panel {
        transition: none;
    }
}
</style>
