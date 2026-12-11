package com.angelbrace.bluberryjam

import android.media.AudioManager
import android.view.View
import android.view.ViewGroup
import android.webkit.WebView
import android.widget.FrameLayout
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.Checkbox
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Slider
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.ColorFilter
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.nativeCanvas
import androidx.compose.ui.graphics.toArgb
import androidx.compose.ui.input.pointer.PointerEventPass
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.isShiftPressed
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.text.TextRange
import androidx.compose.ui.text.input.TextFieldValue
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.zIndex
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.text.withStyle
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import coil.compose.SubcomposeAsyncImage
import kotlin.math.abs
import kotlin.math.hypot
import kotlin.math.min
import kotlin.math.roundToInt

private val gold = androidx.compose.ui.graphics.Color(0xFFE2B340)
private val LocalButtonSounds = staticCompositionLocalOf { true }

private fun android.view.View.playClick() {
    val audio = context.getSystemService(android.content.Context.AUDIO_SERVICE) as AudioManager
    audio.playSoundEffect(AudioManager.FX_KEY_CLICK, -1f)
}

@Composable
private fun Button(
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    enabled: Boolean = true,
    sound: Boolean = true,
    shape: androidx.compose.ui.graphics.Shape = ButtonDefaults.shape,
    contentPadding: PaddingValues = ButtonDefaults.ContentPadding,
    colors: androidx.compose.material3.ButtonColors = ButtonDefaults.buttonColors(),
    content: @Composable androidx.compose.foundation.layout.RowScope.() -> Unit
) {
    val view = LocalView.current
    val sounds = LocalButtonSounds.current
    androidx.compose.material3.Button(
        onClick = {
            if (sounds && sound) view.playClick()
            onClick()
        },
        modifier = modifier,
        enabled = enabled,
        shape = shape,
        contentPadding = contentPadding,
        colors = colors,
        content = content
    )
}

@Composable
private fun TextButton(
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    contentPadding: PaddingValues = ButtonDefaults.TextButtonContentPadding,
    content: @Composable androidx.compose.foundation.layout.RowScope.() -> Unit
) {
    val view = LocalView.current
    val sounds = LocalButtonSounds.current
    androidx.compose.material3.TextButton(
        onClick = {
            if (sounds) view.playClick()
            onClick()
        },
        modifier = modifier,
        contentPadding = contentPadding,
        content = content
    )
}

private val twitchBg = androidx.compose.ui.graphics.Color(0x229146FF)
private val youtubeBg = androidx.compose.ui.graphics.Color(0xFF1A1A1A)
private val twitchAccent = androidx.compose.ui.graphics.Color(0xFF9370DB)
private val youtubeAccent = androidx.compose.ui.graphics.Color(0xFFE53935)
private val hit = androidx.compose.ui.graphics.Color(0xFFFF9800)

@Composable
fun DuoApp(store: DuoStore, twitch: WebView, youtube: WebView) {
    CompositionLocalProvider(LocalButtonSounds provides store.buttonSounds) {
        DuoScreens(store, twitch, youtube)
    }
}

@Composable
private fun DuoScreens(store: DuoStore, twitch: WebView, youtube: WebView) {
    val colors = palette(store.themeName)
    BackHandler(store.notes != null || store.userPanel != null || store.screen != store.chatScreen()) {
        when {
            store.notes != null -> store.clearNotes()
            store.userPanel != null -> store.userPanel = null
            store.screen == "setup" -> store.show(store.screenBeforeSetup.ifBlank { store.chatScreen() })
            else -> store.show(store.chatScreen())
        }
    }
    val fullPicture = store.screen == "stream-full" && !store.swipeTracking
    LaunchedEffect(store.screen) {
        val onPicture = store.screen == "twitch-chat" || store.screen == "stream" || store.screen == "stream-full"
        if (onPicture) store.resumeVideo() else store.pauseVideo()
    }
    Column(Modifier.fillMaxSize().background(colors.window)) {
        TopBar(store, colors)
        Box(
            Modifier
                .weight(1f)
                .fillMaxWidth()
                .onSizeChanged { store.swipeWidth = it.width.toFloat().coerceAtLeast(1f) }
        ) {
            Stage(store, twitch, youtube, colors)
        }
        if (!fullPicture && (store.screen == "twitch-chat" || store.screen == "youtube-chat" || store.screen == "irc" || store.screen == "stream")) {
            CapsWarning(store, colors)
            TypeBar(store, colors)
        }
        if (!fullPicture) Text(
            store.status,
            Modifier.fillMaxWidth().background(colors.bar).padding(horizontal = 12.dp, vertical = 6.dp),
            color = colors.muted,
            fontSize = 12.sp
        )
    }
    store.menu?.let { request -> NameMenu(store, colors, request) }
    if (store.noteNick.isNotEmpty()) NoteCard(store, colors)
}

@Composable
private fun screenTitle(id: String): String {
    return when (id) {
        "stream-full" -> "Full screen"
        "twitch-chat" -> "Chat"
        "twitch-page" -> "Twitch"
        "youtube-chat" -> "YouTube"
        "stream" -> "Stream"
        "irc" -> "IRC"
        "setup" -> "Setup"
        "all" -> "All"
        "twitch" -> "Twitch log"
        "youtube" -> "YouTube log"
        "chat-bubbles" -> "Chat Bubbles"
        "words" -> "Word Bubbles"
        "highlights" -> "Highlights"
        "stats" -> "Statistics"
        "copied" -> "Scratch pad"
        "error-log" -> "Error log"
        "log-viewer" -> "Log Viewer"
        else -> if (id.startsWith("user:")) id.removePrefix("user:") + " Words" else "BluberryJam"
    }
}

private fun facingScreen(store: DuoStore): String {
    if (!store.swipeTracking) return store.screen
    val pages = store.screens()
    val origin = pages.indexOf(store.swipeOrigin)
    if (origin < 0) return store.screen
    val shifted = origin - (store.swipeX / store.swipeWidth.coerceAtLeast(1f))
    return pages[shifted.roundToInt().coerceIn(0, pages.lastIndex)]
}

@Composable
private fun TopBar(store: DuoStore, colors: Palette) {
    val step = tabSteps[store.tabStep.coerceIn(0, tabSteps.lastIndex)]
    Column(Modifier.fillMaxWidth().background(colors.bar).padding(horizontal = 8.dp, vertical = 6.dp)) {
        Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
            Text(
                screenTitle(facingScreen(store)),
                color = colors.text,
                fontWeight = FontWeight.SemiBold,
                fontSize = 18.sp,
                modifier = Modifier.weight(1f)
            )
            if (facingScreen(store) == "twitch-chat") {
                TabButton("Video", store.chatVideo, step, colors) { store.chooseChatVideo(!store.chatVideo) }
            }
            TabButton("UI", store.uiOpen, step, colors) { store.uiOpen = !store.uiOpen }
            TabButton("Setup", store.screen == "setup", step, colors) {
                if (store.screen == "setup") {
                    val back = store.screenBeforeSetup
                    store.show(if (back.isBlank() || back == "setup") store.chatScreen() else back)
                } else {
                    store.show("setup")
                }
            }
        }
        if (store.uiOpen) BottomBar(store, colors)
    }
}

@Composable
private fun BottomBar(store: DuoStore, colors: Palette) {
    Row(
        Modifier.fillMaxWidth().background(colors.bar).padding(horizontal = 4.dp, vertical = 4.dp),
        verticalAlignment = Alignment.CenterVertically
    ) {
        val stop = Modifier.weight(1f)
        val chat = store.chatScreen()
        PictureTab(
            if (store.duoWebChat) R.drawable.bluberryjam else R.drawable.twitch_icon,
            "Chat",
            store.screen == chat,
            colors,
            modifier = stop
        ) { store.show(store.chatScreen()) }
        PictureTab(R.drawable.youtube_icon, "YouTube", store.screen == "youtube-chat", colors, modifier = stop) { store.show("youtube-chat") }
        PictureTab(
            R.drawable.web_icon,
            "Stream",
            store.screen == "stream" || store.screen == "stream-full",
            colors,
            mark = true,
            modifier = stop
        ) { store.show(store.watchScreen()) }
    }
}

@Composable
private fun TypeBar(store: DuoStore, colors: Palette) {
    Row(
        Modifier.fillMaxWidth().background(colors.bar).padding(horizontal = 8.dp, vertical = 6.dp),
        verticalAlignment = Alignment.CenterVertically
    ) {
        val matches = nickMatches(store)
        Column(Modifier.weight(1f)) {
            if (matches.isNotEmpty()) {
                Row(Modifier.horizontalScroll(rememberScrollState()).padding(bottom = 4.dp)) {
                    matches.take(8).forEach { name ->
                        Text(
                            "@$name",
                            color = colors.text,
                            fontSize = 12.sp,
                            modifier = Modifier
                                .padding(end = 6.dp)
                                .background(colors.border, RoundedCornerShape(8.dp))
                                .clickable { store.insertNick(name) }
                                .padding(horizontal = 8.dp, vertical = 4.dp)
                        )
                    }
                }
            }
            OutlinedTextField(
                value = TextFieldValue(store.draft, TextRange(store.draftCaret.coerceIn(0, store.draft.length))),
                onValueChange = {
                    store.draft = it.text
                    store.draftCaret = it.selection.end
                    store.noteDraftEdited(it.text)
                },
                modifier = Modifier.fillMaxWidth().heightIn(min = 56.dp).onPreviewKeyEvent { event ->
                    if (event.type == KeyEventType.KeyDown && event.key == Key.Tab) {
                        store.completeNick(event.isShiftPressed)
                        true
                    } else false
                },
                singleLine = true,
                placeholder = { Text("Say something", color = colors.muted) },
                textStyle = androidx.compose.ui.text.TextStyle(color = colors.text, fontSize = 18.sp),
                keyboardOptions = KeyboardOptions(imeAction = ImeAction.Send),
                keyboardActions = KeyboardActions(onSend = { store.sendChat() })
            )
        }
        Spacer(Modifier.width(8.dp))
        val irc = store.screen == "irc"
        Button(onClick = { store.sendChat() }, shape = RoundedCornerShape(if (irc) 10.dp else 18.dp), modifier = Modifier.heightIn(min = 48.dp)) {
            Text(if (irc) "Enter" else "Chat")
        }
    }
}

@Composable
private fun PictureTab(
    res: Int,
    name: String,
    on: Boolean,
    colors: Palette,
    mark: Boolean = false,
    modifier: Modifier = Modifier,
    click: () -> Unit
) {
    val ink = if (on) androidx.compose.ui.graphics.Color.White else colors.text
    TabButton(on, colors, click, modifier) {
        Image(
            painterResource(res),
            contentDescription = name,
            colorFilter = if (mark) ColorFilter.tint(ink) else null,
            modifier = Modifier.size(22.dp)
        )
    }
}

@Composable
private fun ChatTab(
    res: Int,
    name: String,
    on: Boolean,
    step: TabStep,
    colors: Palette,
    word: androidx.compose.ui.graphics.Color? = null,
    click: () -> Unit
) {
    TabButton(on, colors, click) {
        Image(
            painterResource(res),
            contentDescription = name,
            modifier = Modifier.padding(end = 6.dp).size(22.dp)
        )
        Text("Chat", color = word ?: androidx.compose.ui.graphics.Color.Unspecified, fontSize = step.font.sp, maxLines = 1)
    }
}

@Composable
private fun TabButton(label: String, on: Boolean, step: TabStep, colors: Palette, click: () -> Unit) {
    TabButton(on, colors, click) {
        Text(label, fontSize = step.font.sp, maxLines = 1)
    }
}

@Composable
private fun TabButton(
    on: Boolean,
    colors: Palette,
    click: () -> Unit,
    modifier: Modifier = Modifier,
    content: @Composable androidx.compose.foundation.layout.RowScope.() -> Unit
) {
    val ink = if (on) androidx.compose.ui.graphics.Color.White else colors.text
    Button(
        onClick = click,
        shape = RoundedCornerShape(10.dp),
        contentPadding = PaddingValues(horizontal = 12.dp, vertical = 10.dp),
        colors = ButtonDefaults.buttonColors(
            containerColor = if (on) androidx.compose.ui.graphics.Color(0xFF3A3A3D) else colors.bar,
            contentColor = ink
        ),
        modifier = modifier.padding(horizontal = 2.dp).heightIn(min = 48.dp)
    ) {
        content()
    }
}

