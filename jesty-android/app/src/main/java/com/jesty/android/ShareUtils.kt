package com.jesty.android

import android.content.Context
import android.content.Intent
import androidx.core.content.FileProvider
import java.io.File

fun shareText(context: Context, subject: String, text: String) {
    val send = Intent(Intent.ACTION_SEND).apply {
        type = "text/plain"
        putExtra(Intent.EXTRA_SUBJECT, subject)
        putExtra(Intent.EXTRA_TEXT, text)
    }
    try {
        context.startActivity(Intent.createChooser(send, "Share"))
    } catch (_: Exception) {
        // No app can receive plain text shares.
    }
}

fun shareFile(context: Context, file: File, mimeType: String, chooserTitle: String) {
    try {
        val uri = FileProvider.getUriForFile(context, "${context.packageName}.fileprovider", file)
        val send = Intent(Intent.ACTION_SEND).apply {
            type = mimeType
            putExtra(Intent.EXTRA_STREAM, uri)
            addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        }
        context.startActivity(Intent.createChooser(send, chooserTitle))
    } catch (_: Exception) {
        // Share sheet unavailable; the explicit Export button still saves the file.
    }
}
