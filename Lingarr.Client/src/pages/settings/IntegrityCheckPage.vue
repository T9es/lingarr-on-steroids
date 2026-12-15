<template>
    <div class="flex flex-col gap-4 p-4">
        <LibraryCheck />
        <AutomaticCheck />
        <RepairFiles />
    </div>
</template>

<script setup lang="ts">
import LibraryCheck from '@/components/features/integrity/LibraryCheck.vue'
import AutomaticCheck from '@/components/features/integrity/AutomaticCheck.vue'
import RepairFiles from '@/components/features/integrity/RepairFiles.vue'
</script>
