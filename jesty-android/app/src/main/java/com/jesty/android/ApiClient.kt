package com.jesty.android

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.MediaType.Companion.toMediaTypeOrNull
import okhttp3.MultipartBody
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import java.io.IOException
import java.util.concurrent.TimeUnit

val JestyJson = Json {
    ignoreUnknownKeys = true
    encodeDefaults = true
    explicitNulls = false
    coerceInputValues = true
}

class ApiException(val status: Int, message: String) : Exception(message)

class ApiClient(private val baseUrlProvider: () -> String) {
    private val client = OkHttpClient.Builder()
        .connectTimeout(8, TimeUnit.SECONDS)
        .readTimeout(30, TimeUnit.SECONDS)
        .writeTimeout(30, TimeUnit.SECONDS)
        .build()
    // Radio DJ generation can run a local LLM + CPU TTS for half a minute on
    // slow hardware, so those requests and their WAV clips get a longer read
    // timeout without slowing down ordinary API calls.
    private val longClient = OkHttpClient.Builder()
        .connectTimeout(8, TimeUnit.SECONDS)
        .readTimeout(120, TimeUnit.SECONDS)
        .writeTimeout(30, TimeUnit.SECONDS)
        .build()
    private val jsonMediaType = "application/json; charset=utf-8".toMediaType()

    private fun clientFor(timeoutSeconds: Long): OkHttpClient =
        if (timeoutSeconds > 30) longClient else client

    fun baseUrl(): String = baseUrlProvider().trim().trimEnd('/')

    suspend fun raw(
        method: String,
        path: String,
        token: String? = null,
        body: String? = null,
        headers: Map<String, String> = emptyMap(),
        timeoutSeconds: Long = 30,
    ): String {
        val lowerPath = path.lowercase()
        val url = if (lowerPath.startsWith("http://") || lowerPath.startsWith("https://")) path else baseUrl() + path
        val builder = Request.Builder().url(url)
        if (token != null) {
            builder.header("Authorization", "Bearer $token")
        }
        headers.forEach { (name, value) -> builder.header(name, value) }
        when (method.uppercase()) {
            "GET" -> builder.get()
            "POST" -> builder.post((body ?: "{}").toRequestBody(jsonMediaType))
            "PUT" -> builder.put((body ?: "{}").toRequestBody(jsonMediaType))
            "DELETE" -> if (body == null) {
                builder.delete()
            } else {
                builder.delete(body.toRequestBody(jsonMediaType))
            }
            else -> builder.method(method.uppercase(), body?.toRequestBody(jsonMediaType))
        }
        return withContext(Dispatchers.IO) {
            try {
                clientFor(timeoutSeconds).newCall(builder.build()).execute().use { response ->
                    val text = response.body?.string().orEmpty()
                    if (!response.isSuccessful) {
                        val message = errorMessage(text)
                        throw ApiException(response.code, message ?: "The server returned an error (${response.code}).")
                    }
                    text
                }
            } catch (error: IOException) {
                throw ApiException(0, error.message ?: "Could not reach the server.")
            }
        }
    }

    /// Fetches a binary response (such as a Radio DJ WAV clip) with the same
    /// Bearer auth and error handling as [raw].
    suspend fun bytes(
        path: String,
        token: String,
        timeoutSeconds: Long = 30,
    ): ByteArray {
        val lowerPath = path.lowercase()
        val url = if (lowerPath.startsWith("http://") || lowerPath.startsWith("https://")) path else baseUrl() + path
        val request = Request.Builder()
            .url(url)
            .header("Authorization", "Bearer $token")
            .get()
            .build()
        return withContext(Dispatchers.IO) {
            try {
                clientFor(timeoutSeconds).newCall(request).execute().use { response ->
                    if (!response.isSuccessful) {
                        val text = response.body?.string().orEmpty()
                        val message = errorMessage(text)
                        throw ApiException(response.code, message ?: "The server returned an error (${response.code}).")
                    }
                    val body = response.body ?: throw ApiException(0, "The response was empty.")
                    body.bytes()
                }
            } catch (error: IOException) {
                throw ApiException(0, error.message ?: "Could not reach the server.")
            }
        }
    }

