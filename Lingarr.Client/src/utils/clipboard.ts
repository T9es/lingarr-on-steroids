/**
 * Copies text to the clipboard. `navigator.clipboard` only exists on HTTPS and localhost, and
 * Lingarr is usually opened over plain HTTP on a local network, hence the fallback.
 */
export const copyText = async (text: string): Promise<boolean> => {
    if (window.isSecureContext && navigator.clipboard) {
        await navigator.clipboard.writeText(text)
        return true
    }

    const area = document.createElement('textarea')
    area.value = text
    area.style.position = 'fixed'
    area.style.opacity = '0'
    document.body.appendChild(area)
    area.select()
    const copied = document.execCommand('copy')
    area.remove()
    return copied
}
