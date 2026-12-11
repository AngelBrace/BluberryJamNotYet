package com.angelbrace.bluberryjam

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Handler
import android.os.Looper
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.webkit.WebView
import androidx.media3.common.MediaItem
import androidx.media3.common.PlaybackException
import androidx.media3.common.Player
import androidx.media3.datasource.DefaultHttpDataSource
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.exoplayer.source.DefaultMediaSourceFactory
import androidx.media3.ui.PlayerView
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.geometry.Offset
import androidx.core.content.FileProvider
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.time.LocalDate
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter
import java.util.concurrent.atomic.AtomicLong

data class MenuRequest(val message: ChatMessage, val fromCopied: Boolean)

data class UserPanel(val title: String, val lines: List<ChatMessage>, val sourceId: Long? = null)

private class RunningTimer(
    val name: String,
    val durationMs: Long,
    val start: Long,
    val home: String,
    var fired: Boolean = false,
    var placed: Boolean = false
)

data class WordNote(
    val id: Int,
    val message: ChatMessage,
    val key: String,
    val small: Boolean,
    val children: List<WordNote> = emptyList()
)

// Once a direct reader is live, the page only supplies the history it shows on open.
private const val PAGE_HISTORY_MS = 15_000L

class DuoStore(private val context: Context) {
    val messages = mutableStateListOf<ChatMessage>()
    val copied = mutableStateListOf<ChatMessage>()
    val savedLog = mutableStateListOf<ChatMessage>()
    val twitchChannels = mutableStateListOf<String>()
    val youtubeVideos = mutableStateListOf<String>()
    val wordUsers = mutableStateListOf<String>()

    var screen by mutableStateOf("twitch-chat")
    var uiOpen by mutableStateOf(false)
    var chatVideo by mutableStateOf(true)
    var duoWebChat by mutableStateOf(true)
    var fullStream by mutableStateOf(false)
    var draft by mutableStateOf("")
    var draftCaret by mutableStateOf(0)
    var ircLogin by mutableStateOf("")
    var showNickList by mutableStateOf(true)
    var nickLines by mutableStateOf<List<NickLine>>(emptyList())
    var screenBeforeSetup by mutableStateOf("twitch-chat")
    var status by mutableStateOf("BluberryJam 1.0")
    var pictureNote by mutableStateOf("")
    var errorText by mutableStateOf("No errors have been written yet.")
    var themeName by mutableStateOf("Dark")
    var saveDailyLogs by mutableStateOf(true)
    var keepScreenOn by mutableStateOf(true)
    var buttonSounds by mutableStateOf(true)
    var showErrorLog by mutableStateOf(false)
    var highlightChannel by mutableStateOf(true)
    var highlightSounds by mutableStateOf(true)
    var highlightPick by mutableStateOf("Orange")
    val highlights = mutableStateListOf<HighlightWord>()
    var tabStep by mutableStateOf(2)
    var messageFont by mutableStateOf(14)
    var messageHeight by mutableStateOf(6)
    var wordLimit by mutableStateOf(40)
    var bubbleScope by mutableStateOf("all")
    var bubbleLimit by mutableStateOf(1000)
    var bubbleFollow by mutableStateOf(true)
    var bubbleStart by mutableStateOf(0)
    var wordPicture by mutableStateOf<WordCloudResult?>(null)
    private var wordPictureToken = 0
    private var logWordToken = 0
    var bubbleScale by mutableStateOf(1f)
    var bubblePan by mutableStateOf(Offset.Zero)
    var selectedBubble by mutableStateOf<ChatMessage?>(null)
    var hideCommon by mutableStateOf(true)
    var wordScope by mutableStateOf("all")
    var wordUser by mutableStateOf("")
    var savedDay by mutableStateOf("")
    var logView by mutableStateOf("lines")
    var logBubbleScope by mutableStateOf("all")
    var logBubbleFollow by mutableStateOf(true)
    var logBubbleStart by mutableStateOf(0)
    var logBubbleScale by mutableStateOf(1f)
    var logBubblePan by mutableStateOf(Offset.Zero)
    var logSelectedBubble by mutableStateOf<ChatMessage?>(null)
    var logWordScope by mutableStateOf("all")
    var logWordLimit by mutableStateOf(40)
    var logHideCommon by mutableStateOf(true)
    var logCloudScale by mutableStateOf(1f)
    var logCloudPan by mutableStateOf(Offset.Zero)
    var logWordPicture by mutableStateOf<WordCloudResult?>(null)
    var logSelectedKey by mutableStateOf<String?>(null)
    var setupDay by mutableStateOf(LocalDate.now().toString())
    var query by mutableStateOf("")
    var userQuery by mutableStateOf("")
    var menu by mutableStateOf<MenuRequest?>(null)
    var userPanel by mutableStateOf<UserPanel?>(null)
    var notes by mutableStateOf<WordNote?>(null)
    var selectedKey by mutableStateOf<String?>(null)
    var branchLines by mutableStateOf<List<ChatMessage>>(emptyList())
    var highlighted by mutableStateOf<Set<String>>(emptySet())
    var cloudScale by mutableStateOf(1f)
    var cloudPan by mutableStateOf(Offset.Zero)
    var blockSwipe by mutableStateOf(false)
    var swipeX by mutableStateOf(0f)
    var swipeWidth by mutableStateOf(1f)
    var swipeTracking by mutableStateOf(false)
    var swipeOrigin by mutableStateOf("")
    var lastTwitch by mutableStateOf("")
    var lastYouTube by mutableStateOf("")
    var defaultTwitch by mutableStateOf("")
    var defaultYouTube by mutableStateOf("")

    private var windowWidth = 0.0
    private var windowHeight = 0.0
    private var displayAngle = 0
    private var displayWidth = 0
    private var displayHeight = 0
    private val ids = AtomicLong(1)
    private var noteIds = 1
    private var twitchView: WebView? = null
    private var youtubeView: WebView? = null
    private var twitchUrl: String? = null
    private var youtubeUrl: String? = null
    private val attachedViews = HashSet<WebView>()
    private var twitchTicket = 0
    private var youtubeTicket = 0
    private val main = Handler(Looper.getMainLooper())
    private val fileLock = Any()
    val stopWords: Set<String> = loadStopWords()
    private val lastWebNotes = HashMap<String, String>()
    private val paintedWeb = HashMap<String, String>()
    private val seenErrors = HashSet<String>()
    private val loggedKeys = HashSet<String>()
    private val pendingRaw = ArrayDeque<String>()
    private val rawGate = Any()
    private var rawPosted = false
    private var errorDay = ""
    private var twitchPageOpened = 0L
    private var youtubePageOpened = 0L
    private var eventSubLive = false
    private var youtubeLiveOn = false
    private val youtubeLive = YouTubeLive()
    private var eventSub: EventSubClient? = null
    private var eventSubAuth: EventSubAuth? = null
    private var eventSubTicket = 0
    private var signInTicket = 0
    private var eventSubUri = ""
    private var eventSubChannel = ""
    private val chatterNotes = ChatterNotes(File(root(), "notes.json"))
    private val heldIgnored = mutableListOf<ChatMessage>()
    private var capsPass = ""
    private var nickCycle = -1
    private var nickStem = ""
    private var nickAt = -1
    private val timers = mutableListOf<RunningTimer>()
    private val timerDue = mutableListOf<RunningTimer>()
    var eventSubLogin by mutableStateOf("")
    var twitchClientId by mutableStateOf("")
    var eventSubCode by mutableStateOf("")
    var soundVolume by mutableStateOf(100)
    var capsFilter by mutableStateOf(false)
    var statsSpoken by mutableStateOf(false)
    var highlightFeed by mutableStateOf("words")
    var capsAsk by mutableStateOf<String?>(null)
    var noteNick by mutableStateOf("")
    var notePlatform by mutableStateOf("")
    val ircIgnored = mutableStateListOf<String>()

    init {
        val previous = Thread.getDefaultUncaughtExceptionHandler()
        Thread.setDefaultUncaughtExceptionHandler { thread, error ->
            logLine("UNCAUGHT on ${thread.name}: ${error.stackTraceToString()}")
            previous?.uncaughtException(thread, error)
        }
        logLine("BluberryJam opened.")
    }

    fun attach(twitch: WebView, youtube: WebView) {
        twitchView = twitch
        youtubeView = youtube
    }

    fun viewAttached(view: WebView) {
        if (!attachedViews.add(view)) return
        val url = when (view) {
            twitchView -> twitchUrl
            youtubeView -> youtubeUrl
            else -> null
        }
        if (!url.isNullOrBlank()) view.loadUrl(url)
    }

    fun pageEvent(view: WebView, phase: String, detail: String?) {
        val which = if (view === twitchView) "Twitch" else "YouTube"
        when (phase) {
            "done" -> {
                if (view === twitchView) twitchPageOpened = System.currentTimeMillis() else youtubePageOpened = System.currentTimeMillis()
                if (status.startsWith("Opening")) status = "Watching $which chat…"
                logLine("$which page opened. ${view.width}x${view.height} attached=${view.isAttachedToWindow} ${detail.orEmpty()}")
            }
            "error" -> {
                status = "$which page failed to load."
                logLine("$which navigation failed. ${detail.orEmpty()}")
            }
            "http" -> {
                status = "$which page failed to load."
                logLine("$which returned ${detail.orEmpty()}")
            }
            "scraper" -> logLine("Scraper injected into $which.")
            "scraper-failed" -> {
                status = "Scraper failed."
                logLine("Scraper failed for $which. ${detail.orEmpty()}")
            }
        }
    }

