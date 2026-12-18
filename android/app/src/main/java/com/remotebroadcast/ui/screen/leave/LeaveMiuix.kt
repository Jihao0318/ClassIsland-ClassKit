package com.remotebroadcast.ui.screen.leave

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.WindowInsetsSides
import androidx.compose.foundation.layout.add
import androidx.compose.foundation.layout.displayCutout
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.only
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.systemBars
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.Delete
import androidx.compose.material.icons.rounded.ExpandLess
import androidx.compose.material.icons.rounded.ExpandMore
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.nestedscroll.nestedScroll
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import com.remotebroadcast.R
import com.remotebroadcast.data.remote.LeaveItem
import com.remotebroadcast.ui.component.WarningLevel
import com.remotebroadcast.ui.component.miuix.WarningCard
import com.remotebroadcast.ui.theme.LocalEnableBlur
import com.remotebroadcast.ui.util.BlurredBar
import com.remotebroadcast.ui.util.rememberBlurBackdrop
import top.yukonga.miuix.kmp.basic.Button
import top.yukonga.miuix.kmp.basic.Card
import top.yukonga.miuix.kmp.basic.Icon
import top.yukonga.miuix.kmp.basic.IconButton
import top.yukonga.miuix.kmp.basic.MiuixScrollBehavior
import top.yukonga.miuix.kmp.basic.Scaffold
import top.yukonga.miuix.kmp.basic.Text
import top.yukonga.miuix.kmp.basic.TextButton
import top.yukonga.miuix.kmp.basic.TextField
import top.yukonga.miuix.kmp.basic.TopAppBar
import top.yukonga.miuix.kmp.blur.layerBackdrop
import top.yukonga.miuix.kmp.theme.MiuixTheme
import top.yukonga.miuix.kmp.theme.MiuixTheme.colorScheme
import top.yukonga.miuix.kmp.utils.overScrollVertical
import top.yukonga.miuix.kmp.utils.scrollEndHaptic

private val PAGE_PADDING = 12.dp
private val CARD_SPACING = 12.dp
private val CARD_INNER = 16.dp

@Composable
fun LeavePagerMiuix(
    state: LeaveUiState,
    actions: LeaveActions,
    bottomInnerPadding: Dp,
    onOpenSettings: () -> Unit,
) {
    val scrollBehavior = MiuixScrollBehavior()
    val focusManager = LocalFocusManager.current
    val blankTap = remember { MutableInteractionSource() }
    val enableBlur = LocalEnableBlur.current
    val backdrop = rememberBlurBackdrop(enableBlur)
    val barColor = if (backdrop != null) Color.Transparent else colorScheme.surface

    Scaffold(
        topBar = {
            BlurredBar(backdrop) {
                TopAppBar(
                    color = barColor,
                    title = stringResource(R.string.leave_title),
                    scrollBehavior = scrollBehavior,
                )
            }
        },
        popupHost = { },
        contentWindowInsets = WindowInsets.systemBars.add(WindowInsets.displayCutout)
            .only(WindowInsetsSides.Horizontal),
    ) { innerPadding ->
        Box(modifier = if (backdrop != null) Modifier.layerBackdrop(backdrop) else Modifier) {
            LazyColumn(
                modifier = Modifier
                    .fillMaxHeight()
                    .scrollEndHaptic()
                    .overScrollVertical()
                    .nestedScroll(scrollBehavior.nestedScrollConnection)
                    .padding(horizontal = PAGE_PADDING)
                    .clickable(
                        interactionSource = blankTap,
                        indication = null,
                    ) { focusManager.clearFocus() },
                contentPadding = innerPadding,
                overscrollEffect = null,
            ) {
                item {
                    Column(
                        modifier = Modifier.padding(vertical = PAGE_PADDING),
                        verticalArrangement = Arrangement.spacedBy(CARD_SPACING),
                    ) {
                        if (state.showGuide) {
                            WarningCard(
                                message = stringResource(R.string.leave_url_missing),
                                level = WarningLevel.Error,
                                onClick = onOpenSettings,
                            )
                        } else {
                            WeekSwitcher(state, actions)

                            stringForLoadFailure(state.loadStatus)?.let { message ->
                                WarningCard(message = message, level = WarningLevel.Error)
                            }

                            stringForSubmitStatus(state.submitStatus)?.let { message ->
                                WarningCard(
                                    message = message,
                                    level = when (state.submitStatus) {
                                        is LeaveSubmitStatus.Failed -> WarningLevel.Error
                                        is LeaveSubmitStatus.Incomplete -> WarningLevel.Notice
                                        else -> WarningLevel.Success
                                    },
                                )
                            }

                            if (!state.hasPermission) {
                                WarningCard(
                                    message = stringResource(R.string.leave_no_permission),
                                    level = WarningLevel.Error,
                                )
                            } else {
                                LeaveFormCard(state, actions)
                            }

                            if (state.isEmpty) {
                                if (state.loading) {
                                    EmptyHint(stringResource(R.string.leave_loading))
                                } else if (state.loadStatus is LeaveLoadStatus.Ready) {
                                    EmptyHint(stringResource(R.string.leave_empty))
                                }
                            } else {
                                state.days.forEach { day ->
                                    DayCard(day = day, onDelete = actions.onDelete)
                                }
                            }
                        }
                        Spacer(Modifier.height(bottomInnerPadding))
                    }
                }
            }
        }
    }
}

