package com.zaxmill.fastdownloader

import android.content.Context

internal object MediaEngine {
    const val available = true
    val activeJobId: String? get() = MediaDownloadService.activeJobId
    fun start(context: Context) = MediaDownloadService.send(context, MediaDownloadService.START)
    fun pause(context: Context) = MediaDownloadService.send(context, MediaDownloadService.PAUSE)
    fun resume(context: Context) = MediaDownloadService.send(context, MediaDownloadService.RESUME)
}
