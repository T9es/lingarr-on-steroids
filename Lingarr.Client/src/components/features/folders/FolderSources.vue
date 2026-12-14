<template>
    <FolderSourceCard v-for="source in sources" :key="source.id" :source="source" @changed="load" />
    <FolderSourceCard v-if="isAdding" @changed="finishAdding" @cancel="isAdding = false" />
</template>

<script setup lang="ts">
import { onMounted, ref } from 'vue'
import services from '@/services'
import type { ICustomSource } from '@/ts'
import FolderSourceCard from '@/components/features/folders/FolderSourceCard.vue'

const sources = ref<ICustomSource[]>([])
const isAdding = ref(false)

const load = async () => {
    sources.value = await services.customSources.getSources()
}

const finishAdding = async () => {
    await load()
    isAdding.value = false
}

defineExpose({
    add: () => (isAdding.value = true)
})

onMounted(load)
</script>