@Composable
private fun Stage(store: DuoStore, twitch: WebView, youtube: WebView, colors: Palette) {
    Box(
        Modifier
            .fillMaxSize()
            .pointerInput(store.screen) {
                awaitEachGesture {
                    awaitFirstDown(pass = PointerEventPass.Initial, requireUnconsumed = false)
                    if (store.blockSwipe || store.screen == "setup") return@awaitEachGesture
                    var totalX = 0f
                    var totalY = 0f
                    var locked: Boolean? = null
                    while (true) {
                        val event = awaitPointerEvent(pass = PointerEventPass.Main)
                        val pressed = event.changes.filter { it.pressed }
                        if (pressed.size >= 2 || store.blockSwipe) {
                            locked = false
                            break
                        }
                        val change = pressed.firstOrNull() ?: break
                        val delta = change.position - change.previousPosition
                        totalX += delta.x
                        totalY += delta.y
                        if (locked == null && hypot(totalX, totalY) > 18f) {
                            locked = abs(totalX) >= abs(totalY) * 1.15f
                            if (locked != true || !store.beginComposeSwipe()) {
                                locked = false
                                break
                            }
                        }
                        if (locked == true) {
                            change.consume()
                            store.swipeX = store.clampSwipe(totalX)
                        }
                    }
                    if (locked == true) store.commitSwipe()
                }
            }
    ) {
        val width = store.swipeWidth
        val originId = if (store.swipeTracking && store.swipeOrigin.isNotEmpty()) store.swipeOrigin else store.screen
        fun place(id: String): Float {
            val pages = store.screens()
            val index = pages.indexOf(id)
            val origin = pages.indexOf(originId)
            if (index < 0) return if (id == originId) 0f else -40000f
            if (origin < 0) return -40000f
            return (index - origin) * width + store.swipeX
        }
        fun liveX(id: String): Float {
            if (store.swipeTracking) return place(id)
            val live = store.screen == "twitch-page" || store.screen == "youtube-chat"
            if (live && store.screen != id) {
                val parked = place(id)
                return if (parked == 0f) width else parked
            }
            return 0f
        }
        ChatBrowsers(store, twitch, youtube, liveX("twitch-page"), liveX("youtube-chat"))
        val liveSettled = !store.swipeTracking && (store.screen == "twitch-page" || store.screen == "youtube-chat")
        if (!liveSettled) {
            Box(Modifier.fillMaxSize().clipToBounds()) {
                val drawn = store.screens().toMutableList()
                if (originId !in drawn && originId != "setup") drawn.add(originId)
                drawn
                    .filter { it != "twitch-page" && it != "youtube-chat" && abs(place(it)) < width * 1.2f }
                    .forEach { id ->
                        Box(Modifier.fillMaxSize().offset { IntOffset(place(id).roundToInt(), 0) }) {
                            ScreenPage(store, id, colors)
                        }
                    }
                if (store.screen == "setup") {
                    Box(Modifier.fillMaxSize()) { SetupPage(store, colors) }
                }
            }
        }
    }
}

@Composable
private fun ChatBrowsers(store: DuoStore, twitch: WebView, youtube: WebView, twitchX: Float, youtubeX: Float) {
    androidx.compose.ui.viewinterop.AndroidView(
        factory = { context ->
            FrameLayout(context).apply {
                clipChildren = true
                clipToPadding = true
                setBackgroundColor(android.graphics.Color.TRANSPARENT)
                addFull(twitch)
                addFull(youtube)
            }
        },
        update = { holder ->
            placeWeb(store, "Twitch", twitch, twitchX, "twitch-page")
            placeWeb(store, "YouTube", youtube, youtubeX, "youtube-chat")
            holder.invalidate()
        },
        modifier = Modifier.fillMaxSize()
    )
}

private fun FrameLayout.addFull(web: WebView) {
    if (web.parent === this) return
    (web.parent as? ViewGroup)?.removeView(web)
    addView(
        web,
        FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT,
            ViewGroup.LayoutParams.MATCH_PARENT
        )
    )
}

private fun placeWeb(store: DuoStore, name: String, web: WebView, x: Float, tab: String) {
    val showing = !store.swipeTracking && store.screen == tab
    val peeking = store.swipeTracking && abs(x) < store.swipeWidth
    web.visibility = if (showing || peeking) View.VISIBLE else View.INVISIBLE
    web.translationX = if (showing || peeking) x else 0f
    web.translationY = 0f
    web.elevation = 0f
    if (showing) {
        web.requestLayout()
        web.invalidate()
        store.paintWebView(name, web)
    }
    store.noteWebView(name, web, x, if (showing) 3f else 0f)
}

@Composable
private fun ScreenPage(store: DuoStore, id: String, colors: Palette) {
    when (id) {
        "copied" -> CopiedPage(store, colors)
        "twitch-chat" -> LogPage(store, "twitch", colors, followScreen = "twitch-chat", roomIcons = false)
        "irc" -> LogPage(store, "twitch", colors, followScreen = "irc", roomIcons = false)
        "stream" -> StreamPage(store, colors)
        "stream-full" -> FittedPicture(store, colors, "stream-full", fullscreen = true)
        "error-log" -> ErrorLogPage(store, colors)
        "chat-bubbles" -> ChatBubblesPage(store, colors)
        "highlights" -> HighlightsPage(store, colors)
        "stats" -> StatsPage(store, colors)
        "words", "log-viewer" -> if (id == "log-viewer") LogViewerPage(store, colors) else WordsPage(store, colors)
        else -> if (id.startsWith("user:")) WordsPage(store, colors) else LogPage(store, id, colors)
    }
}

@Composable
private fun StreamPage(store: DuoStore, colors: Palette) {
    val landscape = androidx.compose.ui.platform.LocalConfiguration.current.orientation ==
        android.content.res.Configuration.ORIENTATION_LANDSCAPE
    val lines = store.messages.filter { it.platform.equals("twitch", ignoreCase = true) }
    if (landscape) {
        Row(Modifier.fillMaxSize().background(colors.window)) {
            Box(Modifier.fillMaxHeight().aspectRatio(16f / 9f)) { StreamVideo(store, colors, "stream") }
            Box(Modifier.weight(1f).fillMaxHeight()) {
                MessageList(store, lines, "", fromCopied = false, follow = store.screen == "stream", roomIcons = false)
            }
        }
    } else {
        Column(Modifier.fillMaxSize().background(colors.window)) {
            FittedPicture(store, colors, "stream", fullscreen = false)
            Box(Modifier.weight(1f).fillMaxWidth()) {
                MessageList(store, lines, "", fromCopied = false, follow = store.screen == "stream", roomIcons = false)
            }
        }
    }
}

@Composable
private fun FittedPicture(store: DuoStore, colors: Palette, host: String, fullscreen: Boolean) {
    if (!fullscreen) {
        Box(Modifier.fillMaxWidth().aspectRatio(16f / 9f).background(androidx.compose.ui.graphics.Color.Black)) {
            StreamVideo(store, colors, host)
        }
        return
    }
    BoxWithConstraints(Modifier.fillMaxSize().background(androidx.compose.ui.graphics.Color.Black)) {
        val ratio = 16f / 9f
        val wide = maxWidth / maxHeight > ratio
        val frame = if (wide) Modifier.fillMaxHeight().aspectRatio(ratio) else Modifier.fillMaxWidth().aspectRatio(ratio)
        Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
            Box(frame) { StreamVideo(store, colors, host) }
        }
    }
}

@Composable
private fun StreamVideo(store: DuoStore, colors: Palette, host: String) {
    val channel = store.defaultTwitch.ifBlank { store.lastTwitch }
    val showing = (if (store.swipeTracking) store.swipeOrigin else store.screen) == host
    if (channel.isBlank() || !showing) {
        Box(Modifier.fillMaxSize().background(androidx.compose.ui.graphics.Color.Black)) {
            if (channel.isBlank() && showing) {
                Text("Choose a Twitch channel in Setup.", Modifier.padding(16.dp), color = colors.muted)
            }
        }
        return
    }
    Box(Modifier.fillMaxSize().background(androidx.compose.ui.graphics.Color.Black), contentAlignment = Alignment.Center) {
        androidx.compose.ui.viewinterop.AndroidView(
            factory = { store.playerView(it) },
            modifier = Modifier.fillMaxSize()
        )
        if (store.pictureNote.isNotEmpty()) {
            Text(store.pictureNote, Modifier.padding(16.dp), color = androidx.compose.ui.graphics.Color(0xFFEFEFF1))
        }
    }
    LaunchedEffect(channel) {
        while (true) {
            store.playChannel(channel)
            kotlinx.coroutines.delay(20_000)
        }
    }
}

private val highlightFeeds = listOf(
    "words" to "Highlights",
    "system" to "System",
    "redeems" to "Redeems",
    "raids" to "Raids",
    "bits" to "Bits",
    "announcements" to "Announcements",
    "moderation" to "Moderation",
    "follows" to "Follows",
    "polls" to "Polls",
    "predictions" to "Predictions",
    "hypetrain" to "Hype Train",
    "timers" to "Timers"
)

@Composable
private fun HighlightsPage(store: DuoStore, colors: Palette) {
    val rules = store.highlightRules()
    val lines = if (store.highlightFeed == "words") {
        store.messages.filter { messageHitsHighlight(it, rules) }
    } else {
        store.messages.filter { it.feed == store.highlightFeed }
    }
    Column(Modifier.fillMaxSize().background(colors.window)) {
        Column(Modifier.fillMaxWidth().background(colors.bar).padding(horizontal = 8.dp, vertical = 6.dp)) {
            Row(Modifier.horizontalScroll(rememberScrollState()), verticalAlignment = Alignment.CenterVertically) {
                highlightFeeds.forEach { (id, label) ->
                    val count = if (id == "words") store.messages.count { messageHitsHighlight(it, rules) }
                    else store.messages.count { it.feed == id }
                    val on = store.highlightFeed == id
                    val hot = count > 0
                    Text(
                        if (count > 1) "$label $count" else label,
                        color = if (hot) androidx.compose.ui.graphics.Color.Black else if (on) androidx.compose.ui.graphics.Color.White else colors.text,
                        fontSize = 12.sp,
                        modifier = Modifier
                            .padding(end = 6.dp)
                            .background(
                                when {
                                    hot -> androidx.compose.ui.graphics.Color(0xFFFF9800)
                                    on -> androidx.compose.ui.graphics.Color(0xFF3A3A3D)
                                    else -> colors.bar
                                },
                                RoundedCornerShape(8.dp)
                            )
                            .border(1.dp, colors.border, RoundedCornerShape(8.dp))
                            .clickable { store.highlightFeed = id }
                            .padding(horizontal = 8.dp, vertical = 6.dp)
                    )
                }
            }
            Text(
                if (lines.isEmpty()) "No lines on this tab yet." else "${lines.size} lines, oldest first.",
                color = colors.muted,
                fontSize = 12.sp,
                modifier = Modifier.padding(top = 4.dp)
            )
        }
        Box(Modifier.weight(1f)) {
            if (lines.isEmpty()) {
                Text(
                    if (store.highlightFeed == "words") "Lines that match a highlight word show up here, with the name and the time."
                    else "Nothing on this tab yet.",
                    Modifier.padding(16.dp),
                    color = colors.muted
                )
            } else {
                MessageList(store, lines, "", fromCopied = false, follow = store.screen == "highlights")
            }
        }
    }
}

@Composable
private fun ChatAudio(store: DuoStore, channel: String) {
    LaunchedEffect(channel) {
        while (true) {
            store.keepChatAudio(channel)
            kotlinx.coroutines.delay(20_000)
        }
    }
}

