package com.remotebroadcast.ui.util

import android.content.Context
import com.remotebroadcast.templateApp
import okhttp3.Request

data class DownloadChannel(val name: String, val url: String)

/** 按设置页选的渠道返回下载地址；没选过就默认 GitHub 直连。 */
fun downloadChannels(url: String): List<DownloadChannel> {
    val prefs = templateApp.getSharedPreferences("settings", Context.MODE_PRIVATE)
    return when (prefs.getString("download_channel", "github")) {
        "ghfast" -> listOf(DownloadChannel("ghfast", "https://ghfast.top/$url"))
        "gh-proxy" -> listOf(DownloadChannel("gh-proxy", "https://gh-proxy.com/$url"))
        "custom" -> {
            val custom = prefs.getString("download_channel_custom", "").orEmpty().trim()
            if (custom.isEmpty()) {
                listOf(DownloadChannel("GitHub 直连", url))
            } else {
                listOf(DownloadChannel("自定义", "${custom.trimEnd('/')}/$url"))
            }
        }
        else -> listOf(DownloadChannel("GitHub 直连", url))
    }
}

/** 下载 APK 到 cache 目录；onProgress 给 0-100，拿不到长度时退回 -1。 */
fun downloadApk(url: String, onProgress: (Int) -> Unit): java.io.File {
    val client = templateApp.okhttpClient.newBuilder().cache(null).build()
    val request = Request.Builder().url(url).header("Cache-Control", "no-store").build()
    val target = java.io.File(templateApp.cacheDir, "update.apk")
    if (target.exists()) target.delete()

    // 记在闭包外面：use 块结束后还要拿它校验文件完整性。
    var expected = -1L
    client.newCall(request).execute().use { response ->
        if (!response.isSuccessful) {
            error("HTTP " + response.code)
        }
        val body = response.body
        val total = body.contentLength()
        expected = total
        body.byteStream().use { input ->
            target.outputStream().use { output ->
                val buffer = ByteArray(64 * 1024)
                var written = 0L
                while (true) {
                    val read = input.read(buffer)
                    if (read <= 0) break
                    output.write(buffer, 0, read)
                    written += read
                    if (total > 0) {
                        onProgress(((written * 100) / total).toInt().coerceIn(0, 100))
                    } else {
                        onProgress(-1)
                    }
                }
            }
        }
    }
    if (expected > 0 && target.length() != expected) {
        target.delete()
        error("文件不完整")
    }
    return target
}

/** 系统里允许这个应用安装未知来源了没有。 */
fun canInstallPackages(): Boolean =
    templateApp.packageManager.canRequestPackageInstalls()

/** 跳系统的「安装未知应用」开关，回来再看一次。 */
fun openInstallPermissionSettings() {
    val intent = android.content.Intent(
        android.provider.Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,
        android.net.Uri.parse("package:" + templateApp.packageName),
    ).addFlags(android.content.Intent.FLAG_ACTIVITY_NEW_TASK)
    runCatching { templateApp.startActivity(intent) }
}

/** 用 FileProvider 把 APK 交给系统安装器；直接 file:// 在 7.0 之后会被拦。 */
fun installApk(file: java.io.File) {
    val uri = androidx.core.content.FileProvider.getUriForFile(
        templateApp,
        templateApp.packageName + ".fileprovider",
        file,
    )
    val intent = android.content.Intent(android.content.Intent.ACTION_VIEW).apply {
        setDataAndType(uri, "application/vnd.android.package-archive")
        addFlags(
            android.content.Intent.FLAG_GRANT_READ_URI_PERMISSION or
                android.content.Intent.FLAG_ACTIVITY_NEW_TASK,
        )
    }
    templateApp.startActivity(intent)
}

fun checkNewVersion(): LatestVersionInfo {
    if (!isNetworkAvailable(templateApp)) return LatestVersionInfo()
    val url = "https://api.github.com/repos/Jihao0318/ClassIsland-ClassKit/releases/latest"
    // default null value if failed
    val defaultValue = LatestVersionInfo()
    runCatching {
        templateApp.okhttpClient.newBuilder().cache(null).build()
            .newCall(Request.Builder().url(url).header("Cache-Control", "no-store").build()).execute()
            .use { response ->
                if (!response.isSuccessful) {
                    return defaultValue
                }
                val body = response.body.string()
                val json = org.json.JSONObject(body)
                val changelog = json.optString("body")

                val assets = json.getJSONArray("assets")
                for (i in 0 until assets.length()) {
                    val asset = assets.getJSONObject(i)
                    val name = asset.getString("name")
                    if (!name.endsWith(".apk")) {
                        continue
                    }

                    val regex = Regex("v(.+?)_(\\d+)")
                    val matchResult = regex.find(name) ?: continue
                    val versionCode = matchResult.groupValues[2].toInt()
                    val downloadUrl = asset.getString("browser_download_url")

                    return LatestVersionInfo(
                        versionCode,
                        downloadUrl,
                        changelog
                    )
                }

            }
    }
    return defaultValue
}
