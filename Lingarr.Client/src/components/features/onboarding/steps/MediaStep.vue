<template>
    <div class="space-y-4">
        <div class="flex flex-wrap items-start gap-4">
            <InstanceCard
                v-for="item in onboardingStore.instances"
                :key="`${item.type}-${item.instance.id}`"
                :instance="item.instance"
                :type="item.type"
                :connection-status="statusOf(item.type, item.instance.id)"
                @update:instance="update(item, $event)"
                @remove="remove(item)"
                @test-connection="test(item.type, item.instance)" />
            <template v-if="onboardingStore.instances.length < MAX_INSTANCES">
                <AddInstanceButton type="radarr" @add="onboardingStore.addInstance" />
                <AddInstanceButton type="sonarr" @add="onboardingStore.addInstance" />
            </template>
        </div>
        <p class="text-secondary-content text-sm">{{ translate('onboarding.media.folders') }}</p>
    </div>
</template>

<script setup lang="ts">
import { onMounted } from 'vue'
import { useOnboardingStore } from '@/store/onboarding'
import { useI18n } from '@/plugins/i18n'
import { useInstanceConnections } from '@/composables/useInstanceConnections'
import type { IInstance } from '@/ts/setting'
import type { InstanceWrapper } from '@/utils/instanceBrand'
import { isCompleteInstance } from '@/utils/instances'
import InstanceCard from '@/components/features/onboarding/InstanceCard.vue'
import AddInstanceButton from '@/components/features/onboarding/AddInstanceButton.vue'

const MAX_INSTANCES = 10

const { translate } = useI18n()
const onboardingStore = useOnboardingStore()
const { statusOf, test, forget } = useInstanceConnections()

const update = (item: InstanceWrapper, instance: IInstance) => {
    if (item.instance.url !== instance.url || item.instance.apiKey !== instance.apiKey) {
        forget(item.type, instance.id)
    }
    item.instance = instance
}

const remove = (item: InstanceWrapper) => {
    forget(item.type, item.instance.id)
    onboardingStore.instances = onboardingStore.instances.filter((other) => other !== item)
}

onMounted(() => {
    onboardingStore.instances
        .filter((item) => isCompleteInstance(item.instance))
        .forEach((item) => test(item.type, item.instance))
})
</script>
