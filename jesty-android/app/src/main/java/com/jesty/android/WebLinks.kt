package com.jesty.android

import android.net.Uri

/// Only http(s) links with a host may be handed to an external app.
internal fun isWebUrl(raw: String?): Boolean {
    if (raw.isNullOrBlank()) return false
    val uri = Uri.parse(raw.trim())
    val scheme = uri.scheme?.lowercase() ?: return false
    return (scheme == "http" || scheme == "https") && !uri.host.isNullOrBlank()
}
