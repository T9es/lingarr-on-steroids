/** @type {import('tailwindcss').Config} */
export default {
    darkMode: 'class',
    content: ['./index.html', './src/**/*.{ts,vue}'],
    theme: {
        extend: {
            colors: {
                primary: 'var(--primary)',
                'primary-content': 'var(--primary-content)',
                secondary: 'var(--secondary)',
                'secondary-content': 'var(--secondary-content)',
                tertiary: 'var(--tertiary)',
                'tertiary-content': 'var(--tertiary-content)',
                accent: 'var(--accent)',
                'accent-content': 'var(--accent-content)',
                // Resting border of inputs, selects and toggles. The accent marks focus and
                // "on", so that themes with a red accent do not make every field look invalid.
                field: 'color-mix(in oklab, var(--secondary-content) 28%, transparent)',
                // Status colours (see style.css). The "-soft" tints are opaque on purpose: a chip
                // keeps the same contrast whichever surface it sits on.
                success: 'var(--success)',
                'success-soft': 'color-mix(in srgb, var(--success) 16%, var(--primary))',
                warning: 'var(--warning)',
                'warning-soft': 'color-mix(in srgb, var(--warning) 16%, var(--primary))',
                danger: 'var(--danger)',
                'danger-soft': 'color-mix(in srgb, var(--danger) 16%, var(--primary))',
                info: 'var(--info)',
                'info-soft': 'color-mix(in srgb, var(--info) 16%, var(--primary))'
            },
            keyframes: {
                loading: {
                    '0%': {
                        transform: 'translateX(0) scaleX(0)'
                    },
                    '40%': {
                        transform: 'translateX(0) scaleX(0.4)'
                    },
                    '100%': {
                        transform: 'translateX(100%) scaleX(0.5)'
                    }
                },
                ellipsis: {
                    '0%': { opacity: 0 },
                    '50%': { opacity: 1 },
                    '100%': { opacity: 0 }
                }
            },
            animation: {
                loading: 'loading 1.5s infinite linear',
                ellipsis: 'ellipsis 1.5s infinite'
            }
        }
    },

    plugins: [
        require('@tailwindcss/typography'),
        function ({ addUtilities }) {
            addUtilities({
                '.mask-gradient': {
                    'mask-image':
                        'linear-gradient(to bottom, rgba(0, 0, 0, 0) 0%, rgba(0, 0, 0, 0.7) 100%)',
                    '-webkit-mask-image':
                        'linear-gradient(to bottom, rgba(0, 0, 0, 0) 0%, rgba(0, 0, 0, 0.7) 100%)'
                },
                '.animation-delay-300': {
                    'animation-delay': '0.3s'
                },
                '.animation-delay-600': {
                    'animation-delay': '0.6s'
                }
            })
        }
    ]
}