@Composable
private fun EmptyHint(text: String) {
    Box(
        modifier = Modifier
            .fillMaxWidth()
            .padding(vertical = 24.dp),
        contentAlignment = Alignment.Center,
    ) {
        Text(
            text = text,
            fontSize = MiuixTheme.textStyles.body2.fontSize,
            color = colorScheme.onSurfaceVariantSummary,
        )
    }
}

@Composable
private fun WeekSwitcher(state: LeaveUiState, actions: LeaveActions) {
    val dates = weekDates(state.weekOffset, state.today)
    val range = stringResource(
        R.string.leave_week_range,
        dates.first().monthValue,
        dates.first().dayOfMonth,
        dates.last().monthValue,
        dates.last().dayOfMonth,
    )

    Card {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(CARD_INNER),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Column(modifier = Modifier.weight(1f)) {
                Text(
                    text = range,
                    fontSize = MiuixTheme.textStyles.body1.fontSize,
                    fontWeight = FontWeight.Medium,
                )
            }
            Segment(
                text = stringResource(R.string.leave_week_this),
                selected = state.weekOffset == 0,
                onClick = { actions.onWeekChange(0) },
            )
            Segment(
                text = stringResource(R.string.leave_week_next),
                selected = state.weekOffset == 1,
                onClick = { actions.onWeekChange(1) },
            )
            IconButton(onClick = actions.onRefresh) {
                Icon(
                    imageVector = Icons.Rounded.Refresh,
                    contentDescription = stringResource(R.string.leave_refresh),
                    modifier = Modifier.size(20.dp),
                    tint = colorScheme.onSurfaceVariantSummary,
                )
            }
        }
    }
}

@Composable
private fun DayCard(day: LeaveDay, onDelete: (LeaveItem) -> Unit) {
    Card {
        Column(modifier = Modifier.padding(CARD_INNER)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(
                    text = stringForDayHeader(day.date, day.isToday),
                    fontSize = MiuixTheme.textStyles.body2.fontSize,
                    fontWeight = FontWeight.Medium,
                    color = if (day.isToday) colorScheme.primary else colorScheme.onSurfaceVariantSummary,
                )
            }
            Spacer(Modifier.height(8.dp))
            day.items.forEachIndexed { index, item ->
                if (index > 0) {
                    Spacer(Modifier.height(4.dp))
                }
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .clip(RoundedCornerShape(10.dp))
                        .clickable { onDelete(item) }
                        .padding(vertical = 8.dp, horizontal = 4.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Column(modifier = Modifier.weight(1f)) {
                        Text(
                            text = item.name,
                            fontSize = MiuixTheme.textStyles.body1.fontSize,
                        )
                        Text(
                            text = stringForLeaveItem(item),
                            fontSize = MiuixTheme.textStyles.body2.fontSize,
                            color = colorScheme.onSurfaceVariantSummary,
                        )
                    }
                    Icon(
                        imageVector = Icons.Rounded.Delete,
                        contentDescription = stringResource(R.string.leave_delete),
                        modifier = Modifier.size(18.dp),
                        tint = colorScheme.onSurfaceVariantSummary,
                    )
                }
            }
        }
    }
}