@Composable
private fun LogPage(store: DuoStore, id: String, colors: Palette, followScreen: String = id, roomIcons: Boolean = true) {
    val lines = store.messages.filter { msg ->
        id == "all" || msg.platform.equals(id, ignoreCase = true)
    }
    val channel = store.defaultTwitch.ifBlank { store.lastTwitch }
    Column(Modifier.fillMaxSize().background(colors.window)) {
        if (followScreen == "twitch-chat" && channel.isNotBlank()) {
            if (store.chatVideo) FittedPicture(store, colors, "twitch-chat", fullscreen = false)
            else ChatAudio(store, channel)
        }
        SearchBar(store, colors, lines, names = followScreen == "irc")
        Row(Modifier.weight(1f).fillMaxWidth()) {
            if (followScreen == "irc" && store.showNickList) {
                NickColumn(store, colors, Modifier.width(124.dp).fillMaxHeight())
            }
            Box(Modifier.weight(1f).fillMaxHeight()) {
                val hint = if (followScreen == "twitch-chat" && store.defaultTwitch.isBlank() && store.lastTwitch.isBlank()) {
                    "Add your Twitch channel in Setup."
                } else {
                    "No lines yet."
                }
                MessageList(store, lines, store.query, fromCopied = false, follow = store.screen == followScreen, roomIcons = roomIcons, emptyHint = hint)
                store.userPanel?.let { panel ->
                    UserLines(store, colors, panel)
                }
            }
        }
    }
}

@Composable
private fun SearchBar(store: DuoStore, colors: Palette, lines: List<ChatMessage>, names: Boolean = false) {
    val hits = remember(lines, store.query) { matchIndexes(lines, store.query) }
    Row(Modifier.fillMaxWidth().background(colors.bar).padding(8.dp), verticalAlignment = Alignment.CenterVertically) {
        OutlinedTextField(
            value = store.query,
            onValueChange = { store.query = it },
            modifier = Modifier.weight(1f),
            singleLine = true,
            placeholder = { Text("Find in this log", color = colors.muted) },
            textStyle = androidx.compose.ui.text.TextStyle(color = colors.text)
        )
        Spacer(Modifier.width(6.dp))
        Button(onClick = { jump(store, hits, -1) }, shape = RoundedCornerShape(8.dp)) { Text("Previous") }
        Spacer(Modifier.width(4.dp))
        Button(onClick = { jump(store, hits, 1) }, shape = RoundedCornerShape(8.dp)) { Text("Next") }
        if (names) {
            Spacer(Modifier.width(4.dp))
            Button(onClick = { store.chooseShowNickList(!store.showNickList) }, shape = RoundedCornerShape(8.dp)) { Text("Names") }
        }
    }
}

@Composable
private fun NickColumn(store: DuoStore, colors: Palette, modifier: Modifier) {
    val lines = store.nickLines
    Column(modifier.background(colors.bar)) {
        val count = lines.count { !it.header }
        Text(
            if (count == 0) "Names" else "$count",
            color = colors.muted,
            fontSize = 12.sp,
            modifier = Modifier.padding(horizontal = 8.dp, vertical = 6.dp)
        )
        if (lines.isEmpty()) {
            Text("Names show up when IRC joins.", Modifier.padding(horizontal = 8.dp), color = colors.muted, fontSize = 12.sp)
            return
        }
        LazyColumn(Modifier.fillMaxSize()) {
            items(lines, key = { line -> if (line.header) "h:${line.text}" else "u:${line.login.lowercase()}" }) { line ->
                if (line.header) {
                    Text(
                        line.text,
                        color = colors.muted,
                        fontSize = 12.sp,
                        fontWeight = FontWeight.SemiBold,
                        modifier = Modifier.padding(start = 8.dp, end = 8.dp, top = 8.dp, bottom = 2.dp)
                    )
                } else {
                    Text(
                        line.prefix + line.text,
                        color = colors.text,
                        fontSize = 13.sp,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                        modifier = Modifier
                            .fillMaxWidth()
                            .clickable { store.mentionNick(line.text) }
                            .padding(horizontal = 8.dp, vertical = 4.dp)
                    )
                }
            }
        }
    }
}

private var searchCursor = 0

private fun jump(store: DuoStore, hits: List<Int>, direction: Int) {
    if (hits.isEmpty()) {
        store.status = "No matches."
        return
    }
    searchCursor = (searchCursor + direction).floorMod(hits.size)
    store.status = "Match ${searchCursor + 1} of ${hits.size}."
}

private fun Int.floorMod(size: Int): Int = ((this % size) + size) % size

private fun matchIndexes(lines: List<ChatMessage>, query: String): List<Int> {
    if (query.isBlank()) return emptyList()
    return lines.mapIndexedNotNull { index, msg ->
        if (plainLine(msg).contains(query, ignoreCase = true)) index else null
    }
}

@Composable
private fun MessageList(store: DuoStore, lines: List<ChatMessage>, query: String, fromCopied: Boolean, follow: Boolean, scrollToId: Long? = null, roomIcons: Boolean = true, emptyHint: String = "No lines yet.") {
    val state = rememberLazyListState()
    var seen by remember { mutableStateOf(0) }
    LaunchedEffect(scrollToId, lines.size) {
        if (scrollToId == null) return@LaunchedEffect
        val index = lines.indexOfFirst { it.id == scrollToId }
        if (index >= 0) state.scrollToItem(index)
    }
    LaunchedEffect(lines.size, follow) {
        if (!follow || lines.isEmpty()) return@LaunchedEffect
        val last = state.layoutInfo.visibleItemsInfo.lastOrNull()?.index ?: -1
        val previous = seen
        val nearBottom = previous == 0 || last < 0 || last >= previous - 1
        seen = lines.size
        if (nearBottom) state.scrollToItem(lines.lastIndex)
    }
    LaunchedEffect(searchCursor, query) {
        val hits = matchIndexes(lines, query)
        val index = hits.getOrNull(searchCursor) ?: return@LaunchedEffect
        state.animateScrollToItem(index)
    }
    if (lines.isEmpty()) {
        Text(
            emptyHint,
            Modifier.padding(16.dp),
            color = palette(store.themeName).muted
        )
        return
    }
    LazyColumn(state = state, modifier = Modifier.fillMaxSize()) {
        items(lines, key = { it.id }) { msg ->
            ChatRow(store, msg, query, fromCopied, roomIcons = roomIcons)
        }
    }
}

private val nickPalette = intArrayOf(
    0xFFFF0000.toInt(), 0xFF0000FF.toInt(), 0xFF00FF00.toInt(), 0xFFB22222.toInt(), 0xFFFF7F50.toInt(),
    0xFF9ACD32.toInt(), 0xFFFF4500.toInt(), 0xFF2E8B57.toInt(), 0xFFDAA520.toInt(), 0xFFD2691E.toInt(),
    0xFF5F9EA0.toInt(), 0xFF1E90FF.toInt(), 0xFFFF69B4.toInt(), 0xFF8A2BE2.toInt(), 0xFF00FF7F.toInt()
)

private fun nickInk(name: String, given: String, onLight: Boolean): androidx.compose.ui.graphics.Color? {
    val who = name.trim()
    if (who.isEmpty() || who.equals("System", ignoreCase = true) || who.equals("StreamElements", ignoreCase = true)) return null
    return readableName(parseHex(given) ?: defaultNick(who), onLight)
}

private fun defaultNick(name: String): Int {
    if (name.isEmpty()) return nickPalette[0]
    val index = (name[0].code + name.last().code) % nickPalette.size
    return nickPalette[if (index < 0) index + nickPalette.size else index]
}

private fun parseHex(raw: String): Int? {
    val text = raw.trim()
    if (!Regex("^#[0-9A-Fa-f]{6}$").matches(text)) return null
    return text.substring(1).toInt(16) or 0xFF000000.toInt()
}

private fun readableName(color: Int, onLight: Boolean): androidx.compose.ui.graphics.Color {
    var red = (color shr 16) and 255
    var green = (color shr 8) and 255
    var blue = color and 255
    repeat(6) {
        val luma = (0.2126 * red + 0.7152 * green + 0.0722 * blue) / 255.0
        when {
            !onLight && luma < 0.45 -> {
                red = mixChannel(red, 255)
                green = mixChannel(green, 255)
                blue = mixChannel(blue, 255)
            }
            onLight && luma > 0.6 -> {
                red = mixChannel(red, 0)
                green = mixChannel(green, 0)
                blue = mixChannel(blue, 0)
            }
            else -> return androidx.compose.ui.graphics.Color(android.graphics.Color.rgb(red, green, blue))
        }
    }
    return androidx.compose.ui.graphics.Color(android.graphics.Color.rgb(red, green, blue))
}

private fun mixChannel(channel: Int, toward: Int) = (channel + (toward - channel) * 0.25).toInt().coerceIn(0, 255)

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun ChatRow(store: DuoStore, msg: ChatMessage, query: String, fromCopied: Boolean, menu: Boolean = true, roomIcons: Boolean = true) {
    val onLight = darkensTwitchText(store.themeName) && msg.platform == "twitch"
    val textColor = if (onLight) androidx.compose.ui.graphics.Color(0xFF1A1A1A) else androidx.compose.ui.graphics.Color(0xFFEFEFF1)
    val timeColor = if (onLight) androidx.compose.ui.graphics.Color(0xFF4A4A4A) else androidx.compose.ui.graphics.Color(0xFFAAAAAA)
    val bg = if (msg.platform == "twitch") twitchBg else youtubeBg
    val accent = if (msg.platform == "twitch") twitchAccent else youtubeAccent
    val source = store.userPanel?.sourceId == msg.id
    val reply = visibleParts(msg).first
    val parts = visibleParts(msg).second.ifEmpty { listOf(ChatPart(content = msg.text)) }
    val rules = store.highlightRules()
    val nameTone = highlightForWhole(msg.user, rules)
    val textSize = store.messageFont
    val timeSize = (textSize - 2).coerceAtLeast(9)
    val icon = (16 * textSize / 14).coerceAtLeast(12)
    val badge = (16 * textSize / 14).coerceAtLeast(12)
    val emote = (22 * textSize / 14).coerceAtLeast(14)
    Row(
        Modifier.fillMaxWidth()
            .then(if (source) Modifier.border(2.dp, androidx.compose.ui.graphics.Color(0xFFFFA500), RoundedCornerShape(6.dp)) else Modifier)
            .background(bg)
            .padding(start = 3.dp)
            .background(bg)
    ) {
        Box(Modifier.width(3.dp).heightIn(min = (store.messageHeight * 2 + textSize + 8).dp).background(accent))
        FlowRow(
            Modifier.weight(1f).padding(horizontal = 8.dp, vertical = store.messageHeight.dp),
            verticalArrangement = Arrangement.Center
        ) {
            if (roomIcons) {
                Image(
                    painterResource(if (msg.platform == "twitch") R.drawable.twitch_icon else R.drawable.youtube_icon),
                    contentDescription = msg.platform,
                    modifier = Modifier.size(icon.dp).padding(end = 4.dp)
                )
            }
            Text(msg.shownTime, color = timeColor, fontSize = timeSize.sp, modifier = Modifier.padding(end = 6.dp))
            msg.badges.forEach { item ->
                EmoteImage(item.src, item.alt, badge, textColor, timeSize)
            }
            if (msg.subYears.isNotBlank()) {
                Text(msg.subYears, color = timeColor, fontSize = (textSize - 3).coerceAtLeast(9).sp, modifier = Modifier.padding(end = 4.dp))
            }
            val nick = nickInk(msg.user, msg.nameColor, onLight)
            Text(
                msg.user,
                color = nameTone?.ink ?: nick ?: textColor,
                fontSize = textSize.sp,
                fontWeight = FontWeight.Bold,
                modifier = Modifier
                    .padding(end = 6.dp)
                    .then(if (nick != null) Modifier.border(2.dp, nick, RoundedCornerShape(6.dp)) else Modifier)
                    .background(nameTone?.fill ?: androidx.compose.ui.graphics.Color.Transparent, RoundedCornerShape(6.dp))
                    .padding(horizontal = if (nick != null) 4.dp else 0.dp)
                    .then(if (menu) Modifier.pointerInput(msg.id) {
                        detectTapGestures(onLongPress = { store.menu = MenuRequest(msg, fromCopied) })
                    } else Modifier)
            )
            if (reply.isNotBlank()) {
                Text(mark(reply, query, rules), color = timeColor, fontSize = timeSize.sp, modifier = Modifier.padding(end = 6.dp))
            }
            parts.forEach { part ->
                if (part.type == "emote" && part.src.isNotBlank()) {
                    EmoteImage(part.src, part.alt.ifBlank { part.content }, emote, textColor, timeSize)
                } else if (part.content.isNotBlank()) {
                    MentionText(store, part.content, query, rules, textColor, textSize)
                }
            }
        }
    }
}

