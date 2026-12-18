package com.remotebroadcast.ui.component.bottombar

import androidx.compose.foundation.pager.PagerState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalResources
import androidx.compose.ui.platform.LocalWindowInfo
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.job
import kotlinx.coroutines.launch
import top.yukonga.miuix.kmp.blur.Backdrop
import top.yukonga.miuix.kmp.blur.LayerBackdrop
import top.yukonga.miuix.kmp.utils.springAnimateToPage

class MainPagerState(
    val pagerState: PagerState,
    private val coroutineScope: CoroutineScope,
    private val animatePageChanges: Boolean,
    initialPages: List<BottomBarDestination> = BottomBarDestination.entries,
) {
    var selectedPage by mutableIntStateOf(pagerState.currentPage)
        private set

    var isNavigating by mutableStateOf(false)
        private set

    private var navJob: Job? = null

    /** 首页点「去喊话」时置位，播报页切过去后自己取走并聚焦输入框。 */
    var broadcastFocusRequested by mutableStateOf(false)
        private set

    fun requestBroadcastFocus() {
        broadcastFocusRequested = true
    }

    fun consumeBroadcastFocus(): Boolean {
        if (!broadcastFocusRequested) return false
        broadcastFocusRequested = false
        return true
    }

    /** 跳设置页时顺手要打开的输入项，比如 "url"。 */
    var pendingSettingsEdit by mutableStateOf<String?>(null)
        private set

    fun requestSettingsEdit(target: String) {
        pendingSettingsEdit = target
    }

    fun clearSettingsEdit() {
        pendingSettingsEdit = null
    }

    /** 当前可见的页面：没权限的页（请假）根本不在这个列表里。 */
    var pages: List<BottomBarDestination> by mutableStateOf(initialPages)
        private set

    /**
     * 页面集合变了（权限查回来）就换一份。
     * 记住换之前停在哪一页，换完按「同一个页面」找新下标——
     * 只在数字上收敛会把停在喊话页的人顶到请假页去。
     */
    fun updatePages(next: List<BottomBarDestination>) {
        if (pages == next) return
        val current = pages.getOrNull(selectedPage)
        pages = next
        val target = next.indexOf(current).takeIf { it >= 0 }
            ?: selectedPage.coerceIn(0, next.lastIndex.coerceAtLeast(0))
        if (target != selectedPage) {
            selectedPage = target
            coroutineScope.launch { pagerState.scrollToPage(target) }
        }
    }

    fun animateToDestination(destination: BottomBarDestination) {
        val index = pages.indexOf(destination)
        if (index >= 0) animateToPage(index)
    }

    fun animateToPage(targetIndex: Int) {
        if (targetIndex == selectedPage) return

        navJob?.cancel()

        selectedPage = targetIndex
        isNavigating = true

        navJob = coroutineScope.launch {
            val myJob = coroutineContext.job
            try {
                if (animatePageChanges) {
                    pagerState.springAnimateToPage(targetIndex)
                } else {
                    pagerState.scrollToPage(targetIndex)
                }
            } finally {
                if (navJob == myJob) {
                    isNavigating = false
                    if (pagerState.currentPage != targetIndex) {
                        selectedPage = pagerState.currentPage
                    }
                }
            }
        }
    }

    fun syncPage() {
        if (!isNavigating && selectedPage != pagerState.currentPage) {
            selectedPage = pagerState.currentPage
        }
    }
}

@Composable
fun rememberMainPagerState(
    pagerState: PagerState,
    coroutineScope: CoroutineScope = rememberCoroutineScope(),
    animatePageChanges: Boolean = true,
    initialPages: List<BottomBarDestination> = BottomBarDestination.entries,
): MainPagerState {
    return remember(pagerState, coroutineScope, animatePageChanges, initialPages) {
        MainPagerState(pagerState, coroutineScope, animatePageChanges, initialPages)
    }
}

@Composable
fun useNavigationRail(enableFloatingBottomBar: Boolean): Boolean {
    val windowSize = LocalWindowInfo.current.containerSize
    val deviceDensity = LocalResources.current.displayMetrics.density
    val widthDp = windowSize.width / deviceDensity
    val heightDp = windowSize.height / deviceDensity
    val wideWindow = widthDp >= 840f || (widthDp >= 600f && heightDp / widthDp < 1.2f)
    return wideWindow && !enableFloatingBottomBar
}

@Composable
fun BottomBar(
    blurBackdrop: LayerBackdrop?,
    backdrop: Backdrop,
    modifier: Modifier = Modifier,
) {
    BottomBarMiuix(blurBackdrop, backdrop, modifier)
}

@Composable
fun SideRail(
    modifier: Modifier = Modifier,
) {
    NavigationRailMiuix(modifier)
}