    private fun errorMessage(text: String): String? = try {
        val element: JsonElement = JestyJson.parseToJsonElement(text)
        val obj: JsonObject = element.jsonObject
        obj["error"]?.jsonPrimitive?.content
            ?: obj["message"]?.jsonPrimitive?.content
            ?: obj["title"]?.jsonPrimitive?.content
    } catch (_: Exception) {
        null
    }

    suspend inline fun <reified T> get(path: String, token: String): T =
        JestyJson.decodeFromString(raw("GET", path, token))

    suspend inline fun <reified T> post(path: String, token: String, body: String = "{}"): T =
        JestyJson.decodeFromString(raw("POST", path, token, body))

    suspend inline fun <reified T> put(path: String, token: String, body: String = "{}"): T =
        JestyJson.decodeFromString(raw("PUT", path, token, body))

    suspend fun send(
        method: String,
        path: String,
        token: String? = null,
        body: String? = null,
        headers: Map<String, String> = emptyMap(),
    ) {
        raw(method, path, token, body, headers)
    }

    /// True when this base URL answers as a live Jesty server, so a typo like
    /// "aaa" is rejected before it is saved as a server.
    suspend fun health(): Boolean = try {
        val text = raw("GET", "/health")
        val obj = JestyJson.parseToJsonElement(text).jsonObject
        obj["status"]?.jsonPrimitive?.content == "ok"
    } catch (_: Exception) {
        false
    }

    suspend fun upload(
        method: String,
        path: String,
        token: String,
        fieldName: String,
        fileName: String,
        bytes: ByteArray,
        contentType: String,
        fields: Map<String, String> = emptyMap(),
    ): String = uploadFiles(
        method = method,
        path = path,
        token = token,
        fieldName = fieldName,
        files = listOf(Triple(fileName, bytes, contentType)),
        fields = fields,
    )

    suspend fun uploadFiles(
        method: String,
        path: String,
        token: String,
        fieldName: String,
        files: List<Triple<String, ByteArray, String>>,
        fields: Map<String, String> = emptyMap(),
    ): String {
        val builder = MultipartBody.Builder().setType(MultipartBody.FORM)
        fields.forEach { (name, value) -> builder.addFormDataPart(name, value) }
        files.forEach { (fileName, bytes, contentType) ->
            val safeName = fileName
                .replace("\"", "")
                .replace("\r", "")
                .replace("\n", "")
                .ifBlank { "upload" }
            builder.addFormDataPart(
                fieldName,
                safeName,
                bytes.toRequestBody(contentType.toMediaTypeOrNull()),
            )
        }
        val requestBuilder = Request.Builder()
            .url(baseUrl() + path)
            .header("Authorization", "Bearer $token")
            .method(method.uppercase(), builder.build())
        return withContext(Dispatchers.IO) {
            try {
                client.newCall(requestBuilder.build()).execute().use { response ->
                    val text = response.body?.string().orEmpty()
                    if (!response.isSuccessful) {
                        val message = errorMessage(text)
                        throw ApiException(response.code, message ?: "The server returned an error (${response.code}).")
                    }
                    text
                }
            } catch (error: IOException) {
                throw ApiException(0, error.message ?: "Could not reach the server.")
            }
        }
    }

    suspend fun downloadTo(
        url: String,
        destination: java.io.File,
        onProgress: (Long, Long) -> Unit = { _, _ -> },
    ) {
        val request = Request.Builder().url(url).get().build()
        withContext(Dispatchers.IO) {
            try {
                client.newCall(request).execute().use { response ->
                    if (!response.isSuccessful) {
                        throw ApiException(response.code, "Could not download audio (${response.code}).")
                    }
                    val body = response.body ?: throw ApiException(0, "The download was empty.")
                    val total = body.contentLength()
                    destination.parentFile?.mkdirs()
                    body.byteStream().use { input ->
                        destination.outputStream().use { output ->
                            val buffer = ByteArray(64 * 1024)
                            var written = 0L
                            var read: Int
                            while (input.read(buffer).also { read = it } != -1) {
                                output.write(buffer, 0, read)
                                written += read
                                onProgress(written, total)
                            }
                        }
                    }
                }
            } catch (error: IOException) {
                throw ApiException(0, error.message ?: "Could not download audio.")
            }
        }
    }
}
