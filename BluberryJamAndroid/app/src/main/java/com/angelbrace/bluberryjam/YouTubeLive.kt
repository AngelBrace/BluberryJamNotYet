package com.angelbrace.bluberryjam

import android.net.Uri
import android.webkit.CookieManager
import org.json.JSONArray
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

private const val BROWSER_AGENT =
    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36"

// Asks YouTube for live chat the same way the popout does: one continuation,
// then the next, waiting the timeout YouTube sends. No page has to stay alive.
class YouTubeLive {
    private val gate = Any()
    private var worker: Thread? = null
    @Volatile private var target = ""
    private var reported = ""

    fun start(target: String, line: (JSONObject) -> Unit, status: (String) -> Unit, listening: (Boolean) -> Unit) {
        stop()
        this.target = target
        synchronized(gate) { reported = "" }
        val thread = Thread({ run(line, status, listening) }, "youtube-live")
        thread.isDaemon = true
        synchronized(gate) { worker = thread }
        thread.start()
    }

    fun stop() {
        val thread = synchronized(gate) { worker.also { worker = null } }
        thread?.interrupt()
    }

    private fun current() = synchronized(gate) { worker === Thread.currentThread() }

    private fun run(line: (JSONObject) -> Unit, status: (String) -> Unit, listening: (Boolean) -> Unit) {
        while (current()) {
            var restart = false
            try {
                val id = resolveVideo(target)
                if (id == null) {
                    say(status, "YouTube chat is offline.")
                } else {
                    val page = fetchPopout(id)
                    if (page.unavailable != null) {
                        say(status, page.unavailable)
                    } else if (page.key == null || page.context == null || page.continuation == null) {
                        say(status, "YouTube chat is offline.")
                    } else {
                        say(status, "YouTube chat is listening.")
                        listening(true)
                        var token: String = page.continuation
                        var since = System.currentTimeMillis()
                        while (current()) {
                            val batch = poll(id, page.key, page.context, token)
                            if (batch.unavailable != null) {
                                say(status, batch.unavailable)
                                break
                            }
                            val next = batch.continuation
                            if (next == null) {
                                say(status, "YouTube chat is offline.")
                                break
                            }
                            batch.lines.forEach(line)
                            token = next
                            Thread.sleep(batch.timeoutMs.coerceIn(1000, 30000).toLong())
                            if (System.currentTimeMillis() - since < 3 * 60_000L) continue
                            since = System.currentTimeMillis()
                            val again = resolveVideo(target)
                            if (again != null && again != id) {
                                restart = true
                                break
                            }
                        }
                        listening(false)
                    }
                }
            } catch (ex: InterruptedException) {
                listening(false)
                return
            } catch (ex: Exception) {
                listening(false)
                say(status, "YouTube chat is offline.")
            }
            if (!current()) return
            if (restart) continue
            try {
                Thread.sleep(3 * 60_000L)
            } catch (ex: InterruptedException) {
                return
            }
        }
    }

    private fun say(status: (String) -> Unit, text: String) {
        synchronized(gate) {
            if (reported == text) return
            reported = text
        }
        status(text)
    }

    private fun resolveVideo(target: String): String? {
        videoId(target)?.let { return it }
        val live = channelLiveUrl(target) ?: return null
        val (finalUrl, html) = fetch(live, null, null)
        videoId(finalUrl)?.let { return it }
        return Regex("[?&]v=([A-Za-z0-9_-]{11})").find(html)?.groupValues?.get(1)
    }

    private data class Popout(val key: String?, val context: String?, val continuation: String?, val unavailable: String?)

    private data class Batch(val lines: List<JSONObject>, val continuation: String?, val timeoutMs: Int, val unavailable: String?)

    private fun fetchPopout(videoId: String): Popout {
        val (_, html) = fetch("https://www.youtube.com/live_chat?is_popout=1&v=" + Uri.encode(videoId), null, null)
        val key = Regex("\"INNERTUBE_API_KEY\":\"([A-Za-z0-9_-]+)\"").find(html)?.groupValues?.get(1)
        val context = jsonAfter(html, "\"INNERTUBE_CONTEXT\":")
        val initial = listOf("ytInitialData = ", "ytInitialData=", "ytInitialData\"] = ", "ytInitialData\"]=", "ytInitialData'] = ")
            .firstNotNullOfOrNull { jsonAfter(html, it) }
        var continuation: String? = null
        var unavailable: String? = null
        if (initial != null) {
            runCatching {
                val root = JSONObject(initial)
                continuation = findLiveContinuation(root)
                if (continuation == null) unavailable = findUnavailable(root)
            }
        }
        return Popout(key, context, continuation, unavailable)
    }