@Composable
private fun EmoteImage(src: String, alt: String, size: Int, textColor: androidx.compose.ui.graphics.Color, font: Int = 12) {
    SubcomposeAsyncImage(
        model = src,
        contentDescription = alt,
        modifier = Modifier.height(size.dp).padding(end = 2.dp),
        contentScale = ContentScale.Fit,
        error = { Text(alt, color = textColor, fontSize = font.sp) }
    )
}

private fun mark(text: String, query: String, rules: List<Pair<String, String>> = emptyList()): AnnotatedString {
    val spans = highlightSpans(text, rules, query)
    if (spans.none { it.color != null }) return AnnotatedString(text)
    return buildAnnotatedString {
        spans.forEach { span ->
            val tone = span.color?.let { highlightTone(it) }
            if (tone == null) append(span.text)
            else withStyle(SpanStyle(background = tone.fill, color = tone.ink)) { append(span.text) }
        }
    }
}

@Composable
private fun UserLines(store: DuoStore, colors: Palette, panel: UserPanel) {
    val shown = if (store.userQuery.isBlank()) panel.lines else panel.lines.filter {
        plainLine(it).contains(store.userQuery, ignoreCase = true)
    }
    Column(Modifier.fillMaxSize().background(colors.window)) {
        Row(Modifier.fillMaxWidth().background(colors.bar).padding(8.dp), verticalAlignment = Alignment.CenterVertically) {
            Text(panel.title, color = colors.text, fontWeight = FontWeight.SemiBold, modifier = Modifier.weight(1f), maxLines = 1, overflow = TextOverflow.Ellipsis)
            TextButton(onClick = { store.userPanel = null }) { Text("Close", color = colors.text) }
        }
        OutlinedTextField(
            value = store.userQuery,
            onValueChange = { store.userQuery = it },
            modifier = Modifier.fillMaxWidth().padding(8.dp),
            singleLine = true,
            placeholder = { Text("Find in these lines", color = colors.muted) },
            textStyle = androidx.compose.ui.text.TextStyle(color = colors.text)
        )
        MessageList(store, shown, store.userQuery, fromCopied = false, follow = false, scrollToId = panel.sourceId)
    }
}

@Composable
private fun CopiedPage(store: DuoStore, colors: Palette) {
    Column(Modifier.fillMaxSize().background(colors.window)) {
        Row(Modifier.fillMaxWidth().background(colors.bar).padding(8.dp), verticalAlignment = Alignment.CenterVertically) {
            Text("Scratch pad", color = colors.text, fontWeight = FontWeight.SemiBold, modifier = Modifier.weight(1f))
            Button(onClick = { store.copyAll() }, shape = RoundedCornerShape(8.dp)) { Text("Copy all") }
        }
        MessageList(store, store.copied, "", fromCopied = true, follow = false)
    }
}

@Composable
private fun LogViewerPage(store: DuoStore, colors: Palette) {
    Column(Modifier.fillMaxSize().background(colors.window)) {
        Column(Modifier.fillMaxWidth().background(colors.bar).padding(8.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text("LogViewer ${store.savedDay}", color = colors.text, fontWeight = FontWeight.SemiBold, modifier = Modifier.weight(1f))
                Text("Saved file", color = colors.muted)
            }
            Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.horizontalScroll(rememberScrollState()).padding(top = 6.dp)) {
                listOf("lines" to "Lines", "chat" to "Chat Bubbles", "words" to "Word Bubbles").forEach { (id, label) ->
                    TabButton(label, store.logView == id, tabSteps[2], colors) { store.showLogView(id) }
                }
            }
        }
        Box(Modifier.weight(1f).fillMaxWidth()) {
            when (store.logView) {
                "chat" -> LogChatBubbles(store, colors)
                "words" -> LogWordBubbles(store, colors)
                else -> MessageList(store, store.savedLog, store.query, fromCopied = false, follow = false)
            }
        }
    }
}

@Composable
private fun LogChatBubbles(store: DuoStore, colors: Palette) {
    val total = store.savedLog.count { msg ->
        store.logBubbleScope == "all" || msg.platform.equals(store.logBubbleScope, ignoreCase = true)
    }
    val maxStart = (total - store.bubbleLimit).coerceAtLeast(0)
    val start = if (store.logBubbleFollow) maxStart else store.logBubbleStart.coerceIn(0, maxStart)
    val bubbles = remember(store.logBubbleScope, start, store.savedLog.size) {
        buildChatBubbles(store.savedLog.toList(), store.logBubbleScope, store.bubbleLimit, start)
    }
    Column(Modifier.fillMaxSize()) {
        Column(Modifier.fillMaxWidth().padding(8.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.horizontalScroll(rememberScrollState())) {
                listOf("all" to "All", "twitch" to "Twitch", "youtube" to "YouTube").forEach { (id, label) ->
                    TabButton(label, store.logBubbleScope == id, tabSteps[2], colors) {
                        store.logBubbleScope = id
                        store.logBubbleFollow = true
                    }
                }
                Button(onClick = {
                    store.logBubbleScale = 1f
                    store.logBubblePan = Offset.Zero
                }, shape = RoundedCornerShape(8.dp)) { Text("Fit") }
            }
            Text(
                when {
                    bubbles.isEmpty() -> "No messages in this view."
                    store.logBubbleFollow && total <= store.bubbleLimit -> "${bubbles.size} messages"
                    store.logBubbleFollow -> "Latest ${store.bubbleLimit} messages"
                    else -> "Messages ${start + 1}–${start + bubbles.size} of $total"
                },
                color = colors.muted,
                fontSize = 12.sp
            )
            if (maxStart > 0) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text("Start", color = colors.muted, fontSize = 12.sp)
                    Slider(
                        value = start.toFloat(),
                        onValueChange = { value ->
                            val next = value.roundToInt().coerceIn(0, maxStart)
                            store.logBubbleStart = next
                            store.logBubbleFollow = next >= maxStart
                        },
                        valueRange = 0f..maxStart.toFloat(),
                        modifier = Modifier.weight(1f).padding(horizontal = 8.dp)
                    )
                    Text("Latest", color = colors.muted, fontSize = 12.sp)
                }
            }
        }
        Box(Modifier.weight(1f).fillMaxWidth()) {
            ChatCloud(
                store,
                bubbles,
                scaleOf = { store.logBubbleScale },
                panOf = { store.logBubblePan },
                onView = { scale, pan ->
                    store.logBubbleScale = scale
                    store.logBubblePan = pan
                },
                onTap = { store.logSelectedBubble = it },
                onLongPress = { store.menu = MenuRequest(it, false) },
                onFit = {
                    store.logBubbleScale = 1f
                    store.logBubblePan = Offset.Zero
                }
            )
        }
        store.logSelectedBubble?.let { msg ->
            ChatRow(store, msg, "", false)
        }
    }
}

@Composable
private fun LogWordBubbles(store: DuoStore, colors: Palette) {
    val viewKey = "${store.logWordScope}|${store.logWordLimit}|${store.logHideCommon}|${store.savedLog.size}"
    LaunchedEffect(viewKey) {
        store.logCloudScale = 1f
        store.logCloudPan = Offset.Zero
        store.prepareLogWords()
    }
    val result = store.logWordPicture
    val summary = when {
        result == null -> "Making this view…"
        else -> "${result.messages} msgs · ${wordSummary(result, store.logHideCommon)}"
    }
    Column(Modifier.fillMaxSize()) {
        Column(Modifier.fillMaxWidth().padding(8.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.horizontalScroll(rememberScrollState())) {
                listOf("all" to "All", "twitch" to "Twitch", "youtube" to "YouTube").forEach { (id, label) ->
                    TabButton(label, store.logWordScope == id, tabSteps[2], colors) { store.logWordScope = id }
                }
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Checkbox(checked = store.logHideCommon, onCheckedChange = { store.logHideCommon = it })
                    Text("Common words", color = colors.text)
                }
                Button(onClick = {
                    store.logCloudScale = 1f
                    store.logCloudPan = Offset.Zero
                }, shape = RoundedCornerShape(8.dp)) { Text("Fit") }
            }
            Text(summary, color = colors.muted, fontSize = 12.sp)
            Slider(
                value = store.logWordLimit.toFloat(),
                onValueChange = { store.logWordLimit = it.roundToInt().coerceIn(10, 1000) },
                valueRange = 10f..1000f
            )
        }
        Box(Modifier.weight(1f).fillMaxWidth()) {
            if (result == null) {
                Text("Making this view…", Modifier.padding(16.dp), color = colors.muted)
            } else {
                LogWordCloud(store, result)
            }
        }
        val lines = result?.bubbles?.firstOrNull { it.key == store.logSelectedKey }?.lines.orEmpty()
        if (lines.isNotEmpty()) {
            LazyColumn(Modifier.fillMaxWidth().height(160.dp)) {
                items(lines, key = { it.id }) { msg -> ChatRow(store, msg, "", false) }
            }
        }
    }
}

@Composable
private fun LogWordCloud(store: DuoStore, result: WordCloudResult) {
    BoxWithConstraints(Modifier.fillMaxSize().clipToBounds()) {
        val density = LocalDensity.current
        val width = with(density) { maxWidth.toPx() }
        val height = with(density) { maxHeight.toPx() }
        val drawn = layoutBubbles(result.bubbles, width, height, store.logCloudScale, store.logCloudPan)
        val rules = store.highlightRules()
        Canvas(Modifier.fillMaxSize()) {
            if (drawn.isEmpty()) return@Canvas
            val count = drawn.size.coerceAtLeast(1)
            val paint = android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG).apply {
                textAlign = android.graphics.Paint.Align.CENTER
                typeface = android.graphics.Typeface.DEFAULT_BOLD
            }
            drawn.forEachIndexed { index, item ->
                if (!bubbleOnScreen(item.center, item.radius, size.width, size.height)) return@forEachIndexed
                val t = if (count == 1) 1.0 else index / (count - 1.0)
                val saved = highlightForWhole(item.bubble.label, rules)
                val fill = saved?.fill ?: bubbleFill(store.themeName, t)
                drawCircle(fill, item.radius, item.center)
                paint.color = (saved?.ink ?: bubbleLabel(fill)).toArgb()
                paint.textSize = (item.radius * 0.42f).coerceIn(10f, 28f)
                val limit = item.radius * 1.7f
                while (paint.measureText(item.bubble.label) > limit && paint.textSize > 8f) paint.textSize *= 0.9f
                val baseline = item.center.y - (paint.ascent() + paint.descent()) / 2f
                drawContext.canvas.nativeCanvas.drawText(item.bubble.label, item.center.x, baseline, paint)
            }
        }
        Box(
            Modifier.fillMaxSize().pointerInput(drawn) {
                detectTapGestures(
                    onTap = { pos ->
                        hitBubble(drawn, pos)?.let {
                            store.logSelectedKey = it.bubble.key
                        }
                    },
                    onDoubleTap = {
                        store.logCloudScale = 1f
                        store.logCloudPan = Offset.Zero
                    }
                )
            }.pointerInput(width, height) {
                awaitEachGesture {
                    awaitFirstDown(requireUnconsumed = false)
                    var lastSpan = 0f
                    var lastCentroid = Offset.Zero
                    while (true) {
                        val event = awaitPointerEvent()
                        val pressed = event.changes.filter { it.pressed }
                        if (pressed.size >= 2) {
                            store.blockSwipe = true
                            val centroid = pressed.fold(Offset.Zero) { acc, change -> acc + change.position } / pressed.size.toFloat()
                            val span = (pressed[0].position - pressed[1].position).getDistance().coerceAtLeast(1f)
                            if (lastSpan > 0f) {
                                val previous = store.logCloudScale.coerceAtLeast(0.01f)
                                val next = (previous * (span / lastSpan).coerceIn(0.8f, 1.25f)).coerceIn(0.25f, 40f)
                                val factor = next / previous
                                val center = Offset(width / 2f, height / 2f)
                                val pan = store.logCloudPan
                                store.logCloudScale = next
                                store.logCloudPan = centroid - center - (centroid - center - pan) * factor + (centroid - lastCentroid)
                            }
                            lastSpan = span
                            lastCentroid = centroid
                            event.changes.forEach { it.consume() }
                        } else if (pressed.isEmpty()) break
                    }
                    store.blockSwipe = false
                }
            }
        )
    }
}

