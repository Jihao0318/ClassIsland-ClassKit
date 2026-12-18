package com.remotebroadcast.ui.viewmodel

import android.content.Context
import android.content.SharedPreferences
import androidx.lifecycle.SavedStateHandle
import androidx.lifecycle.ViewModel
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import androidx.lifecycle.viewModelScope
import com.remotebroadcast.data.remote.BroadcastApi
import com.remotebroadcast.data.remote.BroadcastFailure
import com.remotebroadcast.data.remote.BroadcastOutcome
import com.remotebroadcast.data.repository.SettingsRepository
import com.remotebroadcast.data.repository.SettingsRepositoryImpl
import com.remotebroadcast.templateApp
import com.remotebroadcast.ui.theme.ThemeController

class MainActivityViewModel(
    savedStateHandle: SavedStateHandle,
) : ViewModel() {

    private val prefs = templateApp.getSharedPreferences("settings", Context.MODE_PRIVATE)
    private val settingRepo: SettingsRepository = SettingsRepositoryImpl()
    private val mainPageState = MainPageState(savedStateHandle)
    private val listener = SharedPreferences.OnSharedPreferenceChangeListener { _, key ->
        if (key == null || key in observedKeys) {
            // 重读设置别把已经查到的权限结果冲掉。
            _uiState.value = readUiState().copy(leaveAllowed = _uiState.value.leaveAllowed)
        }
        // 只有会改变 Token 身份的键才值得重查权限。
        if (key == null || key == "broadcast_url" || key == "broadcast_token" || key == "broadcast_setup_done") {
            refreshLeavePermission()
        }
    }

    private val _uiState = MutableStateFlow(readUiState())
    val uiState: StateFlow<MainActivityUiState> = _uiState.asStateFlow()
    val selectedMainPage: StateFlow<String> = mainPageState.selectedPage

    init {
        prefs.registerOnSharedPreferenceChangeListener(listener)
        refreshLeavePermission()
    }

    /**
     * 请假入口要不要出现，只看这条 Token 有没有考勤权限。
     * 没查回来之前保持 null（不显示）；网络失败时放行，免得离线就再也找不到这个功能。
     */
    fun refreshLeavePermission() {
        val baseUrl = settingRepo.broadcastUrl
        val token = settingRepo.broadcastToken
        if (baseUrl.isBlank()) {
            setLeaveAllowed(false)
            return
        }
        viewModelScope.launch {
            val outcome = withContext(Dispatchers.IO) { BroadcastApi.permissions(baseUrl, token) }
            setLeaveAllowed(
                when (outcome) {
                    is BroadcastOutcome.Success -> outcome.value.leave
                    is BroadcastOutcome.Failed ->
                        outcome.failure != BroadcastFailure.UNAUTHORIZED
                },
            )
        }
    }

    private fun setLeaveAllowed(allowed: Boolean) {
        if (_uiState.value.leaveAllowed == allowed) return
        _uiState.value = _uiState.value.copy(leaveAllowed = allowed)
    }

    override fun onCleared() {
        prefs.unregisterOnSharedPreferenceChangeListener(listener)
    }

    fun setSelectedMainPage(page: String) {
        mainPageState.updateSelectedPage(page)
    }

    /** 首次向导完成后直接落到喊话页，省得用户还要自己往右划。 */
    fun completeOnboarding(url: String, token: String) {
        settingRepo.broadcastUrl = url
        settingRepo.broadcastToken = token
        settingRepo.broadcastSetupDone = true
        mainPageState.updateSelectedPage("Broadcast")
    }

    fun skipOnboarding() {
        settingRepo.broadcastSetupDone = true
    }

    private fun readUiState(): MainActivityUiState {
        return MainActivityUiState(
            appSettings = ThemeController.getAppSettings(templateApp),
            pageScale = settingRepo.pageScale,
            enableBlur = settingRepo.enableBlur,
            enableFloatingBottomBar = settingRepo.enableFloatingBottomBar,
            enableFloatingBottomBarBlur = settingRepo.enableFloatingBottomBarBlur,
            enableSwipeDismiss = settingRepo.enableSwipeDismiss,
            pagerInterceptionMode = settingRepo.pagerInterceptionMode,
            onboardingDone = settingRepo.broadcastSetupDone,
        )
    }

    private companion object {
        val observedKeys = setOf(
            "color_mode",
            "key_color",
            "color_style",
            "color_spec",
            "page_scale",
            "enable_blur",
            "enable_floating_bottom_bar",
            "enable_floating_bottom_bar_blur",
            "enable_swipe_dismiss",
            "pager_interception_mode",
            "broadcast_setup_done",
        )
    }
}

private const val SELECTED_MAIN_PAGE_KEY = "selected_main_page"

/**
 * 选中的是哪个页面，存的是页面名不是下标：
 * 请假页会因为权限消失，下标一变指错页。
 */
private class MainPageState(
    private val savedStateHandle: SavedStateHandle,
) {
    init {
        // 老版本存的是下标，读出来就当没存过。
        savedStateHandle.get<Int>(SELECTED_MAIN_PAGE_KEY)?.let {
            savedStateHandle.remove<Int>(SELECTED_MAIN_PAGE_KEY)
        }
        if (savedStateHandle.get<String>(SELECTED_MAIN_PAGE_KEY) == null) {
            savedStateHandle[SELECTED_MAIN_PAGE_KEY] = DEFAULT_PAGE
        }
    }

    val selectedPage: StateFlow<String> =
        savedStateHandle.getStateFlow(SELECTED_MAIN_PAGE_KEY, DEFAULT_PAGE)

    fun updateSelectedPage(page: String) {
        savedStateHandle[SELECTED_MAIN_PAGE_KEY] = page
    }

    companion object {
        const val DEFAULT_PAGE = "Home"
    }
}
