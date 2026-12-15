<template>
    <div
        class="bg-secondary text-secondary-content @container relative aspect-[2/3] overflow-hidden">
        <img
            v-if="image && !failed"
            :src="image.src"
            :srcset="image.srcset"
            :sizes="sizes"
            alt=""
            loading="lazy"
            decoding="async"
            class="size-full object-cover"
            @error="failed = true" />
        <!-- No poster, or it could not be loaded: the title's first letter keeps the tile's shape. -->
        <span
            v-else
            aria-hidden="true"
            class="flex size-full items-center justify-center text-[40cqw] font-semibold">
            {{ initial }}
        </span>
    </div>
</template>

<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import type { IImage } from '@/ts'
import { posterImage, type PosterKind } from '@/utils/library'

const props = withDefaults(
    defineProps<{
        kind: PosterKind
        images?: IImage[]
        title: string
        instanceId?: string | null
        /** How wide the poster is drawn, so the browser fetches no more pixels than it shows. */
        sizes?: string
    }>(),
    {
        images: () => [],
        instanceId: null,
        sizes: '160px'
    }
)

const image = computed(() => posterImage(props.kind, props.images, props.instanceId))
const initial = computed(() => props.title.trim().charAt(0).toUpperCase())

const failed = ref(false)
watch(image, () => (failed.value = false))
</script>