@Composable
private fun ErrorLogPage(store: DuoStore, colors: Palette) {
    val scroll = rememberScrollState()
    LaunchedEffect(store.errorText) { scroll.scrollTo(scroll.maxValue) }
    Column(Modifier.fillMaxSize().background(colors.window)) {
        Text(
            "Error Logs",
            color = colors.text,
            fontWeight = FontWeight.SemiBold,
            modifier = Modifier.fillMaxWidth().background(colors.bar).padding(12.dp)
        )
        Text(
            store.errorText,
            color = colors.text,
            fontSize = 13.sp,
            modifier = Modifier.weight(1f).verticalScroll(scroll).padding(12.dp)
        )
    }
}

@Composable
private fun ChatBubblesPage(store: DuoStore, colors: Palette) {
    val viewKey = store.bubbleScope
    LaunchedEffect(viewKey) {
        store.bubbleScale = 1f
        store.bubblePan = Offset.Zero
    }
    val total = store.messages.count { msg ->
        store.bubbleScope == "all" || msg.platform.equals(store.bubbleScope, ignoreCase = true)
    }
    val maxStart = (total - store.bubbleLimit).coerceAtLeast(0)
    val start = if (store.bubbleFollow) maxStart else store.bubbleStart.coerceIn(0, maxStart)
    val liveMark = if (store.bubbleFollow) total else -1
    val bubbles = remember(store.bubbleScope, start, liveMark) {
        buildChatBubbles(store.messages.toList(), store.bubbleScope, store.bubbleLimit, start)
    }
    Column(Modifier.fillMaxSize().background(colors.window)) {
        Column(Modifier.fillMaxWidth().background(colors.bar).padding(8.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.horizontalScroll(rememberScrollState())) {
                listOf("all" to "All", "twitch" to "Twitch", "youtube" to "YouTube").forEach { (id, label) ->
                    TabButton(label, store.bubbleScope == id, tabSteps[2], colors) {
                        store.bubbleScope = id
                        store.bubbleFollow = true
                    }
                }
                Button(onClick = {
                    store.bubbleScale = 1f
                    store.bubblePan = Offset.Zero
                }, shape = RoundedCornerShape(8.dp)) { Text("Fit") }
            }
            Text(
                when {
                    bubbles.isEmpty() -> "No messages in this view."
                    store.bubbleFollow && total <= store.bubbleLimit -> "${bubbles.size} messages"
                    store.bubbleFollow -> "Latest ${store.bubbleLimit} messages"
                    else -> "Messages ${start + 1}–${start + bubbles.size} of $total"
                },
                color = colors.muted,
                fontSize = 12.sp
            )
            if (maxStart > 0) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text("Start", color = colors.muted, fontSize = 12.sp)
                    Slider(
                        value = start.toFloat(),
                        onValueChange = { value ->
                            val next = value.roundToInt().coerceIn(0, maxStart)
                            store.bubbleStart = next
                            store.bubbleFollow = next >= maxStart
                        },
                        valueRange = 0f..maxStart.toFloat(),
                        modifier = Modifier.weight(1f).padding(horizontal = 8.dp)
                    )
                    Text("Latest", color = colors.muted, fontSize = 12.sp)
                }
            }
        }
        Box(Modifier.weight(1f).fillMaxWidth()) {
            ChatCloud(
                store,
                bubbles,
                scaleOf = { store.bubbleScale },
                panOf = { store.bubblePan },
                onView = { scale, pan ->
                    store.bubbleScale = scale
                    store.bubblePan = pan
                },
                onTap = { store.selectedBubble = it },
                onLongPress = { store.menu = MenuRequest(it, false) },
                onFit = {
                    store.bubbleScale = 1f
                    store.bubblePan = Offset.Zero
                }
            )
        }
        store.selectedBubble?.let { msg ->
            ChatRow(store, msg, "", false)
        }
    }
}

@Composable
private fun ChatCloud(
    store: DuoStore,
    bubbles: List<ChatBubble>,
    scaleOf: () -> Float,
    panOf: () -> Offset,
    onView: (Float, Offset) -> Unit,
    onTap: (ChatMessage) -> Unit,
    onLongPress: (ChatMessage) -> Unit,
    onFit: () -> Unit
) {
    BoxWithConstraints(Modifier.fillMaxSize().clipToBounds()) {
        val density = LocalDensity.current
        val width = with(density) { maxWidth.toPx() }
        val height = with(density) { maxHeight.toPx() }
        val drawn = layoutChats(bubbles, width, height, scaleOf(), panOf())
        val rules = store.highlightRules()
        Canvas(Modifier.fillMaxSize()) {
            val paint = android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG).apply {
                textAlign = android.graphics.Paint.Align.CENTER
                color = android.graphics.Color.WHITE
            }
            drawn.forEach { item ->
                if (!bubbleOnScreen(item.center, item.radius, size.width, size.height)) return@forEach
                val twitch = item.bubble.message.platform.equals("twitch", ignoreCase = true)
                drawCircle(if (twitch) androidx.compose.ui.graphics.Color(0xFF4A2F78) else androidx.compose.ui.graphics.Color(0xFF1A1A1A), item.radius, item.center)
                drawCircle(if (twitch) twitchAccent else youtubeAccent, item.radius, item.center, style = Stroke(3f))
                if (item.radius < 22f) return@forEach
                paint.textSize = (item.radius * 0.16f).coerceIn(9f, 16f)
                val box = item.radius * 1.15f
                val lines = wrapText(paint, item.bubble.message.user + "\n" + item.bubble.message.shownTime + "\n" + item.bubble.body, box, 6)
                val block = lines.size * paint.textSize * 1.15f
                var y = item.center.y - block / 2f - paint.ascent()
                lines.forEach { line ->
                    drawHighlightedLine(drawContext.canvas.nativeCanvas, line, item.center.x, y, paint, rules)
                    y += paint.textSize * 1.15f
                }
            }
        }
        if (drawn.isEmpty()) {
            Text("No messages in this view.", Modifier.padding(16.dp), color = palette(store.themeName).muted)
        }
        Box(
            Modifier.fillMaxSize()
                .pointerInput(drawn) {
                    detectTapGestures(
                        onTap = { pos -> hitChat(drawn, pos)?.let { onTap(it.bubble.message) } },
                        onLongPress = { pos ->
                            hitChat(drawn, pos)?.let { onLongPress(it.bubble.message) }
                        },
                        onDoubleTap = { onFit() }
                    )
                }
                .pointerInput(width, height) {
                    awaitEachGesture {
                        awaitFirstDown(requireUnconsumed = false)
                        var lastSpan = 0f
                        var lastCentroid = Offset.Zero
                        while (true) {
                            val event = awaitPointerEvent()
                            val pressed = event.changes.filter { it.pressed }
                            if (pressed.size >= 2) {
                                store.blockSwipe = true
                                val centroid = pressed.fold(Offset.Zero) { acc, change -> acc + change.position } / pressed.size.toFloat()
                                val span = (pressed[0].position - pressed[1].position).getDistance().coerceAtLeast(1f)
                                if (lastSpan > 0f) {
                                    val previous = scaleOf().coerceAtLeast(0.01f)
                                    val next = (previous * (span / lastSpan).coerceIn(0.8f, 1.25f)).coerceIn(0.25f, 40f)
                                    val factor = next / previous
                                    val center = Offset(width / 2f, height / 2f)
                                    val pan = panOf()
                                    onView(next, centroid - center - (centroid - center - pan) * factor + (centroid - lastCentroid))
                                }
                                lastSpan = span
                                lastCentroid = centroid
                                event.changes.forEach { it.consume() }
                            } else if (pressed.isEmpty()) break
                        }
                        store.blockSwipe = false
                    }
                }
        )
    }
}

private data class DrawnChat(val bubble: ChatBubble, val center: Offset, val radius: Float)

private fun layoutChats(bubbles: List<ChatBubble>, width: Float, height: Float, scale: Float, pan: Offset): List<DrawnChat> {
    if (bubbles.isEmpty() || width < 2f || height < 2f) return emptyList()
    val minX = bubbles.minOf { it.x - it.r }
    val maxX = bubbles.maxOf { it.x + it.r }
    val minY = bubbles.minOf { it.y - it.r }
    val maxY = bubbles.maxOf { it.y + it.r }
    val fit = min((width / (maxX - minX).coerceAtLeast(1.0)), (height / (maxY - minY).coerceAtLeast(1.0))).toFloat() * 0.92f
    val cx = (minX + maxX) / 2
    val cy = (minY + maxY) / 2
    return bubbles.map { bubble ->
        DrawnChat(
            bubble,
            Offset(((bubble.x - cx) * fit * scale + width / 2 + pan.x).toFloat(), ((bubble.y - cy) * fit * scale + height / 2 + pan.y).toFloat()),
            (bubble.r * fit * scale).toFloat().coerceAtLeast(1f)
        )
    }
}

private fun bubbleOnScreen(center: Offset, radius: Float, width: Float, height: Float): Boolean {
    return center.x + radius >= 0f && center.x - radius <= width && center.y + radius >= 0f && center.y - radius <= height
}

private fun hitChat(drawn: List<DrawnChat>, pos: Offset): DrawnChat? {
    return drawn.lastOrNull { (it.center - pos).getDistance() <= it.radius }
}

private fun wrapText(paint: android.graphics.Paint, text: String, width: Float, maxLines: Int): List<String> {
    val lines = mutableListOf<String>()
    text.split('\n').forEach { paragraph ->
        var rest = paragraph
        while (rest.isNotEmpty() && lines.size < maxLines) {
            val count = paint.breakText(rest, true, width, null).coerceAtLeast(1)
            lines.add(rest.substring(0, count).trim())
            rest = rest.substring(count).trimStart()
        }
    }
    return if (lines.isEmpty()) listOf("") else lines.take(maxLines)
}

@Composable
private fun WordsPage(store: DuoStore, colors: Palette) {
    val viewKey = "${store.wordScope}|${store.wordLimit}|${store.hideCommon}|${store.wordUser}"
    LaunchedEffect(viewKey) {
        store.cloudScale = 1f
        store.cloudPan = Offset.Zero
        store.prepareWordPicture()
    }
    val result = store.wordPicture
    val summary = when {
        result == null -> "Making this view…"
        store.wordUser.isNotEmpty() -> "${store.wordUser} · ${result.messages} msgs · ${wordSummary(result, store.hideCommon)}"
        else -> "${result.messages} msgs · ${wordSummary(result, store.hideCommon)}"
    }
    Column(Modifier.fillMaxSize().background(colors.window)) {
        Column(Modifier.fillMaxWidth().background(colors.bar).padding(8.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.horizontalScroll(rememberScrollState())) {
                listOf("all" to "All", "twitch" to "Twitch", "youtube" to "YouTube").forEach { (id, label) ->
                    TabButton(label, store.wordScope == id, tabSteps[2], colors) { store.wordScope = id }
                }
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Checkbox(checked = store.hideCommon, onCheckedChange = { store.hideCommon = it })
                    Text("Common words", color = colors.text)
                }
                Button(onClick = {
                    store.cloudScale = 1f
                    store.cloudPan = Offset.Zero
                }, shape = RoundedCornerShape(8.dp)) { Text("Fit") }
                if (store.wordUser.isNotEmpty()) {
                    Button(onClick = { store.closeUserWords(store.wordUser) }, shape = RoundedCornerShape(8.dp)) { Text("Close") }
                }
            }
            Text(summary, color = colors.muted, fontSize = 12.sp)
            Slider(
                value = store.wordLimit.toFloat(),
                onValueChange = { store.wordLimit = it.roundToInt().coerceIn(10, 1000) },
                valueRange = 10f..1000f
            )
        }
        Box(Modifier.weight(1f).fillMaxWidth()) {
            if (result == null) {
                Text("Making this view…", Modifier.padding(16.dp), color = colors.muted)
            } else {
                WordCloudView(store, colors, result)
            }
        }
        val lines = if (store.notes != null) store.branchLines else result?.bubbles?.firstOrNull { it.key == store.selectedKey }?.lines.orEmpty()
        if (lines.isNotEmpty()) {
            LazyColumn(Modifier.fillMaxWidth().height(180.dp).background(colors.window)) {
                items(lines, key = { it.id }) { msg -> ChatRow(store, msg, "", false) }
            }
        }
    }
}

private data class DrawnBubble(
    val bubble: WordBubble,
    val center: Offset,
    val radius: Float,
    val fit: Float
)