    private fun poll(videoId: String, key: String, context: String, continuation: String): Batch {
        val url = "https://www.youtube.com/youtubei/v1/live_chat/get_live_chat?key=" + Uri.encode(key)
        val body = JSONObject().put("context", JSONObject(context)).put("continuation", continuation).toString()
        val (_, json) = fetch(url, body, "https://www.youtube.com/live_chat?is_popout=1&v=" + Uri.encode(videoId))
        val root = JSONObject(json)
        val unavailable = findUnavailable(root)
        val live = findObject(root, "liveChatContinuation") ?: return Batch(emptyList(), null, 5000, unavailable)
        val lines = ArrayList<JSONObject>()
        live.optJSONArray("actions")?.let { actions ->
            for (i in 0 until actions.length()) {
                val action = actions.optJSONObject(i) ?: continue
                val item = action.optJSONObject("addChatItemAction")?.optJSONObject("item")
                    ?: action.optJSONObject("replaceChatItemAction")?.optJSONObject("item")
                    ?: continue
                addItem(lines, item)
            }
        }
        var next: String? = null
        var timeout = 5000
        live.optJSONArray("continuations")?.let { list ->
            for (i in 0 until list.length()) {
                val read = readContinuation(list.optJSONObject(i) ?: continue) ?: continue
                next = read.first
                timeout = read.second
                break
            }
        }
        return Batch(lines, next, timeout, if (next == null) unavailable else null)
    }

    private fun addItem(lines: MutableList<JSONObject>, item: JSONObject) {
        val names = item.keys()
        while (names.hasNext()) {
            val name = names.next()
            readRenderer(name, item.optJSONObject(name) ?: continue)?.let { lines.add(it) }
        }
    }

    private fun readRenderer(name: String, node: JSONObject): JSONObject? {
        if (name == "liveChatBannerRenderer") {
            val contents = node.optJSONObject("contents") ?: return null
            val keys = contents.keys()
            while (keys.hasNext()) {
                val key = keys.next()
                readRenderer(key, contents.optJSONObject(key) ?: continue)?.let { return it }
            }
            return null
        }
        if (name !in setOf(
                "liveChatTextMessageRenderer",
                "liveChatPaidMessageRenderer",
                "liveChatPaidStickerRenderer",
                "liveChatMembershipItemRenderer",
                "liveChatViewerEngagementMessageRenderer"
            )
        ) return null

        val user = readText(node, "authorName")
        if (user.isEmpty()) return null
        val parts = JSONArray()
        val amount = readText(node, "purchaseAmountText")
        if (amount.isNotEmpty()) parts.put(textPart(amount))
        if (name == "liveChatMembershipItemRenderer") {
            val joined = oneSpace(listOf(readText(node, "headerPrimaryText"), readText(node, "headerSubtext")))
            if (joined.isNotEmpty()) parts.put(textPart(joined))
        }
        node.optJSONObject("message")?.let { readRuns(it, parts) }
        if (name == "liveChatPaidStickerRenderer") node.optJSONObject("sticker")?.let { addSticker(it, parts) }
        if (parts.length() == 0) return null
        val text = oneSpace((0 until parts.length()).map { i ->
            val part = parts.getJSONObject(i)
            if (part.optString("Type") == "emote") part.optString("Alt").ifEmpty { part.optString("Content") } else part.optString("Content")
        })
        if (text.isEmpty()) return null
        return JSONObject()
            .put("Platform", "youtube")
            .put("Source", "reader")
            .put("User", user)
            .put("Text", text)
            .put("Time", readTime(node))
            .put("Badges", readBadges(node))
            .put("Parts", parts)
    }

    private fun textPart(text: String) = JSONObject().put("Type", "text").put("Content", text)

    private fun readRuns(message: JSONObject, parts: JSONArray) {
        val runs = message.optJSONArray("runs")
        if (runs == null) {
            val simple = readText(message)
            if (simple.isNotEmpty()) parts.put(textPart(simple))
            return
        }
        for (i in 0 until runs.length()) {
            val run = runs.optJSONObject(i) ?: continue
            if (run.has("text")) {
                val value = run.optString("text")
                if (value.isNotEmpty()) parts.put(textPart(value))
                continue
            }
            val emoji = run.optJSONObject("emoji") ?: continue
            var alt = ""
            emoji.optJSONArray("shortcuts")?.let { cuts ->
                for (j in 0 until cuts.length()) {
                    alt = cuts.optString(j)
                    if (alt.isNotEmpty()) break
                }
            }
            if (alt.isEmpty()) alt = emoji.optString("emojiId")
            val src = largestThumb(emoji, "image")
            if (src.isEmpty() && alt.isEmpty()) continue
            parts.put(JSONObject().put("Type", "emote").put("Src", src).put("Alt", alt.ifEmpty { "emote" }))
        }
    }

