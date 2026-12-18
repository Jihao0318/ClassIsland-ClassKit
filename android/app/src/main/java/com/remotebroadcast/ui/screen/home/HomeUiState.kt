package com.remotebroadcast.ui.screen.home

import androidx.compose.runtime.Immutable
import com.remotebroadcast.ui.util.LatestVersionInfo

/** 应用内更新：下载到哪一步了。 */
sealed interface UpdateState {
    data object Idle : UpdateState
    data class Downloading(val percent: Int) : UpdateState
    data class Ready(val file: java.io.File) : UpdateState
    data object NeedsPermission : UpdateState
    data class Failed(val message: String) : UpdateState
}

@Immutable
data class HomeUiState(
    val checkUpdateEnabled: Boolean,
    val latestVersionInfo: LatestVersionInfo,
    val currentAppVersionCode: Long,
    val systemInfo: SystemInfo,
    val updateState: UpdateState = UpdateState.Idle,
) {
    val hasUpdate: Boolean
        get() = latestVersionInfo.versionCode > currentAppVersionCode
}

@Immutable
data class HomeActions(
    val onServerStatusRefresh: () -> Unit,
    val onGoBroadcast: () -> Unit,
    val onOpenUrl: (String) -> Unit,
    val onDownloadUpdate: () -> Unit = {},
    val onInstallUpdate: () -> Unit = {},
    val onOpenInstallPermission: () -> Unit = {},
)