private fun layoutBubbles(bubbles: List<WordBubble>, width: Float, height: Float, scale: Float, pan: Offset): List<DrawnBubble> {
    if (bubbles.isEmpty() || width < 2f || height < 2f) return emptyList()
    val minX = bubbles.minOf { it.x - it.r }
    val maxX = bubbles.maxOf { it.x + it.r }
    val minY = bubbles.minOf { it.y - it.r }
    val maxY = bubbles.maxOf { it.y + it.r }
    val bw = (maxX - minX).coerceAtLeast(1.0)
    val bh = (maxY - minY).coerceAtLeast(1.0)
    val fit = min(width / bw, height / bh).toFloat() * 0.92f
    val cx = (minX + maxX) / 2
    val cy = (minY + maxY) / 2
    return bubbles.map { bubble ->
        val sx = ((bubble.x - cx) * fit * scale + width / 2 + pan.x).toFloat()
        val sy = ((bubble.y - cy) * fit * scale + height / 2 + pan.y).toFloat()
        DrawnBubble(bubble, Offset(sx, sy), (bubble.r * fit * scale).toFloat().coerceAtLeast(1f), fit)
    }
}

@Composable
private fun WordCloudView(store: DuoStore, colors: Palette, result: WordCloudResult) {
    BoxWithConstraints(Modifier.fillMaxSize().clipToBounds()) {
        val density = LocalDensity.current
        val width = with(density) { maxWidth.toPx() }
        val height = with(density) { maxHeight.toPx() }
        val drawn = layoutBubbles(result.bubbles, width, height, store.cloudScale, store.cloudPan)
        val rules = store.highlightRules()
        Canvas(Modifier.fillMaxSize()) {
            if (drawn.isEmpty()) return@Canvas
            val count = drawn.size.coerceAtLeast(1)
            val paint = android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG).apply {
                textAlign = android.graphics.Paint.Align.CENTER
                typeface = android.graphics.Typeface.DEFAULT_BOLD
            }
            drawn.forEachIndexed { index, item ->
                if (!bubbleOnScreen(item.center, item.radius, size.width, size.height)) return@forEachIndexed
                val t = if (count == 1) 1.0 else index / (count - 1.0)
                val highlighted = store.highlighted.contains(item.bubble.key)
                val saved = highlightForWhole(item.bubble.label, rules)
                val fill = saved?.fill ?: if (highlighted) gold else bubbleFill(store.themeName, t)
                drawCircle(fill, item.radius, item.center)
                if (highlighted) drawCircle(gold, item.radius + 4f, item.center, style = Stroke(4f))
                paint.color = (saved?.ink ?: bubbleLabel(fill)).toArgb()
                paint.textSize = (item.radius * 0.42f).coerceIn(10f, 28f)
                val limit = item.radius * 1.7f
                while (paint.measureText(item.bubble.label) > limit && paint.textSize > 8f) {
                    paint.textSize *= 0.9f
                }
                val baseline = item.center.y - (paint.ascent() + paint.descent()) / 2f
                drawContext.canvas.nativeCanvas.drawText(item.bubble.label, item.center.x, baseline, paint)
            }
        }
        if (drawn.isEmpty()) {
            Text("No words in this view.", Modifier.padding(16.dp), color = colors.muted)
        }
        drawn.let { bubbles ->
            store.flatten(store.notes).forEach { note ->
                val host = bubbles.firstOrNull { it.bubble.key.equals(note.key, ignoreCase = true) } ?: return@forEach
                val noteWidth = if (note.small) 180.dp else 240.dp
                val widthPx = with(density) { noteWidth.toPx() }
                val x = (host.center.x - widthPx / 2).coerceIn(0f, (width - widthPx).coerceAtLeast(0f))
                val y = (host.center.y - host.radius - with(density) { 64.dp.toPx() }).coerceIn(0f, (height - with(density) { 72.dp.toPx() }).coerceAtLeast(0f))
                Column(
                    Modifier
                        .offset { IntOffset(x.roundToInt(), y.roundToInt()) }
                        .zIndex(2f)
                        .width(noteWidth)
                        .clip(RoundedCornerShape(8.dp))
                        .background(androidx.compose.ui.graphics.Color(0xF0121622))
                        .padding(6.dp)
                ) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Text(note.message.user, color = androidx.compose.ui.graphics.Color.White, fontWeight = FontWeight.Bold, fontSize = if (note.small) 11.sp else 13.sp, modifier = Modifier.weight(1f), maxLines = 1)
                        Text("×", color = androidx.compose.ui.graphics.Color.White, modifier = Modifier.clickable { store.closeNote(note.id) }.padding(4.dp))
                    }
                    Text(
                        mark(plainLine(note.message), "", store.highlightRules()),
                        color = androidx.compose.ui.graphics.Color(0xFFEFEFF1),
                        fontSize = if (note.small) 11.sp else 12.sp,
                        maxLines = 3,
                        overflow = TextOverflow.Ellipsis,
                        modifier = Modifier.clickable { store.clickNote(note, result.bubbles) }
                    )
                    TextButton(onClick = { store.copyMessage(note.message) }, contentPadding = PaddingValues(0.dp)) {
                        Text("Copy", fontSize = 11.sp)
                    }
                }
            }
        }
        Box(
            Modifier
                .fillMaxSize()
                .pointerInput(drawn, result.bubbles) {
                    detectTapGestures(
                        onTap = { pos ->
                            hitBubble(drawn, pos)?.let { store.selectWord(it.bubble) }
                        },
                        onLongPress = { pos ->
                            val hit = hitBubble(drawn, pos)
                            if (hit == null) store.clearNotes() else store.pin(hit.bubble)
                        },
                        onDoubleTap = { pos ->
                            val hit = hitBubble(drawn, pos)
                            if (hit == null || drawn.isEmpty()) {
                                store.cloudScale = 1f
                                store.cloudPan = Offset.Zero
                            } else {
                                val target = (96f / (hit.bubble.r * hit.fit).toFloat()).coerceIn(0.25f, 40f)
                                val relX = ((hit.bubble.x - centerX(result.bubbles)) * hit.fit * target).toFloat()
                                val relY = ((hit.bubble.y - centerY(result.bubbles)) * hit.fit * target).toFloat()
                                store.cloudScale = target
                                store.cloudPan = Offset(-relX, -relY)
                            }
                        }
                    )
                }
                .pointerInput(width, height) {
                    awaitEachGesture {
                        awaitFirstDown(requireUnconsumed = false)
                        var lastSpan = 0f
                        var lastCentroid = Offset.Zero
                        while (true) {
                            val event = awaitPointerEvent()
                            val pressed = event.changes.filter { it.pressed }
                            if (pressed.size >= 2) {
                                store.blockSwipe = true
                                val centroid = pressed.fold(Offset.Zero) { acc, change -> acc + change.position } / pressed.size.toFloat()
                                val span = (pressed[0].position - pressed[1].position).getDistance().coerceAtLeast(1f)
                                if (lastSpan > 0f) {
                                    val zoom = (span / lastSpan).coerceIn(0.8f, 1.25f)
                                    val previous = store.cloudScale.coerceAtLeast(0.01f)
                                    val next = (previous * zoom).coerceIn(0.25f, 40f)
                                    val factor = next / previous
                                    val center = Offset(width / 2f, height / 2f)
                                    val pan = store.cloudPan
                                    store.cloudScale = next
                                    store.cloudPan = centroid - center - (centroid - center - pan) * factor + (centroid - lastCentroid)
                                }
                                lastSpan = span
                                lastCentroid = centroid
                                event.changes.forEach { it.consume() }
                            } else if (pressed.isEmpty()) {
                                break
                            }
                        }
                        store.blockSwipe = false
                    }
                }
        )
    }
}

private fun centerX(bubbles: List<WordBubble>): Double {
    if (bubbles.isEmpty()) return 0.0
    return ((bubbles.minOf { it.x - it.r } + bubbles.maxOf { it.x + it.r }) / 2)
}

private fun centerY(bubbles: List<WordBubble>): Double {
    if (bubbles.isEmpty()) return 0.0
    return ((bubbles.minOf { it.y - it.r } + bubbles.maxOf { it.y + it.r }) / 2)
}

private fun hitBubble(drawn: List<DrawnBubble>, pos: Offset): DrawnBubble? {
    return drawn.lastOrNull { (it.center - pos).getDistance() <= it.radius }
}