@Composable
private fun LeaveFormCard(state: LeaveUiState, actions: LeaveActions) {
    var nameInput by rememberSaveable { mutableStateOf("") }

    Card {
        Column(modifier = Modifier.padding(CARD_INNER)) {
            // 标题栏兼折叠开关：默认展开，点一下收起。
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .clip(RoundedCornerShape(8.dp))
                    .clickable {
                        if (state.formOpen) actions.onCloseForm() else actions.onOpenForm()
                    },
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = stringResource(R.string.leave_form_title),
                    fontSize = MiuixTheme.textStyles.title4.fontSize,
                    fontWeight = FontWeight.Medium,
                    modifier = Modifier.weight(1f),
                )
                Icon(
                    imageVector = if (state.formOpen) Icons.Rounded.ExpandLess else Icons.Rounded.ExpandMore,
                    contentDescription = stringResource(
                        if (state.formOpen) R.string.leave_collapse else R.string.leave_expand
                    ),
                    modifier = Modifier.size(20.dp),
                    tint = colorScheme.onSurfaceVariantSummary,
                )
            }

            if (state.formOpen) {
            Spacer(Modifier.height(12.dp))

            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                TextField(
                    value = nameInput,
                    onValueChange = { nameInput = it },
                    modifier = Modifier.weight(1f),
                    label = stringResource(R.string.leave_name_label),
                    useLabelAsPlaceholder = true,
                )
                Button(
                    onClick = {
                        if (nameInput.isNotBlank()) {
                            actions.onNameAdd(nameInput)
                            nameInput = ""
                        }
                    },
                ) {
                    Text(
                        text = stringResource(R.string.leave_name_add),
                        fontSize = MiuixTheme.textStyles.button.fontSize,
                        fontWeight = FontWeight.SemiBold,
                    )
                }
            }
            Spacer(Modifier.height(6.dp))
            Text(
                text = stringResource(R.string.leave_name_hint),
                fontSize = MiuixTheme.textStyles.body2.fontSize,
                color = colorScheme.onSurfaceVariantSummary,
            )

            if (state.names.isNotEmpty()) {
                Spacer(Modifier.height(8.dp))
                state.names.forEach { name ->
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Text(
                            text = name,
                            fontSize = MiuixTheme.textStyles.body1.fontSize,
                            modifier = Modifier.weight(1f),
                        )
                        IconButton(onClick = { actions.onNameRemove(name) }) {
                            Icon(
                                imageVector = Icons.Rounded.Close,
                                contentDescription = stringResource(R.string.leave_name_remove),
                                modifier = Modifier.size(18.dp),
                                tint = colorScheme.onSurfaceVariantSummary,
                            )
                        }
                    }
                }
            }

            Spacer(Modifier.height(16.dp))
            Label(stringResource(R.string.leave_days_label))
            Spacer(Modifier.height(6.dp))
            WeekdayPicker(selected = state.draftDays, onToggle = actions.onToggleDay)

            Spacer(Modifier.height(16.dp))
            Label(stringResource(R.string.leave_period_label))
            Spacer(Modifier.height(6.dp))
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                PeriodSegment(
                    label = stringResource(R.string.leave_period_full),
                    value = LeavePeriod.FULL,
                    current = state.draftPeriod,
                    onSelect = actions.onPeriodChange,
                    modifier = Modifier.weight(1f),
                )
                PeriodSegment(
                    label = stringResource(R.string.leave_period_am),
                    value = LeavePeriod.AM,
                    current = state.draftPeriod,
                    onSelect = actions.onPeriodChange,
                    modifier = Modifier.weight(1f),
                )
                PeriodSegment(
                    label = stringResource(R.string.leave_period_pm),
                    value = LeavePeriod.PM,
                    current = state.draftPeriod,
                    onSelect = actions.onPeriodChange,
                    modifier = Modifier.weight(1f),
                )
            }

            Spacer(Modifier.height(16.dp))
            Label(stringResource(R.string.leave_reason_label))
            Spacer(Modifier.height(6.dp))
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                PeriodSegment(
                    label = stringResource(R.string.leave_reason_sick),
                    value = LeaveReason.SICK,
                    current = state.draftReason,
                    onSelect = actions.onReasonChange,
                    modifier = Modifier.weight(1f),
                )
                PeriodSegment(
                    label = stringResource(R.string.leave_reason_personal),
                    value = LeaveReason.PERSONAL,
                    current = state.draftReason,
                    onSelect = actions.onReasonChange,
                    modifier = Modifier.weight(1f),
                )
            }

            Spacer(Modifier.height(20.dp))
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                TextButton(
                    text = stringResource(R.string.leave_cancel),
                    onClick = {
                        nameInput = ""
                        actions.onCloseForm()
                    },
                    modifier = Modifier.weight(1f),
                )
                // 主操作给强调色，和「取消」明确分开。
                Box(
                    modifier = Modifier
                        .weight(1f)
                        .height(44.dp)
                        .clip(RoundedCornerShape(14.dp))
                        .background(
                            if (state.submitStatus is LeaveSubmitStatus.Sending) {
                                colorScheme.primary.copy(alpha = 0.45f)
                            } else {
                                colorScheme.primary
                            },
                        )
                        .clickable(enabled = state.submitStatus !is LeaveSubmitStatus.Sending) {
                            // 输入框里还没点「添加」的名字，直接算进这次登记，别让人白填。
                            if (nameInput.isNotBlank()) {
                                actions.onNameAdd(nameInput)
                                nameInput = ""
                            }
                            actions.onSubmit()
                        },
                    contentAlignment = Alignment.Center,
                ) {
                    Text(
                        text = if (state.submitStatus is LeaveSubmitStatus.Sending) {
                            stringResource(R.string.leave_submitting)
                        } else {
                            stringResource(R.string.leave_submit)
                        },
                        fontSize = MiuixTheme.textStyles.button.fontSize,
                        fontWeight = FontWeight.SemiBold,
                        color = colorScheme.onPrimary,
                    )
                }
            }
            }
        }
    }
}

