package com.jesty.android

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.MediaType.Companion.toMediaType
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
    private val jsonMediaType = "application/json; charset=utf-8".toMediaType()

    fun baseUrl(): String = baseUrlProvider().trim().trimEnd('/')

    suspend fun raw(
        method: String,
        path: String,
        token: String? = null,
        body: String? = null,
    ): String {
        val url = if (path.startsWith("http://") || path.startsWith("https://")) path else baseUrl() + path
        val builder = Request.Builder().url(url)
        if (token != null) {
            builder.header("Authorization", "Bearer $token")
        }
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
                client.newCall(builder.build()).execute().use { response ->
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

    suspend fun send(method: String, path: String, token: String? = null, body: String? = null) {
        raw(method, path, token, body)
    }
}