@Composable
private fun MessageSizeSection(store: DuoStore, colors: Palette) {
    var fontOpen by remember { mutableStateOf(false) }
    val sample = remember {
        ChatMessage(
            id = -1,
            platform = "twitch",
            user = "Won_Won_99",
            text = "IT TASTES LIKE SPACE AND PEPPERONI",
            time = "22:17:35"
        )
    }
    SectionTitle("Message buttons", colors)
    Text(
        "These are the rows in the logs. The message text starts at 14, and the time stays a little smaller. Up makes a row taller. Down makes it shorter. The sample matches every message.",
        color = colors.muted,
        fontSize = 12.sp
    )
    Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(top = 8.dp)) {
        Text("Text", color = colors.text)
        Spacer(Modifier.width(8.dp))
        Box {
            Button(onClick = { fontOpen = true }, shape = RoundedCornerShape(8.dp)) { Text("${store.messageFont}") }
            DropdownMenu(expanded = fontOpen, onDismissRequest = { fontOpen = false }) {
                messageFonts.forEach { size ->
                    DropdownMenuItem(
                        text = { Text("$size") },
                        onClick = {
                            store.chooseMessageFont(size)
                            fontOpen = false
                        }
                    )
                }
            }
        }
        Spacer(Modifier.width(16.dp))
        Text("Height", color = colors.text)
        Spacer(Modifier.width(8.dp))
        Button(
            onClick = { store.nudgeMessageHeight(1) },
            enabled = store.messageHeight < messageHeights.last(),
            shape = RoundedCornerShape(8.dp)
        ) { Text("▲") }
        Spacer(Modifier.width(4.dp))
        Button(
            onClick = { store.nudgeMessageHeight(-1) },
            enabled = store.messageHeight > messageHeights.first(),
            shape = RoundedCornerShape(8.dp)
        ) { Text("▼") }
        Text("${store.messageHeight}", color = colors.muted, modifier = Modifier.padding(start = 10.dp))
    }
    Box(
        Modifier
            .padding(top = 8.dp)
            .border(1.dp, colors.border, RoundedCornerShape(8.dp))
            .clip(RoundedCornerShape(8.dp))
    ) {
        ChatRow(store, sample, "", fromCopied = false, menu = false)
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun SetupPage(store: DuoStore, colors: Palette) {
    var twitch by remember { mutableStateOf("") }
    var youtube by remember { mutableStateOf("") }
    var highlightWord by remember { mutableStateOf("") }
    var ircToken by remember { mutableStateOf("") }
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).background(colors.window).padding(16.dp)) {
        Text("BluberryJam 1.0", color = colors.text, fontWeight = FontWeight.SemiBold, fontSize = 18.sp)
        Text("Rooms, logs, tab size, and the background. The monitor flip stays on the Windows app.", color = colors.muted, modifier = Modifier.padding(bottom = 12.dp))
        SectionTitle("Twitch channels", colors)
        EntryRow(twitch, { twitch = it }, "Channel login or link", colors, { store.addTwitch(twitch); twitch = "" }, { store.openTwitch(twitch) })
        store.twitchChannels.forEach { name ->
            RoomRow(name, name == store.defaultTwitch, colors, { store.openTwitch(name) }, { store.makeDefaultTwitch(name) }, { store.removeTwitch(name) })
        }
        SectionTitle("Twitch Chat", colors)
        Text("BluberryJam is our own list, with the color around each name. Twitch is the web page. The room stays open either way.", color = colors.muted, fontSize = 12.sp)
        Row(Modifier.padding(top = 8.dp), verticalAlignment = Alignment.CenterVertically) {
            Button(
                onClick = { store.chooseWebChat(true) },
                shape = RoundedCornerShape(8.dp),
                colors = ButtonDefaults.buttonColors(
                    containerColor = if (store.duoWebChat) androidx.compose.ui.graphics.Color(0xFF9146FF) else colors.bar,
                    contentColor = if (store.duoWebChat) androidx.compose.ui.graphics.Color.White else colors.text
                )
            ) { Text("BluberryJam") }
            Spacer(Modifier.width(8.dp))
            Button(
                onClick = { store.chooseWebChat(false) },
                shape = RoundedCornerShape(8.dp),
                colors = ButtonDefaults.buttonColors(
                    containerColor = if (store.duoWebChat) colors.bar else androidx.compose.ui.graphics.Color(0xFF9146FF),
                    contentColor = if (store.duoWebChat) colors.text else androidx.compose.ui.graphics.Color.White
                )
            ) { Text("Twitch") }
        }
        SectionTitle("Stream", colors)
        Text("Swipe right from Chat for the full picture, and swipe left to come back. Fullscreen opens Stream already filled. With chat keeps the lines under a picture that fits the panel.", color = colors.muted, fontSize = 12.sp)
        Row(Modifier.padding(top = 8.dp), verticalAlignment = Alignment.CenterVertically) {
            Button(
                onClick = { store.chooseFullStream(false) },
                shape = RoundedCornerShape(8.dp),
                colors = ButtonDefaults.buttonColors(
                    containerColor = if (store.fullStream) colors.bar else androidx.compose.ui.graphics.Color(0xFF9146FF),
                    contentColor = if (store.fullStream) colors.text else androidx.compose.ui.graphics.Color.White
                )
            ) { Text("With chat") }
            Spacer(Modifier.width(8.dp))
            Button(
                onClick = { store.chooseFullStream(true) },
                shape = RoundedCornerShape(8.dp),
                colors = ButtonDefaults.buttonColors(
                    containerColor = if (store.fullStream) androidx.compose.ui.graphics.Color(0xFF9146FF) else colors.bar,
                    contentColor = if (store.fullStream) androidx.compose.ui.graphics.Color.White else colors.text
                )
            ) { Text("Fullscreen") }
        }
        SectionTitle("Twitch EventSub", colors)
        Text(
            if (store.eventSubLogin.isBlank()) "Reads and sends Twitch chat straight from Twitch, so the page can't time out. Paste your Twitch client id, tap Connect, then approve the code on twitch.tv/activate."
            else "Signed in as ${store.eventSubLogin}. Twitch chat comes from EventSub and BluberryJam sends through it.",
            color = colors.muted,
            fontSize = 12.sp
        )
        OutlinedTextField(
            value = store.twitchClientId,
            onValueChange = { store.twitchClientId = it.trim() },
            label = { Text("Twitch client id") },
            singleLine = true,
            visualTransformation = androidx.compose.ui.text.input.PasswordVisualTransformation(),
            modifier = Modifier.fillMaxWidth().padding(top = 8.dp)
        )
        if (store.eventSubCode.isNotBlank()) {
            Text("Code: ${store.eventSubCode}", color = colors.text, fontSize = 22.sp, modifier = Modifier.padding(top = 8.dp))
            Button(onClick = { store.openEventSubPage() }, shape = RoundedCornerShape(8.dp), modifier = Modifier.padding(top = 8.dp)) { Text("Open twitch.tv/activate") }
        }
        Row(Modifier.padding(top = 8.dp)) {
            Button(onClick = { store.connectEventSub() }, shape = RoundedCornerShape(8.dp)) { Text("Connect") }
            if (store.eventSubLogin.isNotBlank()) {
                Spacer(Modifier.width(8.dp))
                Button(onClick = { store.signOutEventSub() }, shape = RoundedCornerShape(8.dp)) { Text("Sign out") }
            }
        }
        SectionTitle("IRC", colors)
        Text(
            if (store.ircLogin.isBlank()) "Paste the sign-in once. It stays on this phone. Names sits beside the IRC chat." else "Signed in as ${store.ircLogin}. Names sits beside the IRC chat.",
            color = colors.muted,
            fontSize = 12.sp
        )
        OutlinedTextField(
            value = ircToken,
            onValueChange = { ircToken = it },
            label = { Text("Sign-in") },
            singleLine = true,
            visualTransformation = androidx.compose.ui.text.input.PasswordVisualTransformation(),
            modifier = Modifier.fillMaxWidth().padding(top = 8.dp)
        )
        Button(
            onClick = { store.signInIrc(ircToken); ircToken = "" },
            shape = RoundedCornerShape(8.dp),
            modifier = Modifier.padding(top = 8.dp)
        ) { Text("Sign in") }
        Button(onClick = { store.show("irc") }, shape = RoundedCornerShape(8.dp), modifier = Modifier.padding(top = 8.dp)) { Text("Open IRC") }
        SectionTitle("YouTube videos", colors)
        EntryRow(youtube, { youtube = it }, "Video id or link", colors, { store.addYouTube(youtube); youtube = "" }, { store.openYouTube(youtube) })
        store.youtubeVideos.forEach { name ->
            RoomRow(name, name == store.defaultYouTube, colors, { store.openYouTube(name) }, { store.makeDefaultYouTube(name) }, { store.removeYouTube(name) })
        }
        SectionTitle("Highlights", colors)
        Text("A saved word keeps its color, and the note stays with that color. Click a default color note to hear it. Highlight channel paints the open Twitch name in green.", color = colors.muted, fontSize = 12.sp)
        OutlinedTextField(
            value = highlightWord,
            onValueChange = { highlightWord = it },
            label = { Text("Word") },
            singleLine = true,
            modifier = Modifier.fillMaxWidth().padding(top = 8.dp),
            keyboardOptions = KeyboardOptions(imeAction = ImeAction.Done),
            keyboardActions = KeyboardActions(onDone = { store.addHighlight(highlightWord); highlightWord = "" })
        )
        Text("Default color notes", color = colors.text, modifier = Modifier.padding(top = 8.dp))
        Text("Volume ${store.soundVolume}", color = colors.muted, fontSize = 12.sp)
        Slider(
            value = store.soundVolume.toFloat(),
            onValueChange = { store.chooseSoundVolume(it.roundToInt()) },
            valueRange = 0f..100f,
            modifier = Modifier.fillMaxWidth()
        )
        FlowRow(Modifier.padding(top = 4.dp), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            highlightTones.forEach { tone ->
                val note = noteForColor(tone.name)
                Button(
                    onClick = {
                        store.highlightPick = tone.name
                        store.status = "${tone.name} plays $note."
                        playHighlightBells(listOf(note))
                    },
                    sound = false,
                    shape = RoundedCornerShape(8.dp),
                    colors = ButtonDefaults.buttonColors(containerColor = tone.fill, contentColor = tone.ink)
                ) {
                    Column(horizontalAlignment = Alignment.CenterHorizontally) {
                        Text(if (store.highlightPick == tone.name) "● ${tone.name}" else tone.name)
                        Text(note, fontSize = 11.sp)
                    }
                }
            }
        }
        Button(onClick = { store.addHighlight(highlightWord); highlightWord = "" }, shape = RoundedCornerShape(8.dp), modifier = Modifier.padding(top = 8.dp)) { Text("Add") }
        store.highlights.forEach { item ->
            val tone = highlightTone(item.color)
            Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(top = 6.dp)) {
                Column(Modifier.background(tone.fill, RoundedCornerShape(4.dp)).padding(horizontal = 8.dp, vertical = 4.dp).weight(1f)) {
                    Text(item.word, color = tone.ink)
                    Text(noteForColor(item.color), color = tone.ink, fontSize = 11.sp)
                }
                TextButton(onClick = { store.removeHighlight(item.word) }) { Text("Remove", color = colors.text) }
            }
        }
        Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(top = 4.dp)) {
            Checkbox(checked = store.highlightChannel, onCheckedChange = { store.chooseHighlightChannel(it) })
            Text("Highlight channel", color = colors.text)
        }
        Row(verticalAlignment = Alignment.CenterVertically) {
            Checkbox(checked = store.highlightSounds, onCheckedChange = { store.chooseHighlightSounds(it) })
            Text("Highlight sounds", color = colors.text)
        }
        Row(verticalAlignment = Alignment.CenterVertically) {
            Checkbox(checked = store.capsFilter, onCheckedChange = { store.chooseCapsFilter(it) })
            Text("All-caps warning", color = colors.text)
        }
        SectionTitle("Logs", colors)
        Text("These look back at lines that are already saved.", color = colors.muted, fontSize = 12.sp)
        FlowRow(Modifier.padding(top = 8.dp), horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Button(onClick = { store.show("all") }, shape = RoundedCornerShape(8.dp)) { Text("All") }
            Button(onClick = { store.show("twitch") }, shape = RoundedCornerShape(8.dp)) { Text("Twitch log") }
            Button(onClick = { store.show("youtube") }, shape = RoundedCornerShape(8.dp)) { Text("YouTube log") }
            Button(onClick = { store.show("chat-bubbles") }, shape = RoundedCornerShape(8.dp)) { Text("Chat Bubbles") }
            Button(onClick = { store.show("words") }, shape = RoundedCornerShape(8.dp)) { Text("Word Bubbles") }
            Button(onClick = { store.show("highlights") }, shape = RoundedCornerShape(8.dp)) { Text("Highlights") }
            Button(onClick = { store.show("stats") }, shape = RoundedCornerShape(8.dp)) { Text("Statistics") }
            Button(onClick = { store.show("copied") }, shape = RoundedCornerShape(8.dp)) { Text("Scratch pad") }
            store.wordUsers.forEach { name ->
                Button(onClick = { store.show("user:$name") }, shape = RoundedCornerShape(8.dp)) { Text("$name Words") }
            }
            if (store.savedDay.isNotEmpty()) {
                Button(onClick = { store.show("log-viewer") }, shape = RoundedCornerShape(8.dp)) { Text("LogViewer ${store.savedDay}") }
            }
        }
        SectionTitle("Error log", colors)
        Text("Turn this on to open Error Logs from here. The file keeps today's notes. A new day replaces it.", color = colors.muted, fontSize = 12.sp)
        Row(verticalAlignment = Alignment.CenterVertically) {
            Checkbox(checked = store.showErrorLog, onCheckedChange = { store.chooseShowErrorLog(it) })
            Text("Error Logs tab", color = colors.text)
        }
        Button(onClick = { store.openErrorLogTab() }, shape = RoundedCornerShape(8.dp), modifier = Modifier.padding(top = 8.dp)) { Text("Open error log") }
        SectionTitle("Daily logs", colors)
        Row(verticalAlignment = Alignment.CenterVertically) {
            Checkbox(checked = store.saveDailyLogs, onCheckedChange = { store.setSaveLogs(it) })
            Text("Save daily logs", color = colors.text)
        }
        Row(verticalAlignment = Alignment.CenterVertically) {
            Checkbox(checked = store.keepScreenOn, onCheckedChange = { store.setKeepScreen(it) })
            Text("Keep screen on", color = colors.text)
        }
        Row(verticalAlignment = Alignment.CenterVertically) {
            Checkbox(checked = store.buttonSounds, onCheckedChange = { store.chooseButtonSounds(it) })
            Text("Button sounds", color = colors.text)
        }
        store.days().forEach { day ->
            Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(vertical = 2.dp)) {
                Text(day, color = if (day == store.setupDay) colors.text else colors.muted, modifier = Modifier.weight(1f).clickable { store.setupDay = day })
            }
        }
        Row {
            Button(onClick = { store.openLog(store.setupDay) }, shape = RoundedCornerShape(8.dp)) { Text("Open") }
            Spacer(Modifier.width(8.dp))
            Button(onClick = { store.openFolder() }, shape = RoundedCornerShape(8.dp)) { Text("Open folder") }
        }
        SectionTitle("Tab buttons", colors)
        Text(tabStepNames[store.tabStep], color = colors.muted)
        Row {
            Button(onClick = { store.chooseTabStep(store.tabStep - 1) }, shape = RoundedCornerShape(8.dp)) { Text("Smaller") }
            Spacer(Modifier.width(8.dp))
            Button(onClick = { store.chooseTabStep(2) }, shape = RoundedCornerShape(8.dp)) { Text("Normal") }
            Spacer(Modifier.width(8.dp))
            Button(onClick = { store.chooseTabStep(store.tabStep + 1) }, shape = RoundedCornerShape(8.dp)) { Text("Larger") }
        }
        MessageSizeSection(store, colors)
        SectionTitle("Background", colors)
        FlowThemes(store, colors)
        Spacer(Modifier.height(24.dp))
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun FlowThemes(store: DuoStore, colors: Palette) {
    FlowRow {
        themeNames.forEach { name ->
            Button(
                onClick = { store.setTheme(name) },
                shape = RoundedCornerShape(8.dp),
                modifier = Modifier.padding(end = 6.dp, bottom = 6.dp),
                colors = ButtonDefaults.buttonColors(
                    containerColor = if (store.themeName.equals(name, true)) colors.border else colors.bar,
                    contentColor = colors.text
                )
            ) { Text(name) }
        }
    }
}