    private fun addSticker(sticker: JSONObject, parts: JSONArray) {
        val src = largestThumb(sticker, "thumbnails").ifEmpty { largestUrl(sticker.optJSONArray("thumbnails")) }
        if (src.isEmpty()) return
        val alt = sticker.optJSONObject("accessibility")?.optJSONObject("accessibilityData")?.optString("label").orEmpty().ifEmpty { "sticker" }
        parts.put(JSONObject().put("Type", "emote").put("Src", src).put("Alt", alt))
    }

    private fun readBadges(node: JSONObject): JSONArray {
        val badges = JSONArray()
        val list = node.optJSONArray("authorBadges") ?: return badges
        for (i in 0 until list.length()) {
            val badge = list.optJSONObject(i)?.optJSONObject("liveChatAuthorBadgeRenderer") ?: continue
            val src = largestThumb(badge, "customThumbnail")
            if (src.isEmpty()) continue
            badges.put(JSONObject().put("Src", src).put("Alt", badge.optString("tooltip").ifEmpty { "badge" }))
        }
        return badges
    }

    private fun readTime(node: JSONObject): String {
        val usec = node.optString("timestampUsec").toLongOrNull() ?: return stamp(Date())
        return stamp(Date(usec / 1000))
    }

    private fun readText(node: JSONObject, property: String): String {
        val child = node.opt(property) ?: return ""
        return when (child) {
            is String -> child
            is JSONObject -> readText(child)
            else -> ""
        }
    }

    private fun readText(node: JSONObject): String {
        if (node.has("simpleText")) return node.optString("simpleText")
        val runs = node.optJSONArray("runs") ?: return ""
        val text = StringBuilder()
        for (i in 0 until runs.length()) text.append(runs.optJSONObject(i)?.optString("text").orEmpty())
        return text.toString()
    }

    private fun largestThumb(node: JSONObject, property: String): String {
        val image = node.optJSONObject(property)
        if (image != null) return largestUrl(image.optJSONArray("thumbnails"))
        return largestUrl(node.optJSONArray(property))
    }

    private fun largestUrl(thumbs: JSONArray?): String {
        if (thumbs == null) return ""
        var best = ""
        var width = -1
        for (i in 0 until thumbs.length()) {
            val thumb = thumbs.optJSONObject(i) ?: continue
            val url = thumb.optString("url")
            if (!url.startsWith("http", ignoreCase = true)) continue
            val size = thumb.optInt("width", 0)
            if (size >= width) {
                width = size
                best = url
            }
        }
        return best
    }

    private fun readContinuation(entry: JSONObject): Pair<String, Int>? {
        for (name in listOf("timedContinuationData", "invalidationContinuationData", "reloadContinuationData")) {
            val data = entry.optJSONObject(name) ?: continue
            val token = data.optString("continuation")
            if (token.isEmpty()) continue
            val wait = data.optInt("timeoutMs", 0)
            return token to (if (wait > 0) wait else 5000)
        }
        return null
    }

    private fun findLiveContinuation(root: JSONObject): String? {
        val live = findObject(root, "liveChatRenderer") ?: return null
        live.optJSONArray("continuations")?.let { list ->
            for (i in 0 until list.length()) readContinuation(list.optJSONObject(i) ?: continue)?.let { return it.first }
        }
        return findContinuationToken(live)
    }

    private fun findContinuationToken(node: Any?): String? {
        when (node) {
            is JSONObject -> {
                readContinuation(node)?.let { return it.first }
                val keys = node.keys()
                while (keys.hasNext()) findContinuationToken(node.opt(keys.next()))?.let { return it }
            }
            is JSONArray -> for (i in 0 until node.length()) findContinuationToken(node.opt(i))?.let { return it }
        }
        return null
    }

    private fun findUnavailable(root: JSONObject): String? {
        val message = root.optJSONObject("contents")?.optJSONObject("messageRenderer") ?: return null
        return readText(message, "text").ifEmpty { null }
    }

