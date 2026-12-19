package com.jesty.android

/// Adds http:// when the user types a bare server address (host or host:port).
/// Addresses that already carry a scheme are kept as typed.
internal fun normalizeServerAddress(raw: String): String {
    val trimmed = raw.trim()
    if (trimmed.isEmpty()) return ""
    val withScheme = if (trimmed.contains("://")) trimmed else "http://$trimmed"
    return withScheme.trimEnd('/')
}