@Composable
private fun SectionTitle(text: String, colors: Palette) {
    Text(text, color = colors.text, fontWeight = FontWeight.SemiBold, modifier = Modifier.padding(top = 14.dp, bottom = 6.dp))
}

@Composable
private fun EntryRow(value: String, onChange: (String) -> Unit, hint: String, colors: Palette, add: () -> Unit, open: () -> Unit) {
    Row(verticalAlignment = Alignment.CenterVertically) {
        OutlinedTextField(
            value = value,
            onValueChange = onChange,
            modifier = Modifier.weight(1f),
            singleLine = true,
            placeholder = { Text(hint, color = colors.muted) },
            textStyle = androidx.compose.ui.text.TextStyle(color = colors.text),
            keyboardOptions = KeyboardOptions(imeAction = ImeAction.Done),
            keyboardActions = KeyboardActions(onDone = { add() })
        )
        Spacer(Modifier.width(6.dp))
        Button(onClick = add, shape = RoundedCornerShape(8.dp)) { Text("Add") }
        Spacer(Modifier.width(4.dp))
        Button(onClick = open, shape = RoundedCornerShape(8.dp)) { Text("Open") }
    }
}

@Composable
private fun RoomRow(name: String, isDefault: Boolean, colors: Palette, open: () -> Unit, makeDefault: () -> Unit, remove: () -> Unit) {
    Row(Modifier.fillMaxWidth().padding(vertical = 2.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(if (isDefault) "$name  · default" else name, color = colors.text, modifier = Modifier.weight(1f))
        TextButton(onClick = open) { Text("Open") }
        TextButton(onClick = makeDefault) { Text("Default") }
        TextButton(onClick = remove) { Text("Remove") }
    }
}

@Composable
private fun NameMenu(store: DuoStore, colors: Palette, request: MenuRequest) {
    Dialog(onDismissRequest = { store.menu = null }) {
        Column(Modifier.clip(RoundedCornerShape(12.dp)).background(colors.bar).padding(8.dp).width(220.dp)) {
            MenuItem("Chat", colors) { store.menu = null; store.openChat(request.message.user) }
            MenuItem("Shared/Paired", colors) { store.menu = null; store.openCommonalities(request.message) }
            MenuItem("Word Bubbles", colors) { store.openNicknameWords(request.message.user) }
            MenuItem("Note", colors) { store.openNote(request.message) }
            MenuItem("Copy", colors) { store.menu = null; store.copyMessage(request.message) }
            if (request.fromCopied) {
                MenuItem("Copy text", colors) { store.menu = null; store.copyLine(request.message) }
                MenuItem("Delete", colors) { store.menu = null; store.deleteCopied(request.message) }
            }
        }
    }
}

@Composable
private fun MenuItem(label: String, colors: Palette, click: () -> Unit) {
    val view = LocalView.current
    val sounds = LocalButtonSounds.current
    Text(
        label,
        color = colors.text,
        modifier = Modifier.fillMaxWidth().clickable {
            if (sounds) view.playClick()
            click()
        }.padding(horizontal = 8.dp, vertical = 10.dp)
    )
}

@Composable
private fun CapsWarning(store: DuoStore, colors: Palette) {
    val text = store.capsAsk ?: return
    Column(Modifier.fillMaxWidth().background(colors.bar).padding(horizontal = 12.dp, vertical = 8.dp)) {
        Text("All Caps Warning", color = colors.text, fontWeight = FontWeight.SemiBold)
        Text(text, color = colors.muted, fontSize = 13.sp, maxLines = 4, modifier = Modifier.padding(vertical = 4.dp))
        Row {
            Button(onClick = { store.capsSend() }, shape = RoundedCornerShape(8.dp)) { Text("Send") }
            Spacer(Modifier.width(6.dp))
            Button(onClick = { store.capsLower() }, shape = RoundedCornerShape(8.dp)) { Text("Lowercase") }
            Spacer(Modifier.width(6.dp))
            Button(onClick = { store.capsEdit() }, shape = RoundedCornerShape(8.dp)) { Text("Edit") }
        }
    }
}

private fun nickMatches(store: DuoStore): List<String> {
    val text = store.draft
    val caret = store.draftCaret.coerceIn(0, text.length)
    if (caret == 0 || text.isEmpty()) return emptyList()
    val at = text.lastIndexOf('@', caret - 1)
    if (at < 0 || (at > 0 && !text[at - 1].isWhitespace())) return emptyList()
    val partial = text.substring(at + 1, caret)
    if (partial.any { it.isWhitespace() }) return emptyList()
    return store.nickChoices().filter { partial.isEmpty() || it.startsWith(partial, true) }
        .distinctBy { it.lowercase() }
        .sortedWith(String.CASE_INSENSITIVE_ORDER)
}

private val atNick = Regex("@([A-Za-z0-9_]{2,25})")

@Composable
private fun MentionText(
    store: DuoStore,
    text: String,
    query: String,
    rules: List<Pair<String, String>>,
    color: androidx.compose.ui.graphics.Color,
    textSize: Int
) {
    val hits = atNick.findAll(text).toList()
    if (hits.isEmpty()) {
        Text(mark(text, query, rules), color = color, fontSize = textSize.sp, modifier = Modifier.padding(end = 2.dp))
        return
    }
    var cursor = 0
    hits.forEach { hit ->
        if (hit.range.first > cursor) {
            Text(mark(text.substring(cursor, hit.range.first), query, rules), color = color, fontSize = textSize.sp)
        }
        val nick = hit.groupValues[1]
        Text(
            hit.value,
            color = androidx.compose.ui.graphics.Color(0xFF7EB6FF),
            fontSize = textSize.sp,
            modifier = Modifier.clickable { store.mentionNick(nick) }
        )
        cursor = hit.range.last + 1
    }
    if (cursor < text.length) {
        Text(mark(text.substring(cursor), query, rules), color = color, fontSize = textSize.sp, modifier = Modifier.padding(end = 2.dp))
    }
}

@Composable
private fun NoteCard(store: DuoStore, colors: Palette) {
    val record = store.noteRecord()
    var text by remember(store.noteNick, store.notePlatform) { mutableStateOf(record.text) }
    var friend by remember(store.noteNick, store.notePlatform) { mutableStateOf(record.friend) }
    var nice by remember(store.noteNick, store.notePlatform) { mutableStateOf(record.nice) }
    var naughty by remember(store.noteNick, store.notePlatform) { mutableStateOf(record.naughty) }
    var also by remember(store.noteNick, store.notePlatform) {
        mutableStateOf(record.alsoKnown.joinToString(" ") { "@$it" })
    }
    val summary = listOfNotNull(
        record.subYears.ifBlank { null },
        if (record.friend) "Friend" else null,
        if (record.nice) "Nice" else null,
        if (record.naughty) "Naughty" else null,
        record.lastSeen.ifBlank { null }
    ).joinToString(" · ")
    Dialog(onDismissRequest = { store.closeNote() }) {
        Column(Modifier.clip(RoundedCornerShape(12.dp)).background(colors.bar).padding(12.dp).fillMaxWidth()) {
            Text(store.noteNick, color = colors.text, fontWeight = FontWeight.SemiBold, fontSize = 18.sp)
            if (summary.isNotEmpty()) Text(summary, color = colors.muted, fontSize = 12.sp)
            OutlinedTextField(
                value = text,
                onValueChange = { text = it },
                label = { Text("Note") },
                modifier = Modifier.fillMaxWidth().padding(top = 8.dp)
            )
            Row(verticalAlignment = Alignment.CenterVertically) {
                Checkbox(checked = friend, onCheckedChange = { friend = it })
                Text("Friend", color = colors.text)
                Checkbox(checked = nice, onCheckedChange = { nice = it })
                Text("Nice", color = colors.text)
                Checkbox(checked = naughty, onCheckedChange = { naughty = it })
                Text("Naughty", color = colors.text)
            }
            OutlinedTextField(
                value = also,
                onValueChange = { also = it },
                label = { Text("Known as") },
                placeholder = { Text("@nick @nick", color = colors.muted) },
                singleLine = true,
                modifier = Modifier.fillMaxWidth()
            )
            Row(Modifier.padding(top = 8.dp)) {
                Button(onClick = { store.saveNote(text, friend, nice, naughty, also) }, shape = RoundedCornerShape(8.dp)) { Text("Save") }
                Spacer(Modifier.width(8.dp))
                Button(onClick = { store.closeNote() }, shape = RoundedCornerShape(8.dp)) { Text("Close") }
            }
        }
    }
}

@Composable
private fun StatsPage(store: DuoStore, colors: Palette) {
    var source by remember { mutableStateOf("day") }
    val open = store.savedDay.isNotEmpty()
    val showing = if (source == "log" && open) "log" else "day"
    val rows = if (showing == "log") store.savedLog.toList() else store.messages.toList()
    val picture = buildStats(
        rows,
        store.ownStatNicks(),
        store.statsSpoken,
        if (showing == "log") "Nobody spoke in this log." else "Nobody has spoken today yet."
    )
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).background(colors.window).padding(12.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Button(
                onClick = { source = "day" },
                shape = RoundedCornerShape(8.dp),
                colors = ButtonDefaults.buttonColors(
                    containerColor = if (showing == "day") androidx.compose.ui.graphics.Color(0xFF9146FF) else colors.bar,
                    contentColor = if (showing == "day") androidx.compose.ui.graphics.Color.White else colors.text
                )
            ) { Text("This day") }
            Spacer(Modifier.width(8.dp))
            Button(
                onClick = { if (open) source = "log" },
                enabled = open,
                shape = RoundedCornerShape(8.dp),
                colors = ButtonDefaults.buttonColors(
                    containerColor = if (showing == "log") androidx.compose.ui.graphics.Color(0xFF9146FF) else colors.bar,
                    contentColor = if (showing == "log") androidx.compose.ui.graphics.Color.White else colors.text
                )
            ) { Text(if (open) "Open log ${store.savedDay}" else "Open log") }
        }
        Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(top = 8.dp)) {
            Checkbox(checked = store.statsSpoken, onCheckedChange = { store.chooseStatsSpoken(it) })
            Text("Spoken words", color = colors.text)
        }
        Text("Spoken words leaves emotes out of the counts.", color = colors.muted, fontSize = 12.sp)
        if (picture.empty.isNotEmpty()) {
            Text(picture.empty, color = colors.muted, modifier = Modifier.padding(top = 12.dp))
        } else {
            Text(
                if (picture.chatters == 1) "1 chatter spoke" else "${picture.chatters} chatters spoke",
                color = colors.text,
                modifier = Modifier.padding(top = 8.dp)
            )
            Text("${picture.hellos} said hello", color = colors.text)
            Text("${picture.goodbyes} said goodbye", color = colors.text)
            if (picture.ownNick.isNotEmpty()) Text("You · ${picture.ownWords} words", color = colors.text)
            if (picture.slices.isNotEmpty()) {
                Canvas(Modifier.padding(top = 12.dp).size(220.dp).align(Alignment.CenterHorizontally)) {
                    var angle = -90f
                    val total = picture.slices.sumOf { it.words }.coerceAtLeast(1).toFloat()
                    picture.slices.forEach { slice ->
                        val sweep = 360f * slice.words / total
                        drawArc(
                            color = androidx.compose.ui.graphics.Color(slice.color),
                            startAngle = angle,
                            sweepAngle = sweep,
                            useCenter = true,
                            topLeft = Offset(size.width * 0.06f, size.height * 0.06f),
                            size = androidx.compose.ui.geometry.Size(size.width * 0.88f, size.height * 0.88f)
                        )
                        angle += sweep
                    }
                }
                picture.slices.forEach { slice ->
                    Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(top = 4.dp)) {
                        Box(Modifier.size(12.dp).background(androidx.compose.ui.graphics.Color(slice.color), RoundedCornerShape(2.dp)))
                        Text("  ${slice.nick}  ${slice.words}", color = colors.text)
                    }
                }
            }
        }
    }
}