    fun load() {
        loadFavorites()
        chatterNotes.load()
        messages.clear()
        loggedKeys.clear()
        heldIgnored.clear()
        readLog(today()).forEach { msg ->
            loggedKeys.add(messageKey(msg))
            if (hideIgnoredIrc(msg)) heldIgnored.add(msg) else messages.add(msg)
        }
        copied.clear()
        copied.addAll(readCopied())
        if (days().isNotEmpty()) setupDay = days().first()
        IrcHub.onStatus = { text -> status = text }
        IrcHub.onSignedIn = { who -> ircLogin = who }
        IrcHub.onLines = { lines -> acceptIrcLines(lines) }
        IrcHub.onNicks = { lines -> publishNicks(lines) }
        ircLogin = IrcHub.savedLogin(context)
        eventSubLogin = EventSubAuth.load(eventSubFile())?.login.orEmpty()
        if (!duoWebChat) {
            screen = "twitch-page"
            screenBeforeSetup = "twitch-page"
        }
        status = when {
            defaultTwitch.isBlank() && lastTwitch.isBlank() -> "Add your Twitch channel in Setup."
            messages.isEmpty() -> "No lines yet."
            else -> "${messages.size} messages"
        }
    }

    fun chatScreen() = if (duoWebChat) "twitch-chat" else "twitch-page"

    fun watchScreen() = if (fullStream) "stream-full" else "stream"

    fun chooseFullStream(full: Boolean) {
        fullStream = full
        when (screen) {
            "stream", "stream-full" -> screen = watchScreen()
        }
        if (screenBeforeSetup == "stream" || screenBeforeSetup == "stream-full") screenBeforeSetup = watchScreen()
        saveFavorites()
        status = if (full) "Stream opens fullscreen. Swipe left to come back to Chat." else "Swipe right from Chat for the full picture. Swipe left to come back."
    }

    fun chooseWebChat(duo: Boolean) {
        duoWebChat = duo
        val next = chatScreen()
        if (screen == "twitch-chat" || screen == "twitch-page") screen = next
        if (screenBeforeSetup == "twitch-chat" || screenBeforeSetup == "twitch-page") screenBeforeSetup = next
        saveFavorites()
        status = if (duo) "Chat is BluberryJam." else "Chat is the Twitch page."
    }

    fun openSavedRooms() {
        val twitch = defaultTwitch.ifBlank { lastTwitch }
        val youtube = defaultYouTube.ifBlank { lastYouTube }
        if (twitch.isNotBlank()) {
            lastTwitch = twitch
            loadTwitch(twitch, show = false)
            if (ircLogin.isNotBlank()) IrcHub.connectSaved(context, twitch)
        }
        if (youtube.isNotBlank()) loadYouTube(youtube, show = false)
    }

    fun signInIrc(token: String) {
        IrcHub.signIn(context, token, defaultTwitch.ifBlank { lastTwitch })
    }

    private fun eventSubFile() = File(root(), "eventsub-auth.json")

    private fun fromWorker(block: () -> Unit) = main.post(block)

    private fun startYouTubeLive(target: String) {
        youtubeLiveOn = false
        youtubeLive.start(
            target,
            line = { post(it.toString()) },
            status = { text -> fromWorker { status = text; logLine(text) } },
            listening = { on -> fromWorker { youtubeLiveOn = on } }
        )
    }

    fun connectEventSub() {
        val clientId = twitchClientId.trim()
        if (clientId.isEmpty()) {
            status = "Paste your Twitch client id first."
            return
        }
        saveFavorites()
        val ticket = ++signInTicket
        eventSubCode = ""
        status = "Asking Twitch for a code…"
        Thread {
            try {
                val auth = EventSubAuth.signIn(clientId, { code, uri ->
                    fromWorker {
                        eventSubCode = code
                        eventSubUri = uri
                        status = "Enter $code at twitch.tv/activate."
                    }
                }, { ticket == signInTicket })
                EventSubAuth.save(eventSubFile(), auth)
                fromWorker {
                    if (ticket != signInTicket) return@fromWorker
                    eventSubCode = ""
                    eventSubLogin = auth.login
                    status = "EventSub signed in as ${auth.login}."
                    startEventSub(defaultTwitch.ifBlank { lastTwitch })
                }
            } catch (ex: Exception) {
                if (ex !is EventSubLoginException) logError(ex)
                fromWorker {
                    if (ticket != signInTicket) return@fromWorker
                    eventSubCode = ""
                    status = ex.message ?: "Twitch did not return a token. Tap Connect to try again."
                }
            }
        }.start()
    }

