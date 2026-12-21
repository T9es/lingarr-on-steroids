<template>
    <select
        class="border-field bg-primary text-primary-content focus:ring-accent block rounded-md border px-2 py-1 text-sm focus:ring-2"
        :value="modelValue.sortBy"
        @change="sortBy">
        <option
            v-for="(option, index) in options"
            :key="`${option.value}-${index}`"
            :value="option.value">
            {{ option.label }}
        </option>
    </select>
    <button class="flex items-center justify-end space-x-2 md:justify-center" @click="orderBy">
        <div class="md:hidden">{{ translate('common.orderBy') }}</div>
        <CaretUpIcon v-if="modelValue.isAscending" class="h-6 w-6" />
        <CaretDownIcon v-else class="h-6 w-6" />
    </button>
</template>

<script lang="ts" setup>
import { IOptions, IFilter } from '@/ts'
import { useI18n } from '@/plugins/i18n'
import CaretUpIcon from '@/components/icons/CaretUpIcon.vue'
import CaretDownIcon from '@/components/icons/CaretDownIcon.vue'

const { translate } = useI18n()
const emit = defineEmits(['update:modelValue'])
const { modelValue, options } = defineProps<{
    modelValue: IFilter
    options: IOptions[]
}>()

const orderBy = () => {
    emit('update:modelValue', {
        ...modelValue,
        isAscending: !modelValue.isAscending
    })
}

const sortBy = (event: Event) => {
    emit('update:modelValue', {
        ...modelValue,
        sortBy: (event.target as HTMLSelectElement).value
    })
}
</script>
