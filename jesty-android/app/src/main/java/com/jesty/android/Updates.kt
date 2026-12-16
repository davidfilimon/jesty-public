package com.jesty.android

import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.pm.PackageInstaller
import android.os.Build
import android.widget.Toast
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.OkHttpClient
import okhttp3.Request
import java.io.File
import java.util.concurrent.TimeUnit

data class AppUpdate(
    val tag: String,
    val version: String,
    val apkUrl: String,
    val releaseUrl: String,
    val notes: String = "",
)

/// Checks GitHub Releases for a newer APK and installs it through the system
/// PackageInstaller. The release APK must always be signed with the same key so
/// Android accepts it over the installed version (Obtainium relies on the same
/// rule).
object GitHubUpdates {
    const val REPOSITORY = "davidfilimon/jesty-public"
    private const val LATEST_RELEASE_URL = "https://api.github.com/repos/$REPOSITORY/releases/latest"
    private val client = OkHttpClient.Builder()
        .connectTimeout(10, TimeUnit.SECONDS)
        .readTimeout(30, TimeUnit.SECONDS)
        .followRedirects(true)
        .build()

    suspend fun latestRelease(): AppUpdate {
        val request = Request.Builder()
            .url(LATEST_RELEASE_URL)
            .header("Accept", "application/vnd.github+json")
            .header("User-Agent", "Jesty-Android")
            .build()
        val text = withContext(Dispatchers.IO) {
            try {
                client.newCall(request).execute().use { response ->
                    if (!response.isSuccessful) {
                        throw ApiException(response.code, "Could not check for updates (${response.code}).")
                    }
                    response.body?.string().orEmpty()
                }
            } catch (error: java.io.IOException) {
                throw ApiException(0, error.message ?: "Could not reach GitHub for updates.")
            }
        }
        val root = JestyJson.parseToJsonElement(text).jsonObject
        val tag = root["tag_name"]?.jsonPrimitive?.contentOrNull
            ?: throw ApiException(0, "The update response had no version.")
        val releaseUrl = root["html_url"]?.jsonPrimitive?.contentOrNull
            ?: "https://github.com/$REPOSITORY/releases/latest"
        val notes = root["body"]?.jsonPrimitive?.contentOrNull ?: ""
        val assets = root["assets"]?.jsonArray ?: JsonArray(emptyList())
        val apkAsset = assets
            .map { it.jsonObject }
            .firstOrNull { asset ->
                asset["name"]?.jsonPrimitive?.contentOrNull?.endsWith(".apk") == true
            }
        val apkUrl = apkAsset?.get("browser_download_url")?.jsonPrimitive?.contentOrNull
            ?: throw ApiException(0, "This release has no Android APK yet.")
        return AppUpdate(
            tag = tag,
            version = tag.trimStart('v', 'V'),
            apkUrl = apkUrl,
            releaseUrl = releaseUrl,
            notes = notes,
        )
    }

    fun isNewer(tag: String, current: String): Boolean {
        data class Parsed(val numbers: List<Int>, val prerelease: List<String>)

        fun parse(value: String): Parsed {
            val trimmed = value.trim().trimStart('v', 'V').substringBefore('+')
            val main = trimmed.substringBefore('-')
            val prerelease = trimmed.substringAfter('-', "")
                .split('.')
                .filter { it.isNotEmpty() }
            val numbers = main.split('.').map { part ->
                part.takeWhile { it.isDigit() }.toIntOrNull() ?: 0
            }
            return Parsed(numbers, prerelease)
        }

        val remote = parse(tag)
        val local = parse(current)
        val size = maxOf(remote.numbers.size, local.numbers.size)
        for (index in 0 until size) {
            val left = remote.numbers.getOrElse(index) { 0 }
            val right = local.numbers.getOrElse(index) { 0 }
            if (left != right) return left > right
        }

        // Same numbers: a release beats a pre-release (1.0.0 > 1.0.0-rc.2), and
        // two pre-releases compare identifier by identifier.
        if (local.prerelease.isEmpty()) return false
        if (remote.prerelease.isEmpty()) return true
        val prereleaseSize = maxOf(remote.prerelease.size, local.prerelease.size)
        for (index in 0 until prereleaseSize) {
            val left = remote.prerelease.getOrNull(index)
            val right = local.prerelease.getOrNull(index)
            if (left == right) continue
            if (left == null) return false
            if (right == null) return true
            val leftNumber = left.toIntOrNull()
            val rightNumber = right.toIntOrNull()
            if (leftNumber != null && rightNumber != null) return leftNumber > rightNumber
            // Numeric identifiers sort before alphanumeric ones in semver.
            if (leftNumber != null) return false
            if (rightNumber != null) return true
            return left > right
        }
        return false
    }

