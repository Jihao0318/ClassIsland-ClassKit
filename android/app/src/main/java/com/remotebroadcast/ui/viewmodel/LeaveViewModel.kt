package com.remotebroadcast.ui.viewmodel

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.remotebroadcast.data.remote.BroadcastApi
import com.remotebroadcast.data.remote.BroadcastOutcome
import com.remotebroadcast.data.remote.LeaveItem
import com.remotebroadcast.data.repository.SettingsRepository
import com.remotebroadcast.data.repository.SettingsRepositoryImpl
import com.remotebroadcast.ui.screen.leave.LeaveLoadStatus
import com.remotebroadcast.ui.screen.leave.LeaveSubmitStatus
import com.remotebroadcast.ui.screen.leave.LeaveUiState
import com.remotebroadcast.ui.screen.leave.weekDates
import com.remotebroadcast.ui.screen.leave.toIsoDate
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

class LeaveViewModel(
    private val repo: SettingsRepository = SettingsRepositoryImpl(),
) : ViewModel() {

    private val _uiState = MutableStateFlow(
        LeaveUiState(
            baseUrl = repo.broadcastUrl,
            token = repo.broadcastToken,
        ).withTodaySelected(),
    )
    val uiState: StateFlow<LeaveUiState> = _uiState.asStateFlow()

    /** 表单默认勾上今天，省得每次都要点一下。 */
    private fun LeaveUiState.withTodaySelected(): LeaveUiState =
        if (draftDays.isEmpty()) copy(draftDays = setOf(today.dayOfWeek.value - 1)) else this

    private var loadJob: Job? = null
    private var submitJob: Job? = null
    private var statusJob: Job? = null

    /** 切到这一页时调用：重新读服务器配置，再拉一次数据。 */
    fun refresh() {
        val baseUrl = repo.broadcastUrl
        val token = repo.broadcastToken
        _uiState.update {
            it.copy(baseUrl = baseUrl, token = token, today = java.time.LocalDate.now())
                .withTodaySelected()
        }
        if (baseUrl.isBlank()) return
        checkPermission()
        load()
    }

    /** 权限只在这条 Token 上问一次；没权限就整块不显示，而不是点进去吃 403。 */
    private fun checkPermission() {
        val state = _uiState.value
        viewModelScope.launch {
            val outcome = withContext(Dispatchers.IO) {
                BroadcastApi.permissions(state.baseUrl, state.token)
            }
            when (outcome) {
                is BroadcastOutcome.Success ->
                    _uiState.update { it.copy(hasPermission = outcome.value.leave) }
                is BroadcastOutcome.Failed ->
                    // 401/403 是明确没权限；网络问题就别把表单藏起来。
                    if (outcome.failure == com.remotebroadcast.data.remote.BroadcastFailure.UNAUTHORIZED) {
                        _uiState.update { it.copy(hasPermission = false) }
                    }
            }
        }
    }

    fun load() {
        val state = _uiState.value
        if (state.baseUrl.isBlank()) return
        // 切周会立刻再调一次：把上一次掐掉，别让它用旧数据配新标题。
        loadJob?.cancel()

        val week = weekDates(state.weekOffset, state.today)
        // 今天以前的记录不再有意义，本周就只从今天开始取。
        val from = if (state.weekOffset == 0) state.today else week.first()
        _uiState.update { it.copy(loadStatus = LeaveLoadStatus.Loading) }
        loadJob = viewModelScope.launch {
            val outcome = withContext(Dispatchers.IO) {
                BroadcastApi.getLeave(
                    baseUrl = state.baseUrl,
                    token = state.token,
                    from = from.toIsoDate(),
                    to = week.last().toIsoDate(),
                )
            }
            _uiState.update {
                when (outcome) {
                    is BroadcastOutcome.Success -> it.copy(
                        items = outcome.value,
                        loadStatus = LeaveLoadStatus.Ready,
                    )
                    is BroadcastOutcome.Failed -> it.copy(
                        loadStatus = LeaveLoadStatus.Failed(outcome.failure, outcome.serverMessage),
                    )
                }
            }
        }
    }

    fun setWeek(offset: Int) {
        if (_uiState.value.weekOffset == offset) return
        _uiState.update { it.copy(weekOffset = offset, draftDays = emptySet()) }
        load()
    }

    fun openForm() = _uiState.update { it.copy(formOpen = true).withTodaySelected() }

    fun closeForm() = _uiState.update {
        it.copy(formOpen = false, names = emptyList(), draftDays = emptySet())
    }

    /** 输入框里一次可以填好几个名字，空格、逗号、顿号都当分隔符。 */
    fun addNames(raw: String) {
        val parsed = raw.split(' ', ',', '，', '、', '\t')
            .map { it.trim() }
            .filter { it.isNotEmpty() }
        if (parsed.isEmpty()) return
        _uiState.update { it.copy(names = (it.names + parsed).distinct()) }
    }

    fun removeName(name: String) = _uiState.update { it.copy(names = it.names - name) }

    fun toggleDay(index: Int) = _uiState.update {
        val next = if (it.draftDays.contains(index)) it.draftDays - index else it.draftDays + index
        it.copy(draftDays = next)
    }

    fun setPeriod(period: String) = _uiState.update { it.copy(draftPeriod = period) }

    fun setReason(reason: String) = _uiState.update { it.copy(draftReason = reason) }

    fun submit() {
        val state = _uiState.value
        if (submitJob?.isActive == true) return

        // 名字没确认、日期没选：给一句提示，不能像以前那样点了毫无反应。
        if (!state.draftValid) {
            _uiState.update { it.copy(submitStatus = LeaveSubmitStatus.Incomplete) }
            clearStatusLater()
            return
        }

        val dates = state.selectedDates.map { it.toIsoDate() }
        _uiState.update { it.copy(submitStatus = LeaveSubmitStatus.Sending) }
        submitJob = viewModelScope.launch {
            val outcome = withContext(Dispatchers.IO) {
                BroadcastApi.addLeave(
                    baseUrl = state.baseUrl,
                    token = state.token,
                    names = state.names,
                    dates = dates,
                    period = state.draftPeriod,
                    reason = state.draftReason,
                )
            }
            when (outcome) {
                is BroadcastOutcome.Success -> {
                    _uiState.update {
                        it.copy(
                            submitStatus = LeaveSubmitStatus.Done(outcome.value),
                            formOpen = false,
                            names = emptyList(),
                            draftDays = emptySet(),
                        )
                    }
                    clearStatusLater()
                    load()
                }
                is BroadcastOutcome.Failed -> {
                    _uiState.update {
                        it.copy(submitStatus = LeaveSubmitStatus.Failed(outcome.failure, outcome.serverMessage))
                    }
                    clearStatusLater()
                }
            }
        }
    }

    fun remove(item: LeaveItem) {
        val state = _uiState.value
        viewModelScope.launch {
            val outcome = withContext(Dispatchers.IO) {
                BroadcastApi.removeLeave(state.baseUrl, state.token, item.name, item.date)
            }
            when (outcome) {
                is BroadcastOutcome.Success -> load()
                is BroadcastOutcome.Failed -> {
                    _uiState.update {
                        it.copy(submitStatus = LeaveSubmitStatus.Failed(outcome.failure, outcome.serverMessage))
                    }
                    clearStatusLater()
                }
            }
        }
    }

    /** 顶部状态条留几秒就走，别一直挂着。 */
    private fun clearStatusLater() {
        statusJob?.cancel()
        statusJob = viewModelScope.launch {
            delay(3000)
            _uiState.update { it.copy(submitStatus = LeaveSubmitStatus.Idle) }
        }
    }
}
