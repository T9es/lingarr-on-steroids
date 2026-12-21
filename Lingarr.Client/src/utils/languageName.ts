/** Returns a function that names a language code ("nl", "eng") in the given UI language. */
export const languageNames = (locale: string) => {
    const names = new Intl.DisplayNames([locale], { type: 'language' })
    return (code: string | null): string => {
        if (!code) return '?'
        try {
            return names.of(code) ?? code
        } catch {
            return code
        }
    }
}