    fun openEventSubPage() {
        val uri = eventSubUri.ifBlank { "https://www.twitch.tv/activate" }
        runCatching {
            context.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(uri)).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
        }.onFailure { status = "Open twitch.tv/activate in your browser." }
    }

    fun signOutEventSub() {
        signInTicket++
        stopEventSub()
        eventSubFile().delete()
        eventSubLogin = ""
        eventSubCode = ""
        status = "EventSub signed out. Twitch chat comes from the page."
    }

    private fun startEventSub(channel: String) {
        stopEventSub()
        eventSubChannel = channel
        if (channel.isBlank()) return
        val saved = EventSubAuth.load(eventSubFile()) ?: return
        eventSubLogin = saved.login
        val ticket = eventSubTicket
        Thread {
            try {
                val ready = renewEventSub(saved)
                fromWorker {
                    if (ticket != eventSubTicket) return@fromWorker
                    eventSubAuth = ready
                    eventSub = EventSubClient(
                        ready,
                        channel,
                        line = { post(it.toString()) },
                        status = { text -> fromWorker { status = text; logLine(text) } },
                        listening = { on -> fromWorker { eventSubLive = on } },
                        failed = { ex -> logError(ex) },
                        renew = { old -> renewEventSub(old).also { fresh -> fromWorker { if (eventSubAuth != null) eventSubAuth = fresh } } }
                    ).also { it.start() }
                }
            } catch (ex: Exception) {
                if (ex !is EventSubLoginException) logError(ex)
                fromWorker { status = ex.message ?: "EventSub could not start." }
            }
        }.start()
    }

    // Runs on a worker thread. Twitch tokens last a few hours, so reconnects refresh first.
    private fun renewEventSub(auth: EventSubAuth): EventSubAuth {
        if (auth.expiresAt >= System.currentTimeMillis() + 60_000L) return auth
        val fresh = EventSubAuth.refresh(auth)
        EventSubAuth.save(eventSubFile(), fresh)
        return fresh
    }

    private fun stopEventSub() {
        eventSubTicket++
        eventSub?.stop()
        eventSub = null
        eventSubAuth = null
        eventSubLive = false
    }

    fun stopReaders() {
        stopEventSub()
        eventSubChannel = ""
        youtubeLive.stop()
        youtubeLiveOn = false
    }

    private fun sendThroughEventSub(text: String): Boolean {
        val auth = eventSubAuth ?: return false
        val room = eventSub?.broadcasterId.orEmpty()
        if (!eventSubLive || room.isEmpty() || !auth.canSend()) return false
        draft = ""
        status = "Sending…"
        Thread {
            val problem = runCatching { EventSubAuth.sendChat(auth, room, text) }.getOrElse { it.message ?: "Twitch did not send that line." }
            fromWorker {
                if (problem == null) {
                    status = "Sent."
                } else {
                    if (draft.isEmpty()) draft = text
                    status = problem
                    logLine("Helix send: $problem")
                }
            }
        }.start()
        return true
    }

    fun sendChat() {
        val text = draft.trim()
        if (text.isEmpty()) return
        if (tryLocalCommand(text)) return
        if (capsFilter && text != capsPass && allCapsLine(text)) {
            capsAsk = text
            return
        }
        capsPass = ""
        capsAsk = null
        dispatchChat(text)
    }

    fun capsSend() {
        val text = capsAsk ?: return
        capsPass = text
        capsAsk = null
        dispatchChat(text)
    }

    fun capsLower() {
        val text = capsAsk ?: return
        capsAsk = null
        capsPass = ""
        draft = text.lowercase()
        dispatchChat(draft.trim())
    }

    fun capsEdit() {
        capsPass = draft
        capsAsk = null
    }

    fun noteDraftEdited(text: String) {
        if (capsPass.isNotEmpty() && capsPass != text) capsPass = ""
        if (capsAsk != null && capsAsk != text.trim()) capsAsk = null
        nickCycle = -1
        nickStem = ""
    }

    private fun dispatchChat(text: String) {
        if (screen == "irc") {
            if (!IrcHub.ready) {
                status = if (ircLogin.isBlank()) "Sign in to IRC in Setup." else "IRC is still connecting."
                return
            }
            draft = ""
            IrcHub.send(text)
            acceptIrcLines(listOf((ircLogin.ifBlank { IrcHub.login }) to text))
            return
        }
        val youtube = screen == "youtube-chat"
        if (!youtube && sendThroughEventSub(text)) return
        sendThroughPage(if (youtube) youtubeView else twitchView, text, youtube)
    }

    private fun tryLocalCommand(text: String): Boolean {
        if (tryTimer(text)) return true
        if (tryIgnore(text)) return true
        return false
    }

    private fun tryIgnore(text: String): Boolean {
        val trimmed = text.trim()
        if (!trimmed.startsWith("/")) return false
        val cut = trimmed.indexOfFirst { it.isWhitespace() }.let { if (it < 0) trimmed.length else it }
        val cmd = trimmed.substring(0, cut)
        val unignore = cmd.equals("/unignore", true)
        if (!unignore && !cmd.equals("/ignore", true)) return false
        val nick = trimmed.substring(cut).trim().substringBefore(' ').trim().trimStart('@')
        if (nick.isEmpty()) {
            status = (if (unignore) "/unignore" else "/ignore") + " needs a nickname."
            return true
        }
        draft = ""
        if (unignore) unignoreIrc(nick) else ignoreIrc(nick)
        return true
    }

    private fun ignoreIrc(name: String) {
        if (ircIgnored.any { it.equals(name, true) }) {
            status = "$name: IRC lines are hidden."
            return
        }
        ircIgnored.add(name)
        val hidden = messages.filter { hideIgnoredIrc(it) }
        if (hidden.isNotEmpty()) {
            messages.removeAll(hidden)
            heldIgnored.addAll(hidden)
        }
        saveFavorites()
        status = "$name: IRC lines are hidden."
    }

    private fun unignoreIrc(name: String) {
        val removed = ircIgnored.removeAll { it.equals(name, true) }
        val back = heldIgnored.filter { it.user.equals(name, true) || it.user.equals(name.trimStart('@'), true) }
        heldIgnored.removeAll(back)
        if (back.isNotEmpty()) messages.addAll(back)
        saveFavorites()
        status = if (removed) "$name: IRC lines are shown." else "$name was not ignored."
    }

    private fun hideIgnoredIrc(msg: ChatMessage): Boolean {
        if (msg.source != "irc") return false
        return ircIgnored.any { it.equals(msg.user, true) }
    }

    private fun tryTimer(text: String): Boolean {
        val trimmed = text.trim()
        val slash = trimmed.startsWith("/")
        if (slash && !trimmed.substringBefore(' ').equals("/timer", true)) return false
        if (!slash) return false
        val (name, duration, problem) = readTimer(trimmed)
        if (problem != null) {
            status = problem
            return true
        }
        draft = ""
        beginTimer(name, duration ?: return true)
        return true
    }

    private fun readTimer(text: String): Triple<String?, Long?, String?> {
        val parts = text.split(Regex("\\s+")).filter { it.isNotEmpty() }
        if (parts.isEmpty() || !parts[0].equals("/timer", true)) return Triple(null, null, "/timer needs a time, like 30 or 3:00.")
        val rest = parts.drop(1)
        if (rest.isEmpty()) return Triple(null, null, "/timer needs a time, like 30 or 3:00.")
        if (rest.size > 2) return Triple(null, null, "Use one name and a time, like /timer popcorn 30.")
        var durationToken: String? = null
        var nameToken: String? = null
        for (token in rest) {
            if (looksLikeDuration(token)) {
                if (durationToken != null) return Triple(null, null, "/timer needs one time, like 30 or 3:00.")
                durationToken = token
            } else if (nameToken != null) {
                return Triple(null, null, "Use one name and a time, like /timer popcorn 30.")
            } else nameToken = token
        }
        if (durationToken == null) return Triple(null, null, "/timer needs a time, like 30 or 3:00.")
        val seconds = parseDuration(durationToken) ?: return Triple(null, null, "/timer needs a time, like 30 or 3:00.")
        if (seconds <= 0) return Triple(null, null, "/timer needs a time, like 30 or 3:00.")
        if (seconds > 7L * 24 * 60 * 60) return Triple(null, null, "That time is too long.")
        return Triple(nameToken, seconds * 1000, null)
    }

    private fun looksLikeDuration(token: String): Boolean {
        if (token.isEmpty()) return false
        var colons = 0
        for (ch in token) {
            if (ch == ':') {
                colons++
                if (colons > 2) return false
            } else if (!ch.isDigit()) return false
        }
        return true
    }

    private fun parseDuration(token: String): Long? {
        val pieces = token.split(':')
        if (pieces.size !in 1..3 || pieces.any { it.isEmpty() }) return null
        val numbers = pieces.map { it.toIntOrNull() ?: return null }
        if (numbers.any { it < 0 }) return null
        return when (pieces.size) {
            1 -> numbers[0] * 60L
            2 -> if (numbers[1] > 59) null else numbers[0] * 60L + numbers[1]
            else -> if (numbers[1] > 59 || numbers[2] > 59) null else numbers[0] * 3600L + numbers[1] * 60L + numbers[2]
        }
    }

    private fun beginTimer(name: String?, durationMs: Long) {
        val label = name ?: nextTimerName()
        val home = when (screen) {
            "youtube-chat" -> "youtube-chat"
            "irc" -> "irc"
            else -> "twitch-chat"
        }
        val existing = timers.firstOrNull { it.name.equals(label, true) && !it.fired }
        val timer = if (existing != null) {
            timers.remove(existing)
            RunningTimer(existing.name, durationMs, System.currentTimeMillis(), home)
        } else {
            RunningTimer(label, durationMs, System.currentTimeMillis(), home)
        }
        timers.add(timer)
        highlightFeed = "timers"
        ensureTimerTick()
        val length = timerLength(durationMs)
        status = if (existing != null) "${timer.name} restarted. $length on Highlights." else "${timer.name} started. $length on Highlights."
    }

    private fun nextTimerName(): String {
        if (timers.none { it.name.equals("Timer", true) }) return "Timer"
        var n = 2
        while (timers.any { it.name.equals("Timer$n", true) }) n++
        return "Timer$n"
    }

    private fun timerLength(ms: Long): String {
        val total = ms / 1000
        val h = total / 3600
        val m = (total % 3600) / 60
        val s = total % 60
        return if (h > 0) "%d:%02d:%02d".format(h, m, s) else "%d:%02d".format(m, s)
    }

    private fun ensureTimerTick() {
        main.removeCallbacks(timerRunnable)
        main.postDelayed(timerRunnable, 1000)
    }

    private val timerRunnable = Runnable { tickTimers() }

    private fun tickTimers() {
        if (timers.isEmpty()) return
        val now = System.currentTimeMillis()
        var chime = false
        for (timer in timers) {
            if (!timer.fired && now - timer.start >= timer.durationMs) {
                timer.fired = true
                chime = true
                if (screen == timer.home) placeTimerLine(timer) else timerDue.add(timer)
            }
        }
        if (chime && highlightSounds) playTimerChime()
        timers.removeAll { it.fired && it.placed }
        if (timers.any { !it.fired }) main.postDelayed(timerRunnable, 1000)
    }

    private fun placeTimerLine(timer: RunningTimer) {
        if (timer.placed) return
        timer.placed = true
        val text = "⏰ ${timer.name} went off"
        val platform = if (timer.home == "youtube-chat") "youtube" else "twitch"
        messages.add(ChatMessage(
            id = ids.getAndIncrement(),
            platform = platform,
            user = "System",
            text = text,
            time = YouTubeLive.stamp(java.util.Date()),
            feed = "timers",
            source = if (timer.home == "irc") "irc" else "",
            ephemeral = true,
            parts = listOf(ChatPart(content = text))
        ))
    }

    fun releaseTimers() {
        val due = timerDue.filter { it.home == screen }
        due.forEach { placeTimerLine(it) }
        timerDue.removeAll(due)
    }

    fun completeNick(reverse: Boolean): Boolean {
        val text = draft
        val caret = draftCaret.coerceIn(0, text.length)
        val before = text.substring(0, caret)
        val at = before.lastIndexOf('@')
        val bare = screen == "irc" && (at < 0 || before.lastIndexOf(' ') > at)
        val start: Int
        val partial: String
        if (!bare && at >= 0 && (at == 0 || before[at - 1].isWhitespace()) && before.substring(at + 1).none { it.isWhitespace() }) {
            start = at
            partial = before.substring(at + 1)
        } else if (bare) {
            start = before.lastIndexOf(' ').let { if (it < 0) 0 else it + 1 }
            partial = before.substring(start)
            if (partial.startsWith("/")) return false
        } else return false
        val stem = if (nickCycle >= 0 && nickAt == start && nickStem.isNotEmpty() && partial.startsWith(nickStem, true)) nickStem else partial
        val matches = nickChoices().filter { stem.isEmpty() || it.startsWith(stem, true) }
            .distinctBy { it.lowercase() }
            .sortedWith(String.CASE_INSENSITIVE_ORDER)
        if (matches.isEmpty()) return false
        val same = nickCycle >= 0 && nickAt == start && nickStem.equals(stem, true)
        nickCycle = if (!same) 0 else if (reverse) (nickCycle - 1 + matches.size) % matches.size else (nickCycle + 1) % matches.size
        nickStem = stem
        nickAt = start
        val atSign = !bare || (start < text.length && text[start] == '@')
        val pick = (if (atSign) "@" else "") + matches[nickCycle]
        draft = text.substring(0, start) + pick + text.substring(caret)
        draftCaret = start + pick.length
        return true
    }

    fun nickChoices(): List<String> {
        val names = linkedSetOf<String>()
        nickLines.forEach { line ->
            if (!line.header && line.text.isNotBlank()) names.add(line.text.trim())
        }
        messages.forEach { msg ->
            if (BluberryBoard.isChatter(msg.user)) names.add(msg.user)
        }
        return names.toList()
    }

    fun chooseSoundVolume(value: Int) {
        val next = value.coerceIn(0, 100)
        if (next == soundVolume) return
        soundVolume = next
        highlightVolume = next
        saveFavorites()
    }

    fun chooseCapsFilter(on: Boolean) {
        if (on == capsFilter) return
        capsFilter = on
        saveFavorites()
        status = if (on) "All-caps warning is on." else "All-caps warning is off."
    }

    fun chooseStatsSpoken(on: Boolean) {
        if (on == statsSpoken) return
        statsSpoken = on
        saveFavorites()
    }

    fun openNote(msg: ChatMessage) {
        noteNick = ChatterNotes.clean(msg.user)
        notePlatform = msg.platform.ifBlank { "twitch" }
        menu = null
    }

    fun closeNote() {
        noteNick = ""
    }

    fun noteRecord(): ChatterNoteRecord = chatterNotes.forNick(noteNick, notePlatform)

    fun saveNote(text: String, friend: Boolean, nice: Boolean, naughty: Boolean, alsoRaw: String) {
        chatterNotes.write(noteNick, notePlatform, text, friend, nice, naughty, alsoRaw)
        status = "Saved a note for $noteNick."
        closeNote()
    }

    fun ownStatNicks(): Set<String> {
        val names = linkedSetOf<String>()
        fun add(raw: String) {
            val name = ChatterNotes.clean(raw)
            if (name.isNotEmpty()) names.add(name)
        }
        add(eventSubLogin)
        add(ircLogin)
        names.toList().forEach { who ->
            chatterNotes.listedAlso(who).forEach { add(it) }
            chatterNotes.others(who).forEach { add(it) }
        }
        return names
    }

    private fun allCapsLine(text: String): Boolean {
        var shouts = 0
        var letters = 0
        var upper = 0
        fun closeWord() {
            if (letters >= 2 && upper == letters) shouts++
            letters = 0
            upper = 0
        }
        for (c in text) {
            if (c == '.' || c == '!' || c == '?' || c == '\n' || c == '\r') {
                closeWord()
                if (shouts > 1) return true
                shouts = 0
                continue
            }
            if (!c.isLetter()) {
                closeWord()
                continue
            }
            letters++
            if (c.isUpperCase()) upper++
        }
        closeWord()
        return shouts > 1
    }

    fun mentionNick(name: String) {
        val nick = name.trim().trimStart('@')
        if (nick.isEmpty()) return
        val text = draft
        val gap = if (text.isNotEmpty() && !text.endsWith(' ')) " " else ""
        draft = text + gap + "@" + nick + " "
        draftCaret = draft.length
        nickCycle = -1
        nickStem = ""
    }

    fun insertNick(name: String) {
        val nick = name.trim().trimStart('@')
        if (nick.isEmpty()) return
        val text = draft
        val caret = draftCaret.coerceIn(0, text.length)
        val at = if (caret == 0) -1 else text.lastIndexOf('@', caret - 1)
        if (at >= 0 && (at == 0 || text[at - 1].isWhitespace()) && text.substring(at + 1, caret).none { it.isWhitespace() }) {
            draft = text.substring(0, at) + "@$nick " + text.substring(caret)
            draftCaret = at + nick.length + 2
            nickCycle = -1
            nickStem = ""
        } else {
            mentionNick(nick)
        }
    }

    fun chooseShowNickList(on: Boolean) {
        if (on == showNickList) return
        showNickList = on
        saveFavorites()
        status = if (on) "Names sit beside IRC." else "Names are hidden."
    }

    private fun sendThroughPage(view: WebView?, text: String, youtube: Boolean) {
        if (view == null) {
            status = if (youtube) "Open a YouTube chat first." else "Open a Twitch channel first."
            return
        }
        val script = pageSendScript(text, youtube)
        view.evaluateJavascript(script) { raw ->
            if (raw?.contains("ok") == true) {
                draft = ""
                status = "Sent."
            } else {
                status = if (youtube) "Sign in on the YouTube chat, then send again." else "Sign in on the Twitch page, then send again."
            }
        }
    }

    private fun acceptIrcLines(lines: List<Pair<String, String>>) {
        if (lines.isEmpty()) return
        val time = YouTubeLive.stamp(java.util.Date())
        val fresh = ArrayList<ChatMessage>(lines.size)
        for ((user, text) in lines) {
            val json = JSONObject()
                .put("Platform", "twitch")
                .put("User", user)
                .put("Text", text)
                .put("Time", time)
                .put("Source", "irc")
                .put("Parts", JSONArray().put(JSONObject().put("Type", "text").put("Content", text).put("Src", "").put("Alt", "")))
            fresh.add(messageFrom(json, ids.getAndIncrement()))
        }
        keepMessages(fresh)
    }

    fun post(json: String) {
        synchronized(rawGate) {
            pendingRaw.add(json)
            if (!rawPosted) {
                rawPosted = true
                main.post { drainRaw() }
            }
        }
    }

    private fun drainRaw() {
        val raws = synchronized(rawGate) {
            val copy = pendingRaw.toList()
            pendingRaw.clear()
            rawPosted = false
            copy
        }
        val fresh = ArrayList<ChatMessage>()
        for (raw in raws) {
            try {
                val json = JSONObject(raw)
                if (json.has("Swipe")) {
                    when (json.optString("Swipe")) {
                        "start" -> {
                            swipeOrigin = screen
                            swipeX = 0f
                            swipeTracking = true
                        }
                        "move" -> swipeX = clampSwipe(swipeX + json.optDouble("Dx", 0.0).toFloat())
                        "end" -> commitSwipe()
                    }
                    continue
                }
                val kind = json.optString("Kind")
                if (kind == "web-history") {
                    logLine("${json.optString("Platform")} page history: ${json.optInt("Count")} lines.")
                    continue
                }
                if (kind == "system" && json.optString("User").isBlank()) json.put("User", "System")
                val platform = json.optString("Platform")
                val fromPage = json.optString("Source").isEmpty()
                val now = System.currentTimeMillis()
                if (fromPage && platform == "twitch" && eventSubLive && now - twitchPageOpened > PAGE_HISTORY_MS) continue
                if (fromPage && platform == "youtube" && youtubeLiveOn && now - youtubePageOpened > PAGE_HISTORY_MS) continue
                fresh.add(messageFrom(json, ids.getAndIncrement()))
            } catch (ex: Exception) {
                logError(ex)
            }
        }
        keepMessages(fresh)
    }

    private fun keepMessages(fresh: List<ChatMessage>) {
        if (fresh.isEmpty()) return
        val kept = ArrayList<ChatMessage>(fresh.size)
        for (msg in fresh) {
            if (msg.user.isBlank() || (msg.text.isBlank() && msg.parts.isEmpty())) continue
            if (hideIgnoredIrc(msg)) {
                if (loggedKeys.add(messageKey(msg))) {
                    heldIgnored.add(msg)
                    if (saveDailyLogs) appendLog(msg)
                }
                continue
            }
            if (absorb(msg, kept)) continue
            if (!loggedKeys.add(messageKey(msg))) continue
            kept.add(msg)
            chatterNotes.remember(msg)
            if (!msg.ephemeral && saveDailyLogs) appendLog(msg)
        }
        chatterNotes.flush()
        if (kept.isEmpty()) return
        messages.addAll(kept)
        chimeAll(kept)
        if (screen == "all" || screen == "twitch" || screen == "youtube" || screen == "irc") status = "${messages.size} messages"
    }

    private fun publishNicks(lines: List<NickLine>) {
        if (lines == nickLines) return
        nickLines = lines
    }

    private fun pageSendScript(text: String, youtube: Boolean): String {
        val quoted = JSONObject.quote(text)
        if (!youtube) {
            return "(function(){var text=$quoted;var target=document.querySelector('[data-a-target=\"chat-input\"] [contenteditable=\"true\"]')||document.querySelector('[data-slate-editor=\"true\"]');if(!target)return 'missing';target.focus();document.execCommand('selectAll',false,null);document.execCommand('insertText',false,text);var button=document.querySelector('[data-a-target=\"chat-send-button\"]');if(button){button.click();return 'ok';}return 'missing';})()"
        }
        return "(function(){var text=$quoted;" +
            "function walk(node,seen,roots){if(!node||seen.has(node))return;seen.add(node);roots.push(node);var list=node.querySelectorAll?node.querySelectorAll('*'):[];for(var i=0;i<list.length;i++){if(list[i].shadowRoot)walk(list[i].shadowRoot,seen,roots);}}" +
            "var roots=[];walk(document,new Set(),roots);var box=null;" +
            "for(var r=0;r<roots.length;r++){box=roots[r].querySelector&&roots[r].querySelector('#input[contenteditable], div#input');if(box)break;}" +
            "if(!box)return 'missing';box.focus();var sel=window.getSelection();" +
            "if(sel){var range=document.createRange();range.selectNodeContents(box);sel.removeAllRanges();sel.addRange(range);}" +
            "document.execCommand('insertText',false,text);" +
            "box.dispatchEvent(new InputEvent('input',{bubbles:true,inputType:'insertText',data:text}));" +
            "var button=null;for(var s=0;s<roots.length;s++){button=roots[s].querySelector&&roots[s].querySelector('#send-button button, button#send-button, #send-button');if(button)break;}" +
            "if(!button)return 'missing';var clickable=button.closest?(button.closest('button')||button):button;" +
            "if(clickable.disabled||clickable.getAttribute('aria-disabled')==='true')return 'missing';clickable.click();return 'ok';})()"
    }

    fun screens(): List<String> {
        val list = mutableListOf("stream-full", chatScreen(), "youtube-chat")
        if (!fullStream) list.add("stream")
        return list
    }

    fun show(id: String) {
        when {
            id == "setup" -> {
                if (screen != "setup") screenBeforeSetup = screen
                screen = "setup"
            }
            id.startsWith("user:") -> {
                wordUser = id.removePrefix("user:")
                screen = id
            }
            id == "words" -> {
                wordUser = ""
                screen = "words"
            }
            else -> screen = id
        }
        releaseTimers()
        userPanel = null
        if (id == "error-log") loadErrorText()
        if (id == "twitch-chat" || id == "youtube-chat") logLine("Showing $id.")
    }

    fun clampSwipe(value: Float): Float {
        val pages = screens()
        val origin = pages.indexOf(swipeOrigin.ifEmpty { screen }).coerceAtLeast(0)
        val width = swipeWidth.coerceAtLeast(1f)
        val min = -(pages.lastIndex - origin) * width
        val max = origin * width
        return value.coerceIn(min, max)
    }

    fun commitSwipe() {
        val pages = screens()
        val width = swipeWidth.coerceAtLeast(1f)
        val origin = pages.indexOf(swipeOrigin.ifEmpty { screen }).coerceAtLeast(0)
        val raw = swipeX / width
        var steps = raw.toInt()
        val rem = raw - steps
        if (rem <= -0.22f) steps -= 1
        if (rem >= 0.22f) steps += 1
        show(pages[(origin - steps).coerceIn(0, pages.lastIndex)])
        swipeX = 0f
        swipeTracking = false
        swipeOrigin = ""
    }

    fun beginComposeSwipe(): Boolean {
        if (screens().indexOf(screen) < 0) return false
        swipeOrigin = screen
        swipeTracking = true
        swipeX = 0f
        return true
    }

    fun openTwitch(raw: String) {
        val channel = normalizeChannel(raw)
        if (channel.isEmpty()) {
            status = "Enter a Twitch channel login."
            return
        }
        remember(twitchChannels, channel)
        lastTwitch = channel
        saveFavorites()
        loadTwitch(channel, show = true)
        noteChannel(channel)
    }

    fun openYouTube(raw: String) {
        val video = normalizeVideo(raw)
        if (video.isEmpty()) {
            status = "Enter a YouTube video id or link."
            return
        }
        remember(youtubeVideos, video)
        lastYouTube = video
        saveFavorites()
        loadYouTube(video, show = true)
    }

    fun addTwitch(raw: String) {
        val channel = normalizeChannel(raw)
        if (channel.isEmpty()) {
            status = "Enter a Twitch channel login."
            return
        }
        remember(twitchChannels, channel)
        lastTwitch = channel
        saveFavorites()
        status = "Saved Twitch channel $channel."
    }

    fun addYouTube(raw: String) {
        val video = normalizeVideo(raw)
        if (video.isEmpty()) {
            status = "Enter a YouTube video id or link."
            return
        }
        remember(youtubeVideos, video)
        lastYouTube = video
        saveFavorites()
        status = "Saved YouTube video $video."
    }

    fun removeTwitch(name: String) {
        twitchChannels.removeAll { it.equals(name, ignoreCase = true) }
        if (defaultTwitch.equals(name, ignoreCase = true)) defaultTwitch = twitchChannels.firstOrNull().orEmpty()
        saveFavorites()
        status = "Removed Twitch channel $name."
    }

    fun removeYouTube(name: String) {
        youtubeVideos.removeAll { it.equals(name, ignoreCase = true) }
        if (defaultYouTube.equals(name, ignoreCase = true)) defaultYouTube = youtubeVideos.firstOrNull().orEmpty()
        saveFavorites()
        status = "Removed YouTube video $name."
    }

    fun makeDefaultTwitch(name: String) {
        defaultTwitch = name
        lastTwitch = name
        saveFavorites()
        noteChannel(name)
        status = "$name is the Twitch room that opens with the app."
    }

    fun makeDefaultYouTube(name: String) {
        defaultYouTube = name
        lastYouTube = name
        saveFavorites()
        status = "$name is the YouTube room that opens with the app."
    }

    private fun loadTwitch(channel: String, show: Boolean) {
        status = "Opening $channel…"
        val url = "https://www.twitch.tv/popout/$channel/chat?popout="
        twitchUrl = url
        val ticket = ++twitchTicket
        val waiting = "Opening $channel…"
        val view = twitchView
        if (view != null && view.isAttachedToWindow && attachedViews.contains(view)) view.loadUrl(url)
        if (eventSub == null || !eventSubChannel.equals(channel, ignoreCase = true)) startEventSub(channel)
        main.postDelayed({
            if (ticket == twitchTicket && status == waiting) {
                status = "Twitch is still loading. Open Chat to see the page."
                logLine("Twitch still loading after 20 seconds for $channel.")
            }
        }, 20000)
        if (show) show(chatScreen())
    }

    private fun loadYouTube(video: String, show: Boolean) {
        status = "Opening YouTube chat…"
        val id = Uri.encode(video)
        val url = "https://www.youtube.com/live_chat?is_popout=1&v=$id"
        youtubeUrl = url
        val ticket = ++youtubeTicket
        val waiting = "Opening YouTube chat…"
        val view = youtubeView
        if (view != null && view.isAttachedToWindow && attachedViews.contains(view)) view.loadUrl(url)
        startYouTubeLive(video)
        main.postDelayed({
            if (ticket == youtubeTicket && status == waiting) {
                status = "YouTube is still loading. Open the YouTube Chat tab to see the page."
                logLine("YouTube still loading after 20 seconds.")
            }
        }, 20000)
        if (show) show("youtube-chat")
    }

    fun setTheme(name: String) {
        themeName = name
        saveFavorites()
        status = "$name background."
    }

    fun setSaveLogs(on: Boolean) {
        saveDailyLogs = on
        saveFavorites()
        status = if (on) "Daily logs are on." else "Daily logs are off. Lines stay in this session."
    }

    fun setKeepScreen(on: Boolean) {
        keepScreenOn = on
        saveFavorites()
        status = if (on) "The screen stays on while BluberryJam is open." else "The screen can sleep."
    }

    fun chooseChatVideo(on: Boolean) {
        chatVideo = on
        saveFavorites()
        status = if (on) "The picture is on." else "The picture is hidden. The sound stays on."
    }

    fun keepChatAudio(channel: String) {
        if (picture == null) picture = buildPlayer(context.applicationContext)
        playChannel(channel)
    }

    fun chooseButtonSounds(on: Boolean) {
        buttonSounds = on
        saveFavorites()
        status = if (on) "Button sounds are on." else "Button sounds are off."
    }

    fun chooseShowErrorLog(on: Boolean) {
        showErrorLog = on
        if (!on) {
            if (screen == "error-log") screen = chatScreen()
            if (screenBeforeSetup == "error-log") screenBeforeSetup = chatScreen()
        }
        saveFavorites()
        status = if (on) "Error Logs is in Setup." else "Error Logs is hidden."
    }

    fun openErrorLogTab() {
        showErrorLog = true
        saveFavorites()
        show("error-log")
    }

    fun highlightRules(): List<Pair<String, String>> {
        val rules = highlights.map { it.word to highlightTone(it.color).name }.toMutableList()
        if (highlightChannel) {
            val channel = lastTwitch.ifBlank { defaultTwitch }
            if (channel.isNotBlank() && rules.none { it.first.equals(channel, ignoreCase = true) })
                rules.add(channel to "Green")
        }
        return rules
    }

    fun addHighlight(raw: String) {
        val word = raw.trim()
        if (word.isEmpty()) {
            status = "Enter a word to highlight."
            return
        }
        highlights.removeAll { it.word.equals(word, ignoreCase = true) }
        val color = highlightTone(highlightPick).name
        highlights.add(HighlightWord(word, color, noteForColor(color)))
        saveFavorites()
        status = "$word is $color, ${noteForColor(color)}."
    }

    fun chooseHighlightSounds(on: Boolean) {
        highlightSounds = on
        saveFavorites()
        status = if (on) "Highlight sounds are on." else "Highlight sounds are off."
    }

    private fun soundRules(): List<HighlightSound> {
        val rules = highlights.map { HighlightSound(it.word, noteForColor(it.color)) }.toMutableList()
        if (highlightChannel) {
            val channel = lastTwitch.ifBlank { defaultTwitch }
            if (channel.isNotBlank() && rules.none { it.word.equals(channel, ignoreCase = true) })
                rules.add(HighlightSound(channel, noteForColor("Green")))
        }
        return rules
    }

    private fun chimeAll(lines: List<ChatMessage>) {
        if (!highlightSounds || lines.isEmpty()) return
        val rules = soundRules()
        val notes = mutableListOf<String>()
        for (msg in lines) {
            notes.addAll(notesInText(msg.user, rules))
            val (reply, parts) = visibleParts(msg)
            if (reply.isNotBlank()) notes.addAll(notesInText(reply, rules))
            val body = if (msg.parts.isEmpty()) listOf(ChatPart(content = msg.text)) else parts
            body.forEach { part ->
                if (part.type != "emote" && part.content.isNotBlank()) notes.addAll(notesInText(part.content, rules))
            }
        }
        playHighlightBells(notes)
    }

    fun removeHighlight(word: String) {
        highlights.removeAll { it.word.equals(word, ignoreCase = true) }
        saveFavorites()
        status = "Removed $word."
    }

    fun chooseHighlightChannel(on: Boolean) {
        highlightChannel = on
        saveFavorites()
        status = if (on) "The open Twitch channel is highlighted in green." else "Channel highlight is off."
    }

    fun chooseTabStep(step: Int) {
        tabStep = step.coerceIn(0, tabSteps.lastIndex)
        saveFavorites()
        status = "Tab buttons are ${tabStepNames[tabStep].lowercase()}."
    }

    fun chooseMessageFont(size: Int) {
        if (size !in messageFonts || size == messageFont) return
        messageFont = size
        saveFavorites()
        status = "Message text is $size."
    }

    fun nudgeMessageHeight(step: Int) {
        val index = messageHeights.indexOf(messageHeight).let { if (it < 0) messageHeights.indexOf(6) else it }
        val next = (index + step).coerceIn(0, messageHeights.lastIndex)
        if (messageHeights[next] == messageHeight) return
        messageHeight = messageHeights[next]
        saveFavorites()
        status = "Message height is $messageHeight."
    }

    fun openLog(day: String) {
        savedLog.clear()
        savedLog.addAll(readLog(day))
        savedDay = day
        resetLogClouds()
        show("log-viewer")
        status = "LogViewer $day. ${savedLog.size} saved lines. This is not live chat."
    }

    fun closeLog() {
        savedDay = ""
        savedLog.clear()
        resetLogClouds()
        if (screen == "log-viewer") show(chatScreen())
    }

    fun showLogView(mode: String) {
        logView = mode
        if (mode == "words") prepareLogWords()
    }

    fun prepareLogWords() {
        logWordPicture = null
        val token = ++logWordToken
        val copy = savedLog.toList()
        val scope = logWordScope
        val limit = logWordLimit
        val hide = logHideCommon
        val stops = stopWords
        Thread {
            val result = try {
                buildCloud(copy, scope, stops, limit, "", hide)
            } catch (ex: Exception) {
                logError(ex)
                null
            } ?: return@Thread
            main.post {
                if (token == logWordToken) logWordPicture = result
            }
        }.start()
    }

    private fun resetLogClouds() {
        logWordToken++
        logView = "lines"
        logBubbleScope = "all"
        logBubbleFollow = true
        logBubbleStart = 0
        logBubbleScale = 1f
        logBubblePan = Offset.Zero
        logSelectedBubble = null
        logWordScope = "all"
        logHideCommon = true
        logWordLimit = 40
        logCloudScale = 1f
        logCloudPan = Offset.Zero
        logWordPicture = null
        logSelectedKey = null
    }

    fun noteWebView(which: String, view: WebView, x: Float, layer: Float) {
        val note = "$which slot size=${view.width}x${view.height} attached=${view.isAttachedToWindow} url=${view.url.orEmpty()}"
        if (lastWebNotes[which] == note) return
        lastWebNotes[which] = note
        logLine(note)
    }

    fun paintWebView(which: String, view: WebView) {
        val url = view.url ?: return
        if (view.width <= 0 || view.height <= 0 || view.visibility != View.VISIBLE) return
        val key = "$url@${view.width}x${view.height}"
        if (paintedWeb[which] == key) return
        paintedWeb[which] = key
        val script = """
            (function(){
              window.dispatchEvent(new Event('resize'));
              var sel = ".chat-line__message, [data-a-target='chat-line-message'], yt-live-chat-text-message-renderer";
              var n = document.querySelectorAll(sel).length;
              var frames = [];
              document.querySelectorAll('iframe').forEach(function(frame){
                var count = -1;
                try { count = frame.contentDocument ? frame.contentDocument.querySelectorAll(sel).length : -1; } catch (e) { count = -1; }
                frames.push((frame.src || 'about:blank').slice(0, 90) + '=' + count);
              });
              var text = ((document.body && document.body.innerText) || '').replace(/\s+/g, ' ').trim().slice(0, 120);
              return 'inner=' + window.innerWidth + 'x' + window.innerHeight
                + ' lines=' + n
                + ' frames=' + frames.length + (frames.length ? ' [' + frames.join(' | ') + ']' : '')
                + ' text=' + text;
            })()
        """.trimIndent()
        main.postDelayed({
            if (view.url != url || view.visibility != View.VISIBLE) return@postDelayed
            view.evaluateJavascript(script) { raw ->
                record("$which on screen ${raw?.removeSurrounding("\"")}")
            }
        }, 800)
    }

    fun record(message: String) = logLine(message)

    private fun loadErrorText() {
        val file = File(root(), "error.log")
        errorText = if (!file.exists() || file.length() == 0L) {
            "No errors have been written yet."
        } else {
            val text = file.readText()
            if (text.length > 80000) text.takeLast(80000) else text
        }
    }

    fun openFolder() {
        val day = setupDay.ifBlank { days().firstOrNull() ?: today() }
        val file = textFile(day)
        file.parentFile?.mkdirs()
        if (!file.exists()) {
            status = "No plain log for $day yet."
            return
        }
        val uri = FileProvider.getUriForFile(context, context.packageName + ".files", file)
        val intent = Intent(Intent.ACTION_VIEW)
            .setDataAndType(uri, "text/plain")
            .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
        try {
            context.startActivity(intent)
            status = "Opened ${file.name}."
        } catch (ex: Exception) {
            logError(ex)
            status = "No app opened that text file."
        }
    }

    fun days(): List<String> {
        val folder = logsFolder()
        if (!folder.exists()) return emptyList()
        return folder.listFiles { file -> file.name.startsWith("BluberryJam-") && file.name.endsWith(".log") }
            ?.map { it.name.removePrefix("BluberryJam-").removeSuffix(".log") }
            ?.filter { runCatching { LocalDate.parse(it) }.isSuccess }
            ?.sortedDescending()
            ?: emptyList()
    }

    fun copyMessage(msg: ChatMessage) {
        if (copied.any { it.sameAs(msg) }) {
            status = "That line is already on the scratch pad."
            return
        }
        copied.add(msg.copy(id = ids.getAndIncrement()))
        writeCopied()
        status = "Copied a line from ${msg.user}."
    }

    fun deleteCopied(msg: ChatMessage) {
        copied.removeAll { it.sameAs(msg) }
        writeCopied()
        status = "Removed that line from the scratch pad."
    }

    fun copyAll() {
        val text = copied.joinToString("\n") { plainLine(it) }
        val clipboard = context.getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
        clipboard.setPrimaryClip(ClipData.newPlainText("BluberryJam", text))
        status = "Copied ${copied.size} lines."
    }

    fun copyLine(msg: ChatMessage) {
        val clipboard = context.getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
        clipboard.setPrimaryClip(ClipData.newPlainText("BluberryJam", plainLine(msg)))
        status = "Copied the line."
    }

    fun openChat(user: String) {
        val lines = messages.filter { it.user.equals(user, ignoreCase = true) }
        userPanel = UserPanel(user, lines)
        userQuery = ""
        status = "${lines.size} lines from $user today."
    }

    fun openCommonalities(selected: ChatMessage) {
        val seeds = usefulWords(selected, stopWords)
        if (seeds.isEmpty()) {
            status = "No useful words in that line."
            return
        }
        val scope = when (screen) {
            "twitch", "youtube" -> screen
            else -> "all"
        }
        val used = mutableListOf<String>()
        val lines = messages.filter { msg ->
            if ((scope == "twitch" || scope == "youtube") && !msg.platform.equals(scope, ignoreCase = true)) return@filter false
            val words = usefulWords(msg, stopWords)
            val shared = seeds.filter { seed -> words.any { wordsMatch(seed, it) } }
            if (shared.isEmpty() && !msg.sameAs(selected)) return@filter false
            if (!msg.sameAs(selected)) {
                for (seed in shared) if (used.none { it.equals(seed, ignoreCase = true) }) used.add(seed)
            }
            true
        }
        val words = if (used.isEmpty()) "No other matches" else used.joinToString(" · ")
        userPanel = UserPanel("Shared/Paired · $words", lines, selected.id)
        userQuery = ""
        status = "${lines.size} lines share $words."
    }

    fun openNicknameWords(user: String) {
        if (screen == "twitch" || screen == "youtube") wordScope = screen
        if (wordUsers.none { it.equals(user, ignoreCase = true) }) wordUsers.add(user)
        wordUser = user
        userPanel = null
        menu = null
        show("user:$user")
        status = "$user Words."
    }

    fun closeUserWords(user: String) {
        wordUsers.removeAll { it.equals(user, ignoreCase = true) }
        if (wordUser.equals(user, ignoreCase = true)) {
            wordUser = ""
            show("words")
        }
    }

    fun prepareWordPicture() {
        wordPicture = null
        val token = ++wordPictureToken
        val copy = messages.toList()
        val scope = wordScope
        val limit = wordLimit
        val user = wordUser
        val hide = hideCommon
        val stops = stopWords
        Thread {
            val result = try {
                buildCloud(copy, scope, stops, limit, user, hide)
            } catch (ex: Exception) {
                logError(ex)
                null
            } ?: return@Thread
            main.post {
                if (token == wordPictureToken) wordPicture = result
            }
        }.start()
    }

    fun pin(bubble: WordBubble) {
        if (notes != null) {
            clearNotes()
            return
        }
        val latest = bubble.lines.lastOrNull() ?: return
        notes = WordNote(noteIds++, latest, bubble.key, false)
        branchLines = bubble.lines
        highlighted = emptySet()
        selectedKey = bubble.key
    }

    fun clickNote(note: WordNote, bubbles: List<WordBubble>) {
        val seeds = usefulWords(note.message, stopWords)
        if (seeds.isEmpty()) {
            status = "No useful words in that line."
            return
        }
        val related = bubbles.filter { bubble -> seeds.any { wordsMatch(it, bubble.key) } }
        highlighted = related.map { it.key }.toSet()
        val root = notes ?: return
        val children = related.mapNotNull { bubble ->
            val line = bubble.lines.lastOrNull { shares(it, seeds) } ?: bubble.lines.lastOrNull() ?: return@mapNotNull null
            if (treeContains(root, line) || note.message.sameAs(line)) return@mapNotNull null
            WordNote(noteIds++, line, bubble.key, true)
        }
        notes = addChildren(root, note.id, children)
        branchLines = messages.filter { msg ->
            val inScope = wordScope == "all" || msg.platform.equals(wordScope, ignoreCase = true)
            val person = wordUser.isEmpty() || msg.user.equals(wordUser, ignoreCase = true)
            inScope && person && (msg.sameAs(note.message) || shares(msg, seeds))
        }
        status = "${branchLines.size} lines share words with that note."
    }

    fun closeNote(id: Int) {
        val root = notes ?: return
        if (root.id == id) {
            clearNotes()
            return
        }
        notes = removeNote(root, id)
    }

    fun clearNotes() {
        notes = null
        highlighted = emptySet()
        branchLines = emptyList()
        status = if (wordUser.isEmpty()) "Words" else "$wordUser Words"
    }

    fun selectWord(bubble: WordBubble) {
        selectedKey = bubble.key
        if (notes == null) status = "${bubble.lines.size} lines contain ${bubble.label}."
    }

    private fun shares(msg: ChatMessage, seeds: List<String>): Boolean {
        val words = usefulWords(msg, stopWords)
        return seeds.any { seed -> words.any { wordsMatch(seed, it) } }
    }

    private fun treeContains(note: WordNote?, msg: ChatMessage): Boolean {
        if (note == null) return false
        if (note.message.sameAs(msg)) return true
        return note.children.any { treeContains(it, msg) }
    }

    private fun addChildren(note: WordNote, id: Int, children: List<WordNote>): WordNote {
        if (note.id == id) return note.copy(children = note.children + children)
        return note.copy(children = note.children.map { addChildren(it, id, children) })
    }

    private fun removeNote(note: WordNote, id: Int): WordNote {
        return note.copy(children = note.children.filter { it.id != id }.map { removeNote(it, id) })
    }

    fun flatten(note: WordNote?): List<WordNote> {
        if (note == null) return emptyList()
        return listOf(note) + note.children.flatMap { flatten(it) }
    }

    private fun remember(list: MutableList<String>, name: String) {
        list.removeAll { it.equals(name, ignoreCase = true) }
        list.add(0, name)
    }

    private fun today() = LocalDate.now().toString()

    private fun root(): File {
        val base = context.getExternalFilesDir(null) ?: context.filesDir
        val folder = File(base, "BluberryJam")
        if (!folder.exists()) adoptDuoChatFolder(File(base, "DuoChat"), folder)
        return folder.apply { mkdirs() }
    }

    // Installs that began as DuoChat keep their logs, rooms, and scratch pad under the new name.
    private fun adoptDuoChatFolder(old: File, folder: File) {
        if (!old.isDirectory || !old.renameTo(folder)) return
        File(folder, "Logs").listFiles { file -> file.name.startsWith("DuoChat-") }?.forEach { file ->
            file.renameTo(File(file.parentFile, "BluberryJam-" + file.name.removePrefix("DuoChat-")))
        }
    }

    private fun logsFolder() = File(root(), "Logs").apply { mkdirs() }
    private fun logFile(day: String) = File(logsFolder(), "BluberryJam-$day.log")
    private fun textFile(day: String) = File(logsFolder(), "BluberryJam-$day.txt")
    private fun favoritesFile() = File(root(), "favorites.json")
    private fun copiedFile() = File(root(), "copied.json")

    private fun appendLog(msg: ChatMessage) {
        try {
            synchronized(fileLock) {
                val day = today()
                logFile(day).appendText(messageToJson(msg).toString() + "\n")
                textFile(day).appendText(plainLine(msg) + "\n")
            }
        } catch (ex: Exception) {
            logError(ex)
        }
    }

    private fun readLog(day: String): List<ChatMessage> {
        val file = logFile(day)
        if (!file.exists()) return emptyList()
        return try {
            // Shared read, so a log another writer still has open does not throw.
            java.io.FileInputStream(file).bufferedReader().use { reader ->
                reader.readLines().mapNotNull { line ->
                    if (line.isBlank()) return@mapNotNull null
                    runCatching { messageFrom(JSONObject(line), ids.getAndIncrement()) }.getOrNull()
                }
            }
        } catch (ex: java.io.IOException) {
            val msg = ex.message.orEmpty()
            val locked = msg.contains("used by another", true) || msg.contains("being used", true) ||
                msg.contains("sharing violation", true) || msg.contains("locked", true)
            if (!locked) logError(ex)
            emptyList()
        }
    }

    private fun readCopied(): List<ChatMessage> {
        val file = copiedFile()
        if (!file.exists()) return emptyList()
        return runCatching {
            val array = JSONArray(file.readText())
            buildList {
                for (i in 0 until array.length()) {
                    add(messageFrom(array.getJSONObject(i), ids.getAndIncrement()))
                }
            }
        }.getOrElse {
            logError(it)
            emptyList()
        }
    }

    private fun writeCopied() {
        try {
            val array = JSONArray()
            copied.forEach { array.put(messageToJson(it)) }
            copiedFile().writeText(array.toString(2))
        } catch (ex: Exception) {
            logError(ex)
        }
    }

    private fun loadFavorites() {
        val file = favoritesFile()
        if (!file.exists()) return
        try {
            val json = JSONObject(file.readText())
            twitchChannels.clear()
            json.optJSONArray("Twitch")?.let { array ->
                for (i in 0 until array.length()) twitchChannels.add(array.getString(i))
            }
            youtubeVideos.clear()
            json.optJSONArray("YouTube")?.let { array ->
                for (i in 0 until array.length()) youtubeVideos.add(array.getString(i))
            }
            windowWidth = json.optDouble("WindowWidth", 0.0)
            windowHeight = json.optDouble("WindowHeight", 0.0)
            lastTwitch = json.optString("LastTwitch")
            lastYouTube = json.optString("LastYouTube")
            defaultTwitch = json.optString("DefaultTwitch")
            defaultYouTube = json.optString("DefaultYouTube")
            themeName = json.optString("Theme", "Dark").ifBlank { "Dark" }
            duoWebChat = if (json.has("DuoWebChat")) json.getBoolean("DuoWebChat") else true
            showNickList = if (json.has("ShowNickList")) json.getBoolean("ShowNickList") else true
            chatVideo = if (json.has("ChatVideo")) json.getBoolean("ChatVideo") else true
            fullStream = if (json.has("FullStream")) json.getBoolean("FullStream") else false
            saveDailyLogs = if (json.has("SaveDailyLogs")) json.getBoolean("SaveDailyLogs") else true
            displayAngle = json.optInt("DisplayAngle")
            displayWidth = json.optInt("DisplayWidth")
            displayHeight = json.optInt("DisplayHeight")
            tabStep = if (json.has("TabStep")) json.getInt("TabStep").coerceIn(0, 4) else 2
            messageFont = json.optInt("MessageFont", 14).let { if (it in messageFonts) it else 14 }
            messageHeight = json.optInt("MessageHeight", 6).let { if (it in messageHeights) it else 6 }
            keepScreenOn = if (json.has("KeepScreenOn")) json.getBoolean("KeepScreenOn") else true
            buttonSounds = if (json.has("ButtonSounds")) json.getBoolean("ButtonSounds") else true
            showErrorLog = if (json.has("ShowErrorLog")) json.getBoolean("ShowErrorLog") else false
            highlightChannel = if (json.has("HighlightChannel")) json.getBoolean("HighlightChannel") else true
            highlightSounds = if (json.has("HighlightSounds")) json.getBoolean("HighlightSounds") else true
            soundVolume = json.optInt("SoundVolume", 100).coerceIn(0, 100)
            highlightVolume = soundVolume
            capsFilter = if (json.has("CapsFilter")) json.getBoolean("CapsFilter") else false
            statsSpoken = if (json.has("StatsSpokenWords")) json.getBoolean("StatsSpokenWords") else false
            ircIgnored.clear()
            json.optJSONArray("IrcIgnored")?.let { array ->
                for (i in 0 until array.length()) {
                    val name = array.optString(i).trim().trimStart('@')
                    if (name.isNotEmpty() && ircIgnored.none { it.equals(name, true) }) ircIgnored.add(name)
                }
            }
            twitchClientId = json.optString("TwitchClientId")
            highlights.clear()
            json.optJSONArray("Highlights")?.let { array ->
                for (i in 0 until array.length()) {
                    val item = array.optJSONObject(i) ?: continue
                    val word = item.optString("Word").trim()
                    if (word.isEmpty()) continue
                    highlights.removeAll { it.word.equals(word, ignoreCase = true) }
                    val color = highlightTone(item.optString("Color")).name
                    highlights.add(HighlightWord(word, color, noteForColor(color)))
                }
            }
        } catch (ex: Exception) {
            logError(ex)
        }
    }

    fun saveFavorites() {
        try {
            val json = JSONObject()
            json.put("Twitch", JSONArray(twitchChannels))
            json.put("YouTube", JSONArray(youtubeVideos))
            json.put("WindowWidth", windowWidth)
            json.put("WindowHeight", windowHeight)
            json.put("LastTwitch", lastTwitch)
            json.put("LastYouTube", lastYouTube)
            json.put("DefaultTwitch", defaultTwitch)
            json.put("DefaultYouTube", defaultYouTube)
            json.put("Theme", themeName)
            json.put("DuoWebChat", duoWebChat)
            json.put("ShowNickList", showNickList)
            json.put("ChatVideo", chatVideo)
            json.put("FullStream", fullStream)
            json.put("SaveDailyLogs", saveDailyLogs)
            json.put("DisplayAngle", displayAngle)
            json.put("DisplayWidth", displayWidth)
            json.put("DisplayHeight", displayHeight)
            json.put("TabStep", tabStep)
            json.put("MessageFont", messageFont)
            json.put("MessageHeight", messageHeight)
            json.put("KeepScreenOn", keepScreenOn)
            json.put("ButtonSounds", buttonSounds)
            json.put("ShowErrorLog", showErrorLog)
            json.put("HighlightChannel", highlightChannel)
            json.put("HighlightSounds", highlightSounds)
            json.put("SoundVolume", soundVolume)
            json.put("CapsFilter", capsFilter)
            json.put("StatsSpokenWords", statsSpoken)
            json.put("IrcIgnored", JSONArray(ircIgnored))
            json.put("TwitchClientId", twitchClientId.trim())
            json.put("Highlights", JSONArray().apply {
                highlights.forEach { put(JSONObject().put("Word", it.word).put("Color", it.color).put("Note", it.note)) }
            })
            favoritesFile().writeText(json.toString(2))
        } catch (ex: Exception) {
            logError(ex)
        }
    }

    private fun loadStopWords(): Set<String> {
        return try {
            val json = JSONObject(context.assets.open("CommonWords.json").bufferedReader().use { it.readText() })
            val array = json.optJSONArray("words") ?: return emptySet()
            buildSet {
                for (i in 0 until array.length()) add(array.getString(i).lowercase())
            }
        } catch (ex: Exception) {
            logError(ex)
            emptySet()
        }
    }

    private fun logLine(message: String) {
        runCatching {
            synchronized(fileLock) {
                rollErrorLog()
                val key = message.replace(Regex("request [0-9A-Z]{8,}"), "request")
                if (!seenErrors.add(key)) return@runCatching
                val stamp = LocalDateTime.now().format(DateTimeFormatter.ofPattern("yyyy-MM-dd HH:mm:ss"))
                errorFile().appendText("[$stamp] $message\n")
            }
        }
    }

    private var picture: ExoPlayer? = null
    private var pictureChannel = ""
    private var pictureUrl = ""
    private var pictureTicket = 0
    private var pictureBusy = false
    private var pictureMissAt = 0L

    fun playerView(context: Context): PlayerView {
        val player = picture ?: buildPlayer(context).also { picture = it }
        val view = LayoutInflater.from(context).inflate(R.layout.stream_player, null) as PlayerView
        view.player = player
        if (pictureUrl.isNotEmpty()) startPicture(player, pictureUrl)
        return view
    }

    fun playChannel(channel: String) {
        val name = channel.trim().trimStart('#').lowercase()
        if (name.isEmpty() || name == pictureChannel || pictureBusy) return
        if (pictureNote.isNotEmpty() && System.currentTimeMillis() - pictureMissAt < 20_000) return
        pictureBusy = true
        val ticket = ++pictureTicket
        Thread {
            try {
                val url = TwitchPicture.playlist(name)
                if (ticket != pictureTicket) return@Thread
                main.post {
                    if (ticket != pictureTicket) return@post
                    pictureBusy = false
                    pictureChannel = name
                    pictureNote = ""
                    pictureUrl = url
                    picture?.let { startPicture(it, url) }
                }
            } catch (offline: TwitchPicture.Offline) {
                if (ticket == pictureTicket) main.post { pictureMissed(name, "$name is not live.") }
            } catch (error: Exception) {
                if (ticket == pictureTicket) main.post {
                    pictureMissed(name, "The picture did not open.")
                    record("Picture did not open. ${error.javaClass.simpleName}")
                }
            }
        }.start()
    }

    private fun pictureMissed(name: String, note: String) {
        pictureBusy = false
        pictureChannel = ""
        pictureUrl = ""
        pictureMissAt = System.currentTimeMillis()
        pictureNote = note
        status = note
        if (note.endsWith("is not live.")) record(note)
    }

    fun pauseVideo() {
        picture?.pause()
    }

    fun resumeVideo() {
        if (screen == "twitch-chat" || screen == "stream" || screen == "stream-full") picture?.play()
    }

    fun destroyVideo() {
        pictureTicket++
        pictureBusy = false
        picture?.release()
        picture = null
        pictureChannel = ""
        pictureUrl = ""
    }

    private fun buildPlayer(context: Context): ExoPlayer {
        val source = DefaultHttpDataSource.Factory().setUserAgent(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36"
        )
        return ExoPlayer.Builder(context).setMediaSourceFactory(DefaultMediaSourceFactory(source)).build().apply {
            playWhenReady = true
            addListener(object : Player.Listener {
                override fun onPlayerError(error: PlaybackException) {
                    val code = error.errorCodeName
                    main.post {
                        pictureMissed(pictureChannel, "The picture did not open.")
                        record("Picture did not open. $code")
                    }
                }
            })
        }
    }

    private fun startPicture(player: ExoPlayer, url: String) {
        val current = player.currentMediaItem?.localConfiguration?.uri?.toString()
        if (current == url && player.playbackState != Player.STATE_IDLE) {
            player.play()
            return
        }
        player.setMediaItem(MediaItem.fromUri(url))
        player.prepare()
        player.play()
    }

    private fun noteChannel(channel: String) {
        IrcHub.join(context, channel)
        val name = channel.trim().trimStart('#').lowercase()
        if (name.isBlank() || name.equals(pictureChannel, ignoreCase = true)) return
        pictureChannel = ""
        playChannel(name)
    }

    // A line can arrive twice: once from the page and once from EventSub or the YouTube reader.
    private fun absorb(msg: ChatMessage, fresh: MutableList<ChatMessage>): Boolean {
        if (foldEcho(msg)) return true
        val said = spoken(msg)
        if (said.isEmpty()) return false
        for (i in fresh.lastIndex downTo 0) {
            val existing = fresh[i]
            if (!existing.platform.equals(msg.platform, ignoreCase = true)) continue
            if (!existing.user.equals(msg.user, ignoreCase = true)) continue
            if (spoken(existing) != said) continue
            if (plainBody(msg).length > plainBody(existing).length) {
                loggedKeys.remove(messageKey(existing))
                fresh.removeAt(i)
                return false
            }
            return true
        }
        return false
    }

    private fun foldEcho(msg: ChatMessage): Boolean {
        val said = spoken(msg)
        if (said.isEmpty()) return false
        val start = (messages.size - 40).coerceAtLeast(0)
        for (i in messages.lastIndex downTo start) {
            val existing = messages[i]
            if (!existing.platform.equals(msg.platform, ignoreCase = true)) continue
            if (!existing.user.equals(msg.user, ignoreCase = true)) continue
            if (spoken(existing) != said) continue
            if (plainBody(msg).length > plainBody(existing).length) {
                loggedKeys.remove(messageKey(existing))
                messages.removeAt(i)
                return false
            }
            return true
        }
        return false
    }

    private fun spoken(msg: ChatMessage) = plainBody(msg).lowercase().replace(Regex("\\s+"), " ").trim()

    private fun messageKey(msg: ChatMessage) = "${msg.platform}\u001f${msg.user}\u001f${msg.time}\u001f${msg.text}"

    private fun errorFile() = File(root(), "error.log")

    private fun rollErrorLog() {
        val day = LocalDate.now().toString()
        if (errorDay == day) return
        errorDay = day
        val file = errorFile()
        file.parentFile?.mkdirs()
        val first = if (file.exists() && file.length() > 0L) file.bufferedReader().use { it.readLine() } else null
        if (first == null || !first.startsWith("[$day")) {
            file.writeText("")
            seenErrors.clear()
        } else {
            seenErrors.clear()
            file.useLines { lines ->
                lines.forEach { line ->
                    val body = line.substringAfter("] ", "")
                    if (body.isEmpty() || body == "BluberryJam opened." || body == "DuoChat opened.") return@forEach
                    seenErrors.add(body.replace(Regex("request [0-9A-Z]{8,}"), "request"))
                }
            }
        }
    }

    private fun logError(ex: Throwable) {
        logLine("EXCEPTION: ${ex.stackTraceToString()}")
    }

    private fun messageFrom(json: JSONObject, id: Long): ChatMessage {
        return ChatMessage(
            id = id,
            platform = json.optString("Platform"),
            user = json.optString("User"),
            login = json.optString("Login"),
            text = json.optString("Text"),
            time = json.optString("Time"),
            replyUser = json.optString("ReplyUser"),
            replyText = json.optString("ReplyText"),
            subYears = json.optString("SubYears"),
            nameColor = json.optString("NameColor"),
            badges = json.optJSONArray("Badges").toBadges(),
            parts = json.optJSONArray("Parts").toParts(),
            feed = json.optString("Feed"),
            source = json.optString("Source"),
            bits = json.optInt("Bits", 0)
        )
    }

    private fun messageToJson(msg: ChatMessage): JSONObject {
        return JSONObject()
            .put("Platform", msg.platform)
            .put("User", msg.user)
            .put("Text", msg.text)
            .put("Time", msg.time)
            .put("ReplyUser", msg.replyUser)
            .put("ReplyText", msg.replyText)
            .put("SubYears", msg.subYears)
            .put("NameColor", msg.nameColor)
            .put("Feed", msg.feed)
            .put("Source", msg.source)
            .put("Bits", msg.bits)
            .put("Badges", JSONArray().apply { msg.badges.forEach { put(JSONObject().put("Src", it.src).put("Alt", it.alt)) } })
            .put("Parts", JSONArray().apply {
                msg.parts.forEach {
                    put(JSONObject().put("Type", it.type).put("Content", it.content).put("Src", it.src).put("Alt", it.alt))
                }
            })
    }

    private fun JSONArray?.toBadges(): List<ChatBadge> {
        if (this == null) return emptyList()
        return buildList {
            for (i in 0 until length()) {
                val item = optJSONObject(i) ?: continue
                add(ChatBadge(item.optString("Src"), item.optString("Alt")))
            }
        }
    }

    private fun JSONArray?.toParts(): List<ChatPart> {
        if (this == null) return emptyList()
        return buildList {
            for (i in 0 until length()) {
                val item = optJSONObject(i) ?: continue
                add(ChatPart(item.optString("Type", "text"), item.optString("Content"), item.optString("Src"), item.optString("Alt")))
            }
        }
    }
}

fun normalizeChannel(raw: String): String {
    val value = raw.trim().trimStart('@')
    val uri = runCatching { Uri.parse(value) }.getOrNull() ?: return value
    if (uri.host?.contains("twitch.tv", ignoreCase = true) != true) return value
    val seg = uri.pathSegments
    if (seg.size >= 2 && seg[0].equals("popout", ignoreCase = true)) return seg[1]
    if (seg.isNotEmpty() && !seg[0].equals("popout", ignoreCase = true)) return seg[0]
    return value
}

fun normalizeVideo(raw: String): String {
    val value = raw.trim()
    val uri = runCatching { Uri.parse(value) }.getOrNull() ?: return value
    if (uri.scheme.isNullOrBlank()) return value
    uri.getQueryParameter("v")?.let { if (it.isNotBlank()) return it }
    val seg = uri.pathSegments
    if (uri.host?.contains("youtu.be", ignoreCase = true) == true && seg.isNotEmpty()) return seg[0]
    if (seg.size >= 2 && seg[0].lowercase() in setOf("live", "shorts", "embed")) return seg[1]
    return value
}
