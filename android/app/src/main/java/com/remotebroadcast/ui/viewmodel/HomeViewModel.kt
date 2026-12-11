package com.remotebroadcast.ui.viewmodel

import android.content.Context
import android.os.Build
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import com.remotebroadcast.templateApp
import com.remotebroadcast.ui.screen.home.HomeUiState
import com.remotebroadcast.ui.screen.home.SystemInfo
import com.remotebroadcast.ui.screen.home.getAppVersion
import com.remotebroadcast.ui.util.LatestVersionInfo
import com.remotebroadcast.ui.screen.home.UpdateState
import com.remotebroadcast.ui.util.canInstallPackages
import com.remotebroadcast.ui.util.checkNewVersion
import com.remotebroadcast.ui.util.downloadApk
import com.remotebroadcast.ui.util.pickFastestChannel
import com.remotebroadcast.ui.util.installApk
import com.remotebroadcast.ui.util.openInstallPermissionSettings
import com.remotebroadcast.ui.util.resolveDeviceName

class HomeViewModel : ViewModel() {

    private val _uiState = MutableStateFlow(buildState())
    val uiState: StateFlow<HomeUiState> = _uiState.asStateFlow()
    private var refreshJob: Job? = null

    fun refresh() {
        refreshJob?.cancel()
        refreshJob = viewModelScope.launch {
            val baseState = withContext(Dispatchers.IO) { buildState() }
            // 别把正在下载/已下好的更新状态冲掉——用户去系统设置授权回来时全靠它。
            _uiState.update {
                baseState.copy(
                    updateState = it.updateState,
                    latestVersionInfo = it.latestVersionInfo,
                )
            }
            if (baseState.checkUpdateEnabled) {
                val latestVersionInfo = withContext(Dispatchers.IO) { checkNewVersion() }
                _uiState.update { it.copy(latestVersionInfo = latestVersionInfo) }
            }
        }
    }

    /** 点「更新」：按渠道地址下到 cache，进度写回状态。 */
    fun dismissUpdateState() {
        if (_uiState.value.updateState !is UpdateState.Downloading) {
            _uiState.update { it.copy(updateState = UpdateState.Idle) }
        }
    }

    fun downloadUpdate() {
        val info = _uiState.value.latestVersionInfo
        if (info.downloadUrl.isBlank()) return
        if (_uiState.value.updateState is UpdateState.Downloading) return

        _uiState.update { it.copy(updateState = UpdateState.Downloading(0)) }
        viewModelScope.launch {
            val result = withContext(Dispatchers.IO) {
                runCatching {
                    // 三条线路并发试，谁先应答就用谁。
                    val channel = pickFastestChannel(info.downloadUrl)
                    downloadApk(channel.url) { percent ->
                        _uiState.update { it.copy(updateState = UpdateState.Downloading(percent)) }
                    }
                }
            }
            _uiState.update {
                result.fold(
                    onSuccess = { file -> it.copy(updateState = UpdateState.Ready(file)) },
                    onFailure = { error ->
                        it.copy(updateState = UpdateState.Failed(error.message ?: "下载失败"))
                    },
                )
            }
        }
    }

    /** 没给「安装未知应用」权限就先跳系统设置，给了就直接拉起安装器。 */
    fun installUpdate() {
        val ready = _uiState.value.updateState as? UpdateState.Ready ?: return
        if (!canInstallPackages()) {
            openInstallPermissionSettings()
            _uiState.update { it.copy(updateState = UpdateState.NeedsPermission) }
            return
        }
        runCatching { installApk(ready.file) }
            .onFailure { _uiState.update { state -> state.copy(updateState = UpdateState.Failed(it.message ?: "无法启动安装")) } }
    }

    /** 从系统设置回来后再看一眼权限，够了就直接装。 */
    fun resumeAfterPermission() {
        if (canInstallPackages() && _uiState.value.updateState is UpdateState.NeedsPermission) {
            installUpdate()
        }
    }

    fun openInstallPermission() = openInstallPermissionSettings()

    private fun buildState(): HomeUiState {
        val appVersion = getAppVersion(templateApp)

        return HomeUiState(
            checkUpdateEnabled = templateApp.getSharedPreferences("settings", Context.MODE_PRIVATE)
                .getBoolean("check_update", true),
            latestVersionInfo = LatestVersionInfo(),
            currentAppVersionCode = appVersion.versionCode,
            systemInfo = SystemInfo(
                appVersion = "${appVersion.versionName} (${appVersion.versionCode})",
                deviceModel = resolveDeviceName(),
                androidVersion = "${Build.VERSION.RELEASE} (API ${Build.VERSION.SDK_INT})",
            ),
        )
    }
}
