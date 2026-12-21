package com.jesty.android

import java.io.File

class MemoryStorage : KeyValueStorage {
    private val values = LinkedHashMap<String, String>()

    override fun getString(key: String): String? = values[key]

    override fun putString(key: String, value: String) {
        values[key] = value
    }
}

fun loadTestHeadphoneCatalog(): HeadphoneProfileCatalog {
    val relativePaths = listOf(
        "src/main/assets/headphone_profiles.json",
        "app/src/main/assets/headphone_profiles.json",
        "jesty-android/app/src/main/assets/headphone_profiles.json",
    )
    var directory: File? = File(System.getProperty("user.dir") ?: ".").absoluteFile
    while (directory != null) {
        for (relative in relativePaths) {
            val candidate = File(directory, relative)
            if (candidate.isFile) {
                return HeadphoneProfileCatalog(parseHeadphoneProfiles(candidate.readText()))
            }
        }
        directory = directory.parentFile
    }
    error("Could not find headphone_profiles.json from working directory")
}
