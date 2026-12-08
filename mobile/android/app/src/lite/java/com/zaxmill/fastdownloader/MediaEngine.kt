package com.zaxmill.fastdownloader

import android.content.Context

/** Compile-time feature boundary: no media runtime or service in Lite. */
internal object MediaEngine {
    const val available = false
    val activeJobId: String? get() = null
    @Suppress("UNUSED_PARAMETER")
    fun start(context: Context): Unit = error("Media requires FluxGet Full")
    @Suppress("UNUSED_PARAMETER")
    fun pause(context: Context): Unit = error("Media requires FluxGet Full")
    @Suppress("UNUSED_PARAMETER")
    fun resume(context: Context): Unit = error("Media requires FluxGet Full")
}
