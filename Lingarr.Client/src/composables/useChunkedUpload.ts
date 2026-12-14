import { computed, ref } from 'vue'
import services from '@/services'
import { useI18n } from '@/plugins/i18n'
import { apiErrorMessage } from '@/utils/apiError'
import { createUploadQueueItemId } from '@/utils/uploadQueue'

export interface UploadQueueItem {
    id: string
    name: string
    status: 'queued' | 'uploading' | 'finalizing' | 'uploaded' | 'failed'
    loadedBytes: number
    totalBytes: number
    error: string
}

const DEFAULT_CHUNK_SIZE_BYTES = 8 * 1024 * 1024

/** Sends files into an upload batch in chunks, tracking progress and speed. */
export default function useChunkedUpload() {
    const { translate } = useI18n()
    const queue = ref<UploadQueueItem[]>([])
    const isUploading = ref(false)
    const bytesPerSecond = ref(0)
    let lastLoadedBytes = 0
    let lastMeasuredAt = 0

    const loadedBytes = computed(() => queue.value.reduce((sum, item) => sum + item.loadedBytes, 0))
    const totalBytes = computed(() => queue.value.reduce((sum, item) => sum + item.totalBytes, 0))
    const percent = computed(() =>
        totalBytes.value > 0
            ? Math.min(100, Math.round((loadedBytes.value / totalBytes.value) * 100))
            : 0
    )

    const setProgress = (item: UploadQueueItem, loaded: number) => {
        item.loadedBytes = Math.min(Math.max(loaded, 0), item.totalBytes)

        const now = Date.now()
        const elapsedSeconds = Math.max((now - lastMeasuredAt) / 1000, 0.001)
        bytesPerSecond.value = Math.max(loadedBytes.value - lastLoadedBytes, 0) / elapsedSeconds
        lastLoadedBytes = loadedBytes.value
        lastMeasuredAt = now
    }

    const uploadFile = async (file: File, item: UploadQueueItem, batchId: number) => {
        let uploadId: string | null = null

        try {
            item.status = 'uploading'
            const session = await services.uploadWorkspace.createChunkSession(batchId, {
                fileName: file.name,
                fileSizeBytes: file.size,
                contentType: file.type || null,
                lastModifiedUtc: new Date(file.lastModified).toISOString()
            })
            uploadId = session.uploadId

            const chunkSize =
                session.chunkSizeBytes > 0
                    ? Math.floor(session.chunkSizeBytes)
                    : DEFAULT_CHUNK_SIZE_BYTES
            const chunkCount = Math.max(1, Math.ceil(file.size / chunkSize))

            for (let index = 0; index < chunkCount; index++) {
                const start = index * chunkSize
                const chunk = file.slice(start, Math.min(start + chunkSize, file.size))

                await services.uploadWorkspace.uploadChunk(
                    batchId,
                    uploadId,
                    index,
                    chunk,
                    (snapshot) =>
                        setProgress(item, start + Math.min(snapshot.loadedBytes, chunk.size))
                )
                setProgress(item, start + chunk.size)
            }

            item.status = 'finalizing'
            await services.uploadWorkspace.completeChunkSession(batchId, uploadId)
            item.status = 'uploaded'
        } catch (error) {
            item.status = 'failed'
            item.error = apiErrorMessage(error, translate('upload.uploadFailed'))

            if (uploadId) {
                // Best effort only; the upload already failed.
                await services.uploadWorkspace.cancelChunkSession(batchId, uploadId).catch(() => {})
            }
        }
    }

    /** Uploads one file after another. Only failed files stay in the queue afterwards. */
    const upload = async (files: File[], batchId: number): Promise<void> => {
        queue.value = files.map((file) => ({
            id: createUploadQueueItemId(file),
            name: file.name,
            status: 'queued',
            loadedBytes: 0,
            totalBytes: file.size,
            error: ''
        }))
        lastLoadedBytes = 0
        lastMeasuredAt = Date.now()
        isUploading.value = true

        try {
            for (const [index, file] of files.entries()) {
                await uploadFile(file, queue.value[index], batchId)
            }
        } finally {
            queue.value = queue.value.filter((item) => item.status !== 'uploaded')
            isUploading.value = false
            bytesPerSecond.value = 0
        }
    }

    return { queue, isUploading, percent, bytesPerSecond, upload }
}
