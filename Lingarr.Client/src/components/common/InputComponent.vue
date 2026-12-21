<template>
    <div class="relative">
        <label v-if="label" :for="id" class="!text-primary-content mb-1 block text-sm">
            {{ label }}
        </label>
        <div class="mb-1">
            <slot></slot>
        </div>
        <div class="relative">
            <input
                :id="id"
                :aria-label="ariaLabel"
                autocomplete="off"
                :value="modelValue"
                :type="type == 'password' ? (showPassword ? 'text' : 'password') : type"
                :class="inputClasses"
                :placeholder="placeholder"
                @input="handleInput"
                @blur="handleBlur"
                @keydown="$emit('keydown', $event)" />
            <ValidationIcon
                :is-valid="showValidIndicator"
                :is-invalid="isInvalid"
                :size="size"
                :class="{
                    'pr-10': type === 'password',
                    'pr-3': size === 'md',
                    'pr-1': size === 'sm'
                }" />
            <button
                v-if="type === 'password'"
                type="button"
                class="!text-primary-content absolute inset-y-0 right-0 flex cursor-pointer items-center pr-3 hover:brightness-125"
                @click="togglePassword">
                <EyeOnIcon v-if="showPassword" class="h-5 w-5" />
                <EyeOffIcon v-else class="h-5 w-5" />
            </button>
        </div>
        <p v-if="isInvalid" class="mt-1 text-sm text-red-600" v-html="error" />
    </div>
</template>

<script setup lang="ts">
import { computed, ref, onMounted } from 'vue'
import useValidation from '@/composables/useValidation'
import useDebounce from '@/composables/useDebounce'
import ValidationIcon from '@/components/common/ValidationIcon.vue'
import EyeOnIcon from '@/components/icons/EyeOnIcon.vue'
import EyeOffIcon from '@/components/icons/EyeOffIcon.vue'

const props = withDefaults(
    defineProps<{
        id?: string
        ariaLabel?: string
        type?: string
        label?: string
        modelValue: string | number | null
        minLength?: number
        maxLength?: number
        placeholder?: string
        errorMessage?: string
        size?: 'sm' | 'md' | 'lg'
        validationType: 'number' | 'string' | 'url' | 'cron'
    }>(),
    {
        size: 'md'
    }
)

const emit = defineEmits<{
    (e: 'update:modelValue', value: string): void
    (e: 'update:validation', isValid: boolean): void
    (e: 'update:value', value: string): void
    (e: 'blur', event: FocusEvent): void
    (e: 'keydown', event: KeyboardEvent): void
}>()
const { isValid, isInvalid: rawIsInvalid, error, validate } = useValidation(props)
const hasInteracted = ref(false)
const hasBlurred = ref(false)
// Only show red error state after the user has blurred (left the field), not during active typing
const isInvalid = computed(() => hasBlurred.value && rawIsInvalid.value)
const showValidIndicator = computed(() => hasInteracted.value && isValid.value && !isInvalid.value)

// Validate initial value on mount so pre-populated fields are properly validated
onMounted(() => {
    if (props.modelValue !== null && props.modelValue !== undefined && props.modelValue !== '') {
        validate(String(props.modelValue))
        emit('update:validation', isValid.value)
    }
})

const showPassword = ref(false)
const inputClasses = computed(() => [
    '[appearance:textfield] [&::-webkit-outer-spin-button]:appearance-none [&::-webkit-inner-spin-button]:appearance-none',
    'w-full rounded-md border bg-transparent !text-primary-content outline-hidden transition-colors duration-200 focus:ring-2 focus:ring-accent focus:border-transparent',
    {
        'px-6 py-3 text-lg': props.size === 'lg',
        'px-4 py-2': props.size === 'md',
        'px-2 py-0.5 leading-3 text-sm': props.size === 'sm'
    },
    { 'border-green-500': hasInteracted.value && isValid.value && !isInvalid.value },
    { 'border-red-500': isInvalid.value },
    { 'border-field': !isInvalid.value && !(hasInteracted.value && isValid.value) },
    { 'pr-10': props.type === 'password' }
])

// Debounce only the validation and save logic, not the model update
const handleDebouncedValidation = useDebounce((value: string) => {
    validate(value)
    emit('update:validation', isValid.value)
    emit('update:value', value) // This triggers the save/persist
}, 1000)

const handleInput = (event: Event) => {
    hasInteracted.value = true
    const value = (event.target as HTMLInputElement).value
    // Immediately update the model so the input displays the typed character
    emit('update:modelValue', value)
    // Debounce only the validation and save logic
    handleDebouncedValidation(value)
}

const handleBlur = (event: FocusEvent) => {
    hasInteracted.value = true
    hasBlurred.value = true
    const value = (event.target as HTMLInputElement).value
    validate(value)
    emit('update:validation', isValid.value)
    // Immediately emit the value on blur to prevent data loss from debounce delay
    emit('update:modelValue', value)
    emit('update:value', value)
    emit('blur', event)
    // Reset the green glow after a short delay so it doesn't stay forever
    setTimeout(() => {
        hasInteracted.value = false
    }, 2000)
}

const togglePassword = () => {
    showPassword.value = !showPassword.value
}
</script>