    private fun findObject(node: Any?, name: String): JSONObject? {
        when (node) {
            is JSONObject -> {
                node.optJSONObject(name)?.let { return it }
                val keys = node.keys()
                while (keys.hasNext()) findObject(node.opt(keys.next()), name)?.let { return it }
            }
            is JSONArray -> for (i in 0 until node.length()) findObject(node.opt(i), name)?.let { return it }
        }
        return null
    }

    // Returns the final address after redirects and the body.
    private fun fetch(url: String, json: String?, referrer: String?): Pair<String, String> {
        val conn = (URL(url).openConnection() as HttpURLConnection).apply {
            connectTimeout = 20000
            readTimeout = 20000
            instanceFollowRedirects = true
            setRequestProperty("User-Agent", BROWSER_AGENT)
            setRequestProperty("Accept-Language", "en-US,en;q=0.9")
            CookieManager.getInstance().getCookie("https://www.youtube.com")?.let { if (it.isNotBlank()) setRequestProperty("Cookie", it) }
            if (referrer != null) setRequestProperty("Referer", referrer)
            if (json != null) {
                requestMethod = "POST"
                doOutput = true
                setRequestProperty("Content-Type", "application/json")
            }
        }
        try {
            if (json != null) conn.outputStream.use { it.write(json.toByteArray()) }
            val code = conn.responseCode
            if (code !in 200..299) throw java.io.IOException("YouTube returned $code")
            val body = conn.inputStream.bufferedReader().use { it.readText() }
            return conn.url.toString() to body
        } finally {
            conn.disconnect()
        }
    }

    private fun jsonAfter(html: String, marker: String): String? {
        var at = 0
        while (at < html.length) {
            val found = html.indexOf(marker, at)
            if (found < 0) return null
            var start = found + marker.length
            while (start < html.length && html[start].isWhitespace()) start++
            if (start < html.length && (html[start] == '{' || html[start] == '[')) {
                sliceJson(html, start)?.let { return it }
            }
            at = found + marker.length
        }
        return null
    }

    private fun sliceJson(text: String, start: Int): String? {
        val open = text[start]
        val close = if (open == '{') '}' else ']'
        var depth = 0
        var inString = false
        var escape = false
        for (i in start until text.length) {
            val ch = text[i]
            if (inString) {
                when {
                    escape -> escape = false
                    ch == '\\' -> escape = true
                    ch == '"' -> inString = false
                }
                continue
            }
            when (ch) {
                '"' -> inString = true
                open -> depth++
                close -> {
                    depth--
                    if (depth == 0) return text.substring(start, i + 1)
                }
            }
        }
        return null
    }

    companion object {
        fun stamp(date: Date): String = SimpleDateFormat("yyyy-MM-dd HH:mm:ss", Locale.US).format(date)

        fun oneSpace(pieces: List<String>) = pieces.joinToString(" ").replace(Regex("\\s+"), " ").trim()

        fun videoId(raw: String): String? {
            val value = raw.trim()
            if (value.isEmpty()) return null
            val uri = runCatching { Uri.parse(value) }.getOrNull()
            if (uri == null || uri.scheme.isNullOrBlank()) {
                return if (value.length == 11 && value.all { it.isLetterOrDigit() || it == '_' || it == '-' }) value else null
            }
            uri.getQueryParameter("v")?.let { return if (it.length == 11) it else null }
            val seg = uri.pathSegments
            if (uri.host?.contains("youtu.be", ignoreCase = true) == true && seg.isNotEmpty() && seg[0].length == 11) return seg[0]
            if (seg.size >= 2 && seg[1].length == 11 && seg[0].lowercase() in setOf("live", "shorts", "embed")) return seg[1]
            return null
        }

        fun channelLiveUrl(raw: String): String? {
            val value = raw.trim()
            if (value.isEmpty() || videoId(value) != null) return null
            if (!value.contains("://") && !value.contains('.')) {
                val handle = value.trimStart('@')
                if (handle.isEmpty() || handle.any { it.isWhitespace() || it == '/' }) return null
                return "https://www.youtube.com/@$handle/live"
            }
            val uri = runCatching { Uri.parse(value) }.getOrNull() ?: return null
            val host = uri.host.orEmpty()
            if (!host.contains("youtube.com", ignoreCase = true) && !host.contains("youtu.be", ignoreCase = true)) return null
            val seg = uri.pathSegments
            if (seg.isEmpty()) return null
            val root = when {
                seg[0].startsWith("@") -> seg[0]
                seg.size >= 2 && seg[0] in setOf("channel", "c", "user") -> seg[0] + "/" + seg[1]
                else -> return null
            }
            return "https://www.youtube.com/$root/live"
        }
    }
}
