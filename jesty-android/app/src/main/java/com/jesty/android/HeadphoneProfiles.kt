package com.jesty.android

import android.content.Context
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import java.text.Normalizer
import kotlin.math.roundToInt

data class HeadphoneProfile(
    val id: String,
    val name: String,
    val type: String,
    val source: String,
    val preampDb: Double,
    val gains: List<Double>,
)

data class HeadphoneDeviceMatch(
    /** Present only when a single model clearly wins. */
    val profile: HeadphoneProfile?,
    /** Top-scoring models when the output name is ambiguous (e.g. generations). */
    val candidates: List<HeadphoneProfile>,
)

@Serializable
private data class HeadphoneProfileDto(
    val id: String,
    val name: String,
    val type: String = "",
    val source: String = "",
    val preampDb: Double = 0.0,
    val gains: List<Double> = emptyList(),
)

private val profileJson = Json { ignoreUnknownKeys = true }

fun parseHeadphoneProfiles(jsonText: String): List<HeadphoneProfile> {
    val dtos = profileJson.decodeFromString<List<HeadphoneProfileDto>>(jsonText)
    return dtos.map { dto ->
        HeadphoneProfile(
            id = dto.id,
            name = dto.name,
            type = dto.type,
            source = dto.source,
            preampDb = dto.preampDb,
            gains = dto.gains,
        )
    }
}

class HeadphoneProfileCatalog(val profiles: List<HeadphoneProfile>) {
    val byId: Map<String, HeadphoneProfile> = profiles.associateBy { it.id }

    fun contains(id: String): Boolean = byId.containsKey(id)

    fun matchForDevice(deviceName: String): HeadphoneDeviceMatch =
        matchHeadphoneProfilesForDevice(deviceName, profiles)

    fun findForDevice(deviceName: String): HeadphoneProfile? =
        matchForDevice(deviceName).profile

    fun filter(query: String): List<HeadphoneProfile> =
        filterHeadphoneProfiles(query, profiles)
}

object HeadphoneProfileStore {
    @Volatile
    private var loaded: HeadphoneProfileCatalog? = null
    private val lock = Any()

    fun initialize(context: Context) {
        if (loaded != null) return
        synchronized(lock) {
            if (loaded != null) return
            val catalog = try {
                val text = context.applicationContext.assets
                    .open("headphone_profiles.json")
                    .bufferedReader()
                    .use { it.readText() }
                HeadphoneProfileCatalog(parseHeadphoneProfiles(text))
            } catch (_: Exception) {
                HeadphoneProfileCatalog(emptyList())
            }
            loaded = catalog
        }
    }

    fun catalog(): HeadphoneProfileCatalog =
        loaded ?: HeadphoneProfileCatalog(emptyList())
}

private val brandTokens = setOf(
    "1more", "64", "7hz", "abyss", "adam", "advanced", "aiaiai", "akg", "amazon",
    "anker", "apple", "astro", "audio", "audioquest", "audeze", "aune", "bang",
    "beats", "beyerdynamic", "blon", "bose", "bowers", "brainwavz", "campfire",
    "creative", "dan", "clark", "drop", "dunu", "epos", "etymotic", "fiio",
    "final", "focal", "fostex", "grado", "hifiman", "huawei", "hyperx", "jabra",
    "jaybird", "jbl", "koss", "kz", "lg", "logitech", "marshall", "massdrop",
    "mee", "meze", "microsoft", "moondrop", "motorola", "noble", "olufsen",
    "onkyo", "oppo", "panasonic", "philips", "pioneer", "plantronics", "qdc",
    "razer", "samsung", "sennheiser", "shure", "skullcandy", "sony",
    "soundmagic", "status", "steelseries", "superlux", "tanchjim", "technica",
    "technics", "thieaudio", "tin", "topping", "truthear", "ultimate", "verum",
    "westone", "wilkins", "xiaomi", "yamaha", "zmf",
)

private val genericTokens = setOf(
    "audio", "bluetooth", "earbud", "earbuds", "earphone", "earphones",
    "generation", "gen", "headphone", "headphones", "headset", "headsets",
    "speaker", "speakers", "stereo", "usb", "wired", "wireless",
)

private val ordinalTokens = mapOf(
    "1st" to "1",
    "2nd" to "2",
    "3rd" to "3",
    "4th" to "4",
)

private val combiningMarks = Regex("[\\u0300-\\u036f]")
private val possessiveRegex = Regex("['’]s\\b")
private val ordinalRegex = Regex("\\b(1st|2nd|3rd|4th)\\b")
private val letterDigitRegex = Regex("([a-z])(\\d)")
private val digitLetterRegex = Regex("(\\d)([a-z])")
private val nonAlnumRegex = Regex("[^a-z0-9]+")
private val whitespaceRegex = Regex("\\s+")
private val parentheticalRegex = Regex("\\s*\\([^)]*\\)\\s*")

private fun stripDiacritics(value: String): String =
    Normalizer.normalize(value, Normalizer.Form.NFD).replace(combiningMarks, "")