@Composable
private fun Label(text: String) {
    Text(
        text = text,
        fontSize = MiuixTheme.textStyles.body2.fontSize,
        color = colorScheme.onSurfaceVariantSummary,
    )
}

@Composable
private fun WeekdayPicker(selected: Set<Int>, onToggle: (Int) -> Unit) {
    val labels = weekdayLabels()
    Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
        labels.forEachIndexed { index, label ->
            Segment(
                text = label,
                selected = selected.contains(index),
                onClick = { onToggle(index) },
                modifier = Modifier.weight(1f),
                // 七个块挤一行，横向内边距必须收窄，否则「周一」的「一」会被裁掉。
                horizontalPadding = 2.dp,
            )
        }
    }
}

@Composable
private fun PeriodSegment(
    label: String,
    value: String,
    current: String,
    onSelect: (String) -> Unit,
    modifier: Modifier = Modifier,
) {
    Segment(
        text = label,
        selected = value == current,
        onClick = { onSelect(value) },
        modifier = modifier,
    )
}

/** 一个小的可选块，选中用主色实心，未选中用一层很淡的表面色。 */
@Composable
private fun Segment(
    text: String,
    selected: Boolean,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    horizontalPadding: Dp = 10.dp,
) {
    Box(
        modifier = modifier
            .clip(RoundedCornerShape(10.dp))
            // 选中实心主色，未选中一层明显的填充 + 描边，两者一眼能分开。
            .background(if (selected) colorScheme.primary else colorScheme.surfaceContainerHigh)
            .border(
                width = 1.dp,
                color = if (selected) colorScheme.primary else colorScheme.outline,
                shape = RoundedCornerShape(10.dp),
            )
            .clickable(onClick = onClick)
            .padding(vertical = 9.dp, horizontal = horizontalPadding),
        contentAlignment = Alignment.Center,
    ) {
        Text(
            text = text,
            fontSize = MiuixTheme.textStyles.body2.fontSize,
            fontWeight = if (selected) FontWeight.Medium else FontWeight.Normal,
            color = if (selected) colorScheme.onPrimary else colorScheme.onSurface,
            maxLines = 1,
        )
    }
}
