package com.remotebroadcast.data.remote

import com.remotebroadcast.templateApp
import okhttp3.HttpUrl
import okhttp3.HttpUrl.Companion.toHttpUrl
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import okhttp3.Response
import java.io.IOException

private val JSON_MEDIA_TYPE = "application/json; charset=utf-8".toMediaType()

private const val ENDPOINT_HEALTH = "health"
private const val ENDPOINT_PERMISSIONS = "permissions"
private const val ENDPOINT_SPEAK = "speak"
private const val ENDPOINT_SNAPSHOT = "snapshot"
private const val ENDPOINT_LEAVE = "leave"

enum class BroadcastFailure {
    INVALID_URL,
    UNAUTHORIZED,
    CAMERA_UNAVAILABLE,
    NOT_FOUND,
    SERVER_ERROR,
    NETWORK,
}

sealed interface BroadcastOutcome<out T> {
    data class Success<T>(val value: T) : BroadcastOutcome<T>
    data class Failed(
        val failure: BroadcastFailure,
        val httpCode: Int? = null,
        val serverMessage: String? = null,
    ) : BroadcastOutcome<Nothing>
}

class SnapshotFrame(val jpeg: ByteArray, val capturedAtMillis: Long)

/** 一条请假：一个人一天。period 是 full/am/pm，reason 是 sick/personal，允许为空。 */
data class LeaveItem(
    val name: String,
    val date: String,
    val period: String,
    val reason: String,
)

/** 这条 Token 能做什么；/permissions 不要求任何权限，Token 有效就回 200。 */
data class Permissions(
    val name: String = "",
    val notify: Boolean = true,
    val speak: Boolean = true,
    val snapshot: Boolean = true,
    val leave: Boolean = true,
) {
    val canBroadcast: Boolean
        get() = notify || speak
}

object BroadcastApi {

    const val MIN_REPEAT = 1
    const val MAX_REPEAT = 5

    /** Blank input is invalid: the app ships with no server, the user has to enter one. */
    fun normalizeBaseUrl(raw: String): NormalizedUrl {
        val trimmed = raw.trim()
        val candidate = when {
            trimmed.isEmpty() -> return NormalizedUrl("", isValid = false, isCleartext = false)
            trimmed.startsWith("http://") || trimmed.startsWith("https://") -> trimmed
            trimmed.contains("://") -> return NormalizedUrl(trimmed, isValid = false, isCleartext = false)
            else -> "https://$trimmed"
        }
        val url = candidate.runCatching { toHttpUrl() }.getOrNull()
            ?: return NormalizedUrl(candidate, isValid = false, isCleartext = false)
        if (url.host.isBlank()) return NormalizedUrl(candidate, isValid = false, isCleartext = url.scheme == "http")
        return NormalizedUrl(
            url = url.toString().trimEnd('/'),
            isValid = true,
            isCleartext = url.scheme == "http",
        )
    }

    data class NormalizedUrl(val url: String, val isValid: Boolean, val isCleartext: Boolean)

    fun endpointUrl(baseUrl: String, endpoint: String): HttpUrl? {
        val normalized = normalizeBaseUrl(baseUrl)
        if (!normalized.isValid) return null
        return normalized.url.toHttpUrl().newBuilder()
            .addPathSegment(endpoint)
            .build()
    }

    /** An unconfigured server sends no token at all; an empty header would be rejected as a wrong one. */
    fun withToken(builder: Request.Builder, token: String): Request.Builder =
        if (token.isBlank()) builder else builder.header("X-Token", token)

    fun speakBody(text: String, repeat: Int, mode: String? = null): String {
        val clamped = repeat.coerceIn(MIN_REPEAT, MAX_REPEAT)
        val base = "{\"text\":${jsonString(text)},\"repeat\":$clamped"
        return if (mode == null) "$base}" else "$base,\"mode\":\"$mode\"}"
    }

    private fun jsonString(value: String): String {
        val builder = StringBuilder(value.length + 2)
        builder.append('"')
        value.forEach { char ->
            when (char) {
                '\\' -> builder.append("\\\\")
                '"' -> builder.append("\\\"")
                '\n' -> builder.append("\\n")
                '\r' -> builder.append("\\r")
                '\t' -> builder.append("\\t")
                else -> if (char.code < 0x20) builder.append("\\u").append(char.code.toString(16).padStart(4, '0'))
                else builder.append(char)
            }
        }
        builder.append('"')
        return builder.toString()
    }

