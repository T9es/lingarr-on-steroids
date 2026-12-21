import { ref } from 'vue'

export interface TestRunRequest {
    subtitlePath: string | null
    sourceLanguage: string
    targetLanguage: string
    maxLines?: number
    mediaId?: number
    mediaType?: string
    embeddedStreamIndex?: number
    selectedLinePositions?: number[]
}

export interface TestRunLog {
    level: string
    message: string
}

export interface TestRunResult {
    id: number
    success: boolean
    errorMessage?: string
    totalLines: number
    translatedLines: number
    durationSeconds: number
    tokenUsagePrompt?: number
    tokenUsageCompletion?: number
    apiCallsJson?: string
    lineResultsJson?: string
    timingJson?: string
}

/** A test translation: the server streams its log and then says which result it saved. */
export const useTestRun = (onFinished: () => void) => {
    const running = ref(false)
    const logs = ref<TestRunLog[]>([])
    const result = ref<TestRunResult | null>(null)
    const error = ref<string | null>(null)

    const load = async (id: number) => {
        const response = await fetch(`/api/test-results/${id}`)
        if (!response.ok) return

        result.value = (await response.json()) as TestRunResult
        if (!result.value.success) error.value = result.value.errorMessage ?? ''
    }

    const handle = async (data: Record<string, unknown>) => {
        if (data.type === 'log') {
            logs.value.push({
                level: String(data.Level),
                message: String(data.Message)
            })
        } else if (data.type === 'result') {
            if (!data.Success) error.value = String(data.ErrorMessage ?? '')
            if (data.TestResultId) await load(Number(data.TestResultId))
        }
    }

    const start = async (request: TestRunRequest) => {
        running.value = true
        logs.value = []
        result.value = null
        error.value = null
        let answered = false
        try {
            const response = await fetch('/api/test-translation/start', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify(request)
            })
            if (!response.ok || !response.body) throw new Error(response.statusText)

            const reader = response.body.getReader()
            const decoder = new TextDecoder()
            // A chunk can end in the middle of an event, so the rest is kept for the next one.
            let pending = ''
            for (;;) {
                const { done, value } = await reader.read()
                if (done) break

                pending += decoder.decode(value, { stream: true })
                const events = pending.split('\n\n')
                pending = events.pop() ?? ''
                for (const event of events) {
                    if (!event.startsWith('data: ')) continue

                    let data: Record<string, unknown>
                    try {
                        data = JSON.parse(event.slice(6))
                    } catch {
                        // One unreadable log line must not end the run.
                        continue
                    }
                    answered ||= data.type === 'result'
                    await handle(data)
                }
            }
            // The stream can close without saying how the run went.
            if (!answered) error.value = ''
        } catch (failure) {
            error.value = failure instanceof Error ? failure.message : ''
        } finally {
            running.value = false
            onFinished()
        }
    }

    const stop = () => fetch('/api/test-translation/cancel', { method: 'POST' })

    const show = async (id: number) => {
        // The panel belongs to the current run until it ends.
        if (running.value) return

        logs.value = []
        error.value = null
        await load(id)
    }

    return { running, logs, result, error, start, stop, show }
}