    fun downloadApk(context: Context, update: AppUpdate, onProgress: (Float) -> Unit): File {
        val folder = File(context.cacheDir, "updates").apply { mkdirs() }
        val target = File(folder, "jesty-${update.version}.apk")
        val temporary = File(folder, "jesty-${update.version}.apk.tmp")
        val request = Request.Builder()
            .url(update.apkUrl)
            .header("User-Agent", "Jesty-Android")
            .build()
        client.newCall(request).execute().use { response ->
            if (!response.isSuccessful) {
                throw ApiException(response.code, "Could not download the update (${response.code}).")
            }
            val body = response.body ?: throw ApiException(0, "The update download was empty.")
            val total = body.contentLength()
            body.byteStream().use { input ->
                temporary.outputStream().use { output ->
                    val buffer = ByteArray(64 * 1024)
                    var written = 0L
                    while (true) {
                        val read = input.read(buffer)
                        if (read < 0) break
                        output.write(buffer, 0, read)
                        written += read
                        if (total > 0) {
                            onProgress((written.toFloat() / total.toFloat()).coerceIn(0f, 1f))
                        }
                    }
                }
            }
        }
        if (target.exists()) target.delete()
        if (!temporary.renameTo(target)) {
            throw ApiException(0, "Could not save the downloaded update.")
        }
        onProgress(1f)
        return target
    }

    fun installApk(context: Context, apk: File) {
        val installer = context.packageManager.packageInstaller
        val params = PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL)
        params.setSize(apk.length())
        val sessionId = installer.createSession(params)
        installer.openSession(sessionId).use { session ->
            apk.inputStream().use { input ->
                session.openWrite("base.apk", 0, apk.length()).use { output ->
                    input.copyTo(output)
                    session.fsync(output)
                }
            }
            val intent = Intent(context, InstallResultReceiver::class.java).setPackage(context.packageName)
            val flags = PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_MUTABLE
            val pending = PendingIntent.getBroadcast(context, sessionId, intent, flags)
            session.commit(pending.intentSender)
        }
    }
}

class InstallResultReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        when (intent.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE)) {
            PackageInstaller.STATUS_PENDING_USER_ACTION -> {
                val confirm = if (Build.VERSION.SDK_INT >= 33) {
                    intent.getParcelableExtra(Intent.EXTRA_INTENT, Intent::class.java)
                } else {
                    @Suppress("DEPRECATION")
                    intent.getParcelableExtra(Intent.EXTRA_INTENT)
                }
                confirm?.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
                confirm?.let { context.startActivity(it) }
            }
            PackageInstaller.STATUS_FAILURE,
            PackageInstaller.STATUS_FAILURE_ABORTED,
            PackageInstaller.STATUS_FAILURE_BLOCKED,
            PackageInstaller.STATUS_FAILURE_CONFLICT,
            PackageInstaller.STATUS_FAILURE_INCOMPATIBLE,
            PackageInstaller.STATUS_FAILURE_INVALID,
            PackageInstaller.STATUS_FAILURE_STORAGE,
            -> {
                val message = intent.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE)
                    ?: "The update could not be installed."
                Toast.makeText(context, message, Toast.LENGTH_LONG).show()
            }
            PackageInstaller.STATUS_SUCCESS -> Unit
        }
    }
}
