package com.remotebroadcast.ui.screen.leave

import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.Dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.viewmodel.compose.viewModel
import com.remotebroadcast.R
import com.remotebroadcast.data.remote.LeaveItem
import com.remotebroadcast.ui.LocalMainPagerState
import com.remotebroadcast.ui.component.bottombar.BottomBarDestination
import com.remotebroadcast.ui.component.dialog.rememberConfirmDialog
import com.remotebroadcast.ui.viewmodel.LeaveViewModel

@Composable
fun LeavePager(
    bottomInnerPadding: Dp,
    isCurrentPage: Boolean = true,
) {
    val viewModel = viewModel<LeaveViewModel>()
    val uiState by viewModel.uiState.collectAsStateWithLifecycle()
    val mainPagerState = LocalMainPagerState.current
    val context = LocalContext.current

    LaunchedEffect(isCurrentPage) {
        if (isCurrentPage) {
            viewModel.refresh()
        }
    }

    // 删哪个由点击那一下决定，确认框只负责问一句。
    var pending by remember { mutableStateOf<LeaveItem?>(null) }
    val confirmDialog = rememberConfirmDialog(
        onConfirm = {
            pending?.let(viewModel::remove)
            pending = null
        },
        onDismiss = { pending = null },
    )

    val actions = LeaveActions(
        onRefresh = viewModel::load,
        onWeekChange = viewModel::setWeek,
        onOpenForm = viewModel::openForm,
        onCloseForm = viewModel::closeForm,
        onNameAdd = viewModel::addNames,
        onNameRemove = viewModel::removeName,
        onToggleDay = viewModel::toggleDay,
        onPeriodChange = viewModel::setPeriod,
        onReasonChange = viewModel::setReason,
        onSubmit = viewModel::submit,
        onDelete = { item ->
            pending = item
            confirmDialog.showConfirm(
                title = context.getString(R.string.leave_delete_title),
                content = context.getString(R.string.leave_delete_message, item.name, item.date),
                confirm = context.getString(R.string.leave_delete),
                dismiss = context.getString(R.string.leave_cancel),
            )
        },
    )

    LeavePagerMiuix(
        state = uiState,
        actions = actions,
        bottomInnerPadding = bottomInnerPadding,
        onOpenSettings = {
            mainPagerState.requestSettingsEdit("url")
            mainPagerState.animateToDestination(BottomBarDestination.Setting)
        },
    )
}