fun tokenizeHeadphoneText(value: String): List<String> {
    var text = stripDiacritics(value).lowercase()
    // Drop possessive owner labels such as "David's AirPods Pro".
    text = text.replace(possessiveRegex, " ")
    // Normalise ordinals before splitting digit/letter boundaries.
    text = text.replace(ordinalRegex) { match -> ordinalTokens[match.groupValues[1]] ?: match.value }
    // Keep model suffixes consistent: "Pro2" and "Pro 2", "WH-1000XM5" and
    // "WH1000XM5" should all produce the same tokens.
    text = text.replace(letterDigitRegex) { match -> "${match.groupValues[1]} ${match.groupValues[2]}" }
    text = text.replace(digitLetterRegex) { match -> "${match.groupValues[1]} ${match.groupValues[2]}" }
    val tokens = ArrayList<String>()
    val trimmed = text.replace(nonAlnumRegex, " ").trim()
    if (trimmed.isNotEmpty()) {
        for (raw in trimmed.split(whitespaceRegex)) {
            if (raw.isEmpty()) continue
            val token = ordinalTokens[raw] ?: raw
            if (token in genericTokens) continue
            tokens.add(token)
        }
    }
    return tokens
}

private fun stripParenthetical(value: String): String =
    value.replace(parentheticalRegex, " ").trim()

private fun scoreTokenSets(device: Set<String>, profile: Set<String>): Int {
    if (device.isEmpty() || profile.isEmpty()) return 0
    var common = 0
    for (token in profile) {
        if (device.contains(token)) common += 1
    }
    if (common == 0) return 0
    if (common == profile.size && common == device.size) return 100
    // A single generic token (e.g. "Pro") is too weak to identify headphones,
    // but a distinctive family token such as "AirPods" still identifies the
    // model family when the OS adds an owner nickname.
    if (common < 2) {
        if (common == 1 && profile.size == 1) {
            val token = profile.first()
            if (token.length >= 4) return 60
        }
        return 0
    }
    if (common == profile.size) return 90 - (device.size - profile.size) * 2
    if (common == device.size) return 80 - (profile.size - device.size) * 3
    val union = device.size + profile.size - common
    val jaccard = common.toDouble() / union.toDouble()
    if (common >= 2 && jaccard >= 0.75) return 50 + (jaccard * 20.0).roundToInt()
    return 0
}

/**
 * Ranks the closest model(s) for an OS output device name. Matching ignores
 * brand prefixes, the user's device nickname and parenthetical variant notes,
 * but demands more than one shared token unless the names are identical.
 */
fun matchHeadphoneProfilesForDevice(
    deviceName: String,
    profiles: List<HeadphoneProfile>,
): HeadphoneDeviceMatch {
    val deviceFull = tokenizeHeadphoneText(deviceName)
    if (deviceFull.isEmpty()) return HeadphoneDeviceMatch(null, emptyList())
    val deviceCore = deviceFull.filter { it !in brandTokens }
    val deviceSets = listOf(deviceFull.toSet(), deviceCore.toSet()).filter { it.isNotEmpty() }

    var bestScore = 0
    var top = mutableListOf<HeadphoneProfile>()
    for (profile in profiles) {
        val fullTokens = tokenizeHeadphoneText(profile.name)
        val baseTokens = tokenizeHeadphoneText(stripParenthetical(profile.name))
        val variants = ArrayList<Pair<List<String>, Int>>(2)
        variants.add(fullTokens to 0)
        if (baseTokens.joinToString(" ") != fullTokens.joinToString(" ")) {
            variants.add(baseTokens to 5)
        }
        for ((tokens, penalty) in variants) {
            val sets = listOf(
                tokens.toSet(),
                tokens.filter { it !in brandTokens }.toSet(),
            ).filter { it.isNotEmpty() }
            for (deviceSet in deviceSets) {
                for (profileSet in sets) {
                    val score = scoreTokenSets(deviceSet, profileSet) - penalty
                    if (score <= 0) continue
                    if (score > bestScore) {
                        bestScore = score
                        top = mutableListOf(profile)
                    } else if (score == bestScore && top.none { it.id == profile.id }) {
                        top.add(profile)
                    }
                }
            }
        }
    }
    if (bestScore <= 0) return HeadphoneDeviceMatch(null, emptyList())
    // Equal best scores usually mean the OS name omits the generation or variant
    // (e.g. "AirPods" could be gen 1, 2 or 3). Let the user pick rather than
    // silently applying a different model's curve.
    if (top.size == 1) return HeadphoneDeviceMatch(top[0], emptyList())
    return HeadphoneDeviceMatch(null, top)
}

/** The unique best match, or null when the output name is ambiguous/unknown. */
fun findHeadphoneProfileForDevice(
    deviceName: String,
    profiles: List<HeadphoneProfile>,
): HeadphoneProfile? = matchHeadphoneProfilesForDevice(deviceName, profiles).profile

private fun compactSearchText(value: String): String =
    stripDiacritics(value)
        .lowercase()
        .replace(possessiveRegex, "")
        .replace(nonAlnumRegex, "")

/** All profiles matching every compacted search term, in catalog order. */
fun filterHeadphoneProfiles(
    query: String,
    profiles: List<HeadphoneProfile>,
): List<HeadphoneProfile> {
    val terms = query
        .trim()
        .split(whitespaceRegex)
        .map { compactSearchText(it) }
        .filter { it.isNotEmpty() }
    if (terms.isEmpty()) return profiles.toList()
    return profiles.filter { profile ->
        val haystack = compactSearchText("${profile.name} ${profile.type}")
        terms.all { term -> haystack.contains(term) }
    }
}

fun headphoneTypeLabel(type: String): String = when (type) {
    "over-ear" -> "Over-ear"
    "in-ear" -> "In-ear"
    "earbud" -> "Earbud"
    else -> type
}
