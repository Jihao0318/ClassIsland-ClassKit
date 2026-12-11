package com.remotebroadcast.ui.screen.leave

import androidx.compose.runtime.Composable
import androidx.compose.ui.res.stringResource
import com.remotebroadcast.R
import com.remotebroadcast.data.remote.LeaveItem
import com.remotebroadcast.ui.screen.broadcast.stringForFailure
import java.time.LocalDate

@Composable
fun stringForPeriod(period: String): String = stringResource(
    when (period) {
        LeavePeriod.AM -> R.string.leave_period_am
        LeavePeriod.PM -> R.string.leave_period_pm
        else -> R.string.leave_period_full
    }
)

@Composable
fun stringForReason(reason: String): String = stringResource(
    when (reason) {
        LeaveReason.PERSONAL -> R.string.leave_reason_personal
        LeaveReason.SICK -> R.string.leave_reason_sick
        else -> R.string.leave_reason_none
    }
)

/** 一行里的第二行：「病假 · 全天」。 */
@Composable
fun stringForLeaveItem(item: LeaveItem): String {
    val reason = stringForReason(item.reason)
    val period = stringForPeriod(item.period)
    return "$reason · $period"
}

@Composable
fun weekdayLabels(): List<String> = listOf(
    R.string.leave_day_mon,
    R.string.leave_day_tue,
    R.string.leave_day_wed,
    R.string.leave_day_thu,
    R.string.leave_day_fri,
    R.string.leave_day_sat,
    R.string.leave_day_sun,
).map { stringResource(it) }

/** 「12月11日 周五」，今天换成「今天」。 */
@Composable
fun stringForDayHeader(date: LocalDate, isToday: Boolean): String {
    val monthDay = stringResource(R.string.leave_month_day, date.monthValue, date.dayOfMonth)
    val weekday = weekdayLabels()[date.dayOfWeek.value - 1]
    return if (isToday) {
        stringResource(R.string.leave_today_format, monthDay, weekday)
    } else {
        "$monthDay $weekday"
    }
}

@Composable
fun stringForSubmitStatus(status: LeaveSubmitStatus): String? = when (status) {
    is LeaveSubmitStatus.Idle -> null
    is LeaveSubmitStatus.Sending -> stringResource(R.string.leave_submitting)
    is LeaveSubmitStatus.Incomplete -> stringResource(R.string.leave_incomplete)
    is LeaveSubmitStatus.Done -> stringResource(R.string.leave_submitted, status.count)
    is LeaveSubmitStatus.Failed -> stringForFailure(status.failure) +
        status.serverMessage?.let { " · $it" }.orEmpty()
}

@Composable
fun stringForLoadFailure(status: LeaveLoadStatus): String? = when (status) {
    is LeaveLoadStatus.Failed -> stringForFailure(status.failure) +
        status.serverMessage?.let { " · $it" }.orEmpty()
    else -> null
}