    fun classifyFailure(httpCode: Int): BroadcastFailure = when (httpCode) {
        401, 403 -> BroadcastFailure.UNAUTHORIZED
        404 -> BroadcastFailure.NOT_FOUND
        503 -> BroadcastFailure.CAMERA_UNAVAILABLE
        else -> BroadcastFailure.SERVER_ERROR
    }

    fun serverErrorOf(body: String?): String? {
        if (body.isNullOrBlank()) return null
        return unescapeJsonString(JSON_ERROR.find(body)?.groupValues?.getOrNull(1))
    }

    fun serviceNameOf(body: String): String =
        unescapeJsonString(JSON_NAME.find(body)?.groupValues?.getOrNull(1)).orEmpty()

    private fun unescapeJsonString(raw: String?): String? = raw
        ?.replace("\\\"", "\"")
        ?.replace("\\\\", "\\")
        ?.takeIf { it.isNotBlank() }

    private val JSON_ERROR = Regex("\"error\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"")
    private val JSON_NAME = Regex("\"name\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"")

    fun health(baseUrl: String, token: String): BroadcastOutcome<String> =
        get(ENDPOINT_HEALTH, baseUrl, token) { response ->
            response.body.string().let(::serviceNameOf)
        }

    fun permissions(baseUrl: String, token: String): BroadcastOutcome<Permissions> =
        get(ENDPOINT_PERMISSIONS, baseUrl, token) { response ->
            val json = org.json.JSONObject(response.body.string())
            Permissions(
                name = json.optString("name"),
                notify = json.optBoolean("notify", true),
                speak = json.optBoolean("speak", true),
                snapshot = json.optBoolean("snapshot", true),
                leave = json.optBoolean("leave", true),
            )
        }

    fun snapshot(baseUrl: String, token: String): BroadcastOutcome<SnapshotFrame> =
        get(ENDPOINT_SNAPSHOT, baseUrl, token) { response ->
            SnapshotFrame(response.body.bytes(), System.currentTimeMillis())
        }

    private inline fun <T> get(
        endpoint: String,
        baseUrl: String,
        token: String,
        query: List<Pair<String, String>> = emptyList(),
        read: (Response) -> T,
    ): BroadcastOutcome<T> {
        val base = endpointUrl(baseUrl, endpoint) ?: return BroadcastOutcome.Failed(BroadcastFailure.INVALID_URL)
        val url = if (query.isEmpty()) base else base.newBuilder()
            .apply { query.forEach { (key, value) -> addQueryParameter(key, value) } }
            .build()
        val request = withToken(
            Request.Builder().url(url).header("Cache-Control", "no-store"),
            token,
        ).build()
        return execute(request, uncachedClient()) { response ->
            if (!response.isSuccessful) {
                failedFrom(response)
            } else {
                BroadcastOutcome.Success(read(response))
            }
        }
    }

    /** The shared client caches GET responses on disk; a stale classroom frame must never be served. */
    private fun uncachedClient(): OkHttpClient =
        templateApp.okhttpClient.newBuilder().cache(null).build()

    // ---------- 请假 ----------

    /** GET /leave 的查询串：两个日期都是 yyyy-MM-dd。 */
    fun leaveQuery(from: String, to: String): String = "from=$from&to=$to"

    /** POST /leave 的请求体。names 去重、去空白。 */
    fun addLeaveBody(
        names: List<String>,
        dates: List<String>,
        period: String,
        reason: String,
    ): String {
        val cleanNames = names.map { it.trim() }.filter { it.isNotEmpty() }.distinct()
        val namesJson = cleanNames.joinToString(",") { jsonString(it) }
        val datesJson = dates.joinToString(",") { jsonString(it) }
        return "{\"names\":[$namesJson],\"dates\":[$datesJson]," +
            "\"period\":\"$period\",\"reason\":\"$reason\"}"
    }

    /** DELETE /leave 的请求体。 */
    fun removeLeaveBody(name: String, date: String): String =
        "{\"name\":${jsonString(name)},\"date\":${jsonString(date)}}"

    /**
     * 请假接口没有摄像头这回事：服务端 503 是「插件正在启动/停止」，
     * 通用映射会把它说成「取景未开启」，这里降级成普通服务错误。
     */
    private fun <T> BroadcastOutcome<T>.asLeaveOutcome(): BroadcastOutcome<T> = when (this) {
        is BroadcastOutcome.Failed -> if (failure == BroadcastFailure.CAMERA_UNAVAILABLE) {
            BroadcastOutcome.Failed(BroadcastFailure.SERVER_ERROR, httpCode, serverMessage)
        } else {
            this
        }
        is BroadcastOutcome.Success -> this
    }

    fun getLeave(
        baseUrl: String,
        token: String,
        from: String,
        to: String,
    ): BroadcastOutcome<List<LeaveItem>> =
        get(ENDPOINT_LEAVE, baseUrl, token, listOf("from" to from, "to" to to)) { response ->
            val items = org.json.JSONObject(response.body.string()).optJSONArray("items")
            buildList {
                for (index in 0 until (items?.length() ?: 0)) {
                    val item = items?.optJSONObject(index) ?: continue
                    add(
                        LeaveItem(
                            name = item.optString("name"),
                            date = item.optString("date"),
                            period = item.optString("period", "full"),
                            reason = item.optString("reason"),
                        ),
                    )
                }
            }
        }.asLeaveOutcome()

    fun addLeave(
        baseUrl: String,
        token: String,
        names: List<String>,
        dates: List<String>,
        period: String,
        reason: String,
    ): BroadcastOutcome<Int> =
        send(ENDPOINT_LEAVE, baseUrl, token, addLeaveBody(names, dates, period, reason)) { body ->
            org.json.JSONObject(body).optInt("count", 0)
        }.asLeaveOutcome()

    fun removeLeave(baseUrl: String, token: String, name: String, date: String): BroadcastOutcome<Unit> =
        send(ENDPOINT_LEAVE, baseUrl, token, removeLeaveBody(name, date), delete = true) { }
            .asLeaveOutcome()

    /** POST / DELETE 共用：拼地址、带 Token、把 2xx 的正文交给 read。 */
    private inline fun <T> send(
        endpoint: String,
        baseUrl: String,
        token: String,
        body: String,
        delete: Boolean = false,
        read: (String) -> T,
    ): BroadcastOutcome<T> {
        val url = endpointUrl(baseUrl, endpoint) ?: return BroadcastOutcome.Failed(BroadcastFailure.INVALID_URL)
        val payload = body.toRequestBody(JSON_MEDIA_TYPE)
        val builder = Request.Builder()
            .url(url)
            .header("Cache-Control", "no-store")
            .apply { if (delete) delete(payload) else post(payload) }
        val request = withToken(builder, token).build()
        return execute(request) { response ->
            if (!response.isSuccessful) {
                failedFrom(response)
            } else {
                BroadcastOutcome.Success(read(runCatching { response.body.string() }.getOrDefault("")))
            }
        }
    }
    fun speak(baseUrl: String, token: String, text: String, repeat: Int, mode: String? = null): BroadcastOutcome<Int> {
        val trimmed = text.trim()
        if (trimmed.isEmpty()) return BroadcastOutcome.Failed(BroadcastFailure.INVALID_URL)
        val url = endpointUrl(baseUrl, ENDPOINT_SPEAK) ?: return BroadcastOutcome.Failed(BroadcastFailure.INVALID_URL)
        val request = withToken(
            Request.Builder()
                .url(url)
                .header("Cache-Control", "no-store")
                .post(speakBody(trimmed, repeat, mode).toRequestBody(JSON_MEDIA_TYPE)),
            token,
        ).build()
        val clamped = repeat.coerceIn(MIN_REPEAT, MAX_REPEAT)
        return execute(request) { response ->
            if (!response.isSuccessful) {
                failedFrom(response)
            } else {
                BroadcastOutcome.Success(clamped)
            }
        }
    }

    private inline fun <T> execute(
        request: Request,
        client: OkHttpClient = templateApp.okhttpClient,
        handle: (Response) -> BroadcastOutcome<T>,
    ): BroadcastOutcome<T> =
        try {
            client.newCall(request).execute().use(handle)
        } catch (exception: IOException) {
            BroadcastOutcome.Failed(BroadcastFailure.NETWORK, serverMessage = exception.message)
        }

    private fun failedFrom(response: Response): BroadcastOutcome.Failed =
        BroadcastOutcome.Failed(
            failure = classifyFailure(response.code),
            httpCode = response.code,
            serverMessage = serverErrorOf(runCatching { response.body.string() }.getOrNull()),
        )
}
