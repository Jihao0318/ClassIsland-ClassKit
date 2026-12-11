package com.remotebroadcast.ui.screen.leave

import androidx.compose.runtime.Immutable
import com.remotebroadcast.data.remote.BroadcastFailure
import com.remotebroadcast.data.remote.LeaveItem
import java.time.DayOfWeek
import java.time.LocalDate
import java.time.format.DateTimeFormatter

/** 请假时段，和服务端一致。 */
object LeavePeriod {
    const val FULL = "full"
    const val AM = "am"
    const val PM = "pm"
}

/** 请假原因，和服务端一致。 */
object LeaveReason {
    const val SICK = "sick"
    const val PERSONAL = "personal"
}

private val ISO_DATE: DateTimeFormatter = DateTimeFormatter.ISO_LOCAL_DATE

fun LocalDate.toIsoDate(): String = format(ISO_DATE)

/** 本周一（周一为一周之首）。 */
fun mondayOf(date: LocalDate): LocalDate =
    date.minusDays(((date.dayOfWeek.value + 6) % 7).toLong())

/** offset 周之后那一周的 7 天，周一开头。 */
fun weekDates(offset: Int, today: LocalDate = LocalDate.now()): List<LocalDate> {
    val monday = mondayOf(today).plusWeeks(offset.toLong())
    return (0..6).map { monday.plusDays(it.toLong()) }
}

@Immutable
data class LeaveDay(
    val date: LocalDate,
    val isToday: Boolean,
    val items: List<LeaveItem>,
)

sealed interface LeaveLoadStatus {
    data object Idle : LeaveLoadStatus
    data object Loading : LeaveLoadStatus
    data object Ready : LeaveLoadStatus
    data class Failed(
        val failure: BroadcastFailure,
        val serverMessage: String? = null,
    ) : LeaveLoadStatus
}

sealed interface LeaveSubmitStatus {
    data object Idle : LeaveSubmitStatus
    data object Sending : LeaveSubmitStatus
    /** 名字或日期没填，点登记时给一句提示，别静默失败。 */
    data object Incomplete : LeaveSubmitStatus
    data class Done(val count: Int) : LeaveSubmitStatus
    data class Failed(
        val failure: BroadcastFailure,
        val serverMessage: String? = null,
    ) : LeaveSubmitStatus
}

@Immutable
data class LeaveUiState(
    val baseUrl: String = "",
    val token: String = "",
    val hasPermission: Boolean = true,
    val weekOffset: Int = 0,
    val items: List<LeaveItem> = emptyList(),
    val loadStatus: LeaveLoadStatus = LeaveLoadStatus.Idle,
    val submitStatus: LeaveSubmitStatus = LeaveSubmitStatus.Idle,
    val formOpen: Boolean = true,
    val names: List<String> = emptyList(),
    val draftDays: Set<Int> = emptySet(),
    val draftPeriod: String = LeavePeriod.FULL,
    val draftReason: String = LeaveReason.SICK,
    val today: LocalDate = LocalDate.now(),
) {
    /** 还没配服务器地址：页面只显示一句去设置。 */
    val showGuide: Boolean get() = baseUrl.isBlank()

    val canEdit: Boolean get() = !showGuide && hasPermission

    val loading: Boolean get() = loadStatus is LeaveLoadStatus.Loading

    /** 有记录的那几天，按日期升序。 */
    val days: List<LeaveDay>
        get() {
            val byDate = items.groupBy { it.date }
            return weekDates(weekOffset, today)
                // 过去的日子翻它没意义，只留今天及以后。
                .filter { !it.isBefore(today) }
                .mapNotNull { date ->
                val dayItems = byDate[date.toIsoDate()].orEmpty()
                if (dayItems.isEmpty()) {
                    null
                } else {
                    LeaveDay(
                        date = date,
                        isToday = date == today,
                        items = dayItems.sortedBy { it.name },
                    )
                }
            }
        }

    val isEmpty: Boolean get() = days.isEmpty()

    val draftValid: Boolean get() = names.isNotEmpty() && draftDays.isNotEmpty()

    val selectedDates: List<LocalDate>
        get() = draftDays.sorted().map { weekDates(weekOffset, today)[it] }
}

/** 页面把 ViewModel 的方法塞进来，视图只认这一个对象。 */
@Immutable
data class LeaveActions(
    val onRefresh: () -> Unit = {},
    val onWeekChange: (Int) -> Unit = {},
    val onOpenForm: () -> Unit = {},
    val onCloseForm: () -> Unit = {},
    val onNameAdd: (String) -> Unit = {},
    val onNameRemove: (String) -> Unit = {},
    val onToggleDay: (Int) -> Unit = {},
    val onPeriodChange: (String) -> Unit = {},
    val onReasonChange: (String) -> Unit = {},
    val onSubmit: () -> Unit = {},
    val onDelete: (LeaveItem) -> Unit = {},
)
