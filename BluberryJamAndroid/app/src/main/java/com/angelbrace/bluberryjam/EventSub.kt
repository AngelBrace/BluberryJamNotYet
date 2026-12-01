package com.angelbrace.bluberryjam

import okhttp3.FormBody
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.time.OffsetDateTime
import java.time.ZoneOffset
import java.util.Date
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.Executors
import java.util.concurrent.ScheduledFuture
import java.util.concurrent.TimeUnit

private const val SOCKET_URL = "wss://eventsub.wss.twitch.tv/ws"
private val JSON_TYPE = "application/json".toMediaType()

class EventSubLoginException(message: String) : Exception(message)

data class EventSubAuth(
    val accessToken: String,
    val clientId: String,
    val expiresAt: Long,
    val login: String,
    val refreshToken: String,
    val scopes: List<String>,
    val userId: String
) {
    fun canSend() = scopes.contains("user:write:chat")

    companion object {
        val http: OkHttpClient = OkHttpClient.Builder()
            .connectTimeout(20, TimeUnit.SECONDS)
            .readTimeout(30, TimeUnit.SECONDS)
            .build()

        // Same file and fields as the Windows app, so a copied file works on either.
        fun load(file: File): EventSubAuth? = runCatching {
            if (!file.exists()) return null
            val json = JSONObject(file.readText())
            val scopes = json.optJSONArray("Scopes")?.let { list -> (0 until list.length()).map { list.optString(it) }.filter { it.isNotEmpty() } }.orEmpty()
            val expires = json.optString("ExpiresAt").let { raw ->
                runCatching { OffsetDateTime.parse(raw).toInstant().toEpochMilli() }.getOrDefault(0L)
            }
            EventSubAuth(
                json.optString("AccessToken"),
                json.optString("ClientId"),
                expires,
                json.optString("Login"),
                json.optString("RefreshToken"),
                scopes,
                json.optString("UserId")
            ).takeIf { it.accessToken.isNotEmpty() && it.login.isNotEmpty() }
        }.getOrNull()

        fun save(file: File, auth: EventSubAuth) {
            val json = JSONObject()
                .put("AccessToken", auth.accessToken)
                .put("ClientId", auth.clientId)
                .put("ExpiresAt", OffsetDateTime.ofInstant(Date(auth.expiresAt).toInstant(), ZoneOffset.UTC).toString())
                .put("Login", auth.login)
                .put("RefreshToken", auth.refreshToken)
                .put("Scopes", JSONArray(auth.scopes))
                .put("UserId", auth.userId)
            file.parentFile?.mkdirs()
            file.writeText(json.toString(2))
        }

        // Twitch's device login: the phone shows a code, the user approves it on twitch.tv/activate.
        fun signIn(clientId: String, showCode: (String, String) -> Unit, stillWanted: () -> Boolean): EventSubAuth {
            val started = post("https://id.twitch.tv/oauth2/device", mapOf(
                "client_id" to clientId,
                "scopes" to "user:read:chat user:write:chat user:read:whispers user:manage:whispers"
            ))
            if (!started.first) {
                throw EventSubLoginException(
                    if (started.second.toString().contains("client", ignoreCase = true)) "Twitch did not accept that client id."
                    else "Twitch did not start an EventSub login."
                )
            }
            val doc = started.second
            val device = doc.optString("device_code")
            val uri = doc.optString("verification_uri").ifEmpty { "https://www.twitch.tv/activate" }
            var interval = doc.optInt("interval", 5).coerceAtLeast(5)
            val deadline = System.currentTimeMillis() + doc.optInt("expires_in", 1800).coerceAtLeast(30) * 1000L
            showCode(doc.optString("user_code"), uri)

            while (System.currentTimeMillis() < deadline) {
                Thread.sleep(interval * 1000L)
                if (!stillWanted()) throw EventSubLoginException("Twitch login was cancelled.")
                val poll = post("https://id.twitch.tv/oauth2/token", mapOf(
                    "client_id" to clientId,
                    "device_code" to device,
                    "grant_type" to "urn:ietf:params:oauth:grant-type:device_code"
                ))
                if (poll.first) return finish(clientId, poll.second, "", "")
                when (poll.second.optString("message").ifEmpty { poll.second.optString("error") }) {
                    "authorization_pending" -> continue
                    "slow_down" -> interval += 5
                    "access_denied" -> throw EventSubLoginException("Twitch login was cancelled.")
                    "expired_token" -> throw EventSubLoginException("The code expired. Tap Connect again.")
                    else -> throw EventSubLoginException("Twitch did not return a token. Tap Connect to try again.")
                }
            }
            throw EventSubLoginException("The code expired. Tap Connect again.")
        }

        fun refresh(auth: EventSubAuth): EventSubAuth {
            if (auth.refreshToken.isEmpty()) throw EventSubLoginException("The saved Twitch login expired. Tap Connect.")
            val poll = post("https://id.twitch.tv/oauth2/token", mapOf(
                "client_id" to auth.clientId,
                "refresh_token" to auth.refreshToken,
                "grant_type" to "refresh_token"
            ))
            if (!poll.first) throw EventSubLoginException("The saved Twitch login expired. Tap Connect.")
            return finish(auth.clientId, poll.second, auth.refreshToken, auth.login)
        }

        private fun finish(clientId: String, token: JSONObject, oldRefresh: String, oldLogin: String): EventSubAuth {
            val access = token.optString("access_token")
            if (access.isEmpty()) throw EventSubLoginException("Twitch did not return a token. Tap Connect to try again.")
            val expires = System.currentTimeMillis() + token.optInt("expires_in", 3600).coerceAtLeast(60) * 1000L
            val who = get("https://id.twitch.tv/oauth2/validate", "OAuth $access", null)
            val scopes = who.second.optJSONArray("scopes")?.let { list -> (0 until list.length()).map { list.optString(it) }.filter { it.isNotEmpty() } }.orEmpty()
            return EventSubAuth(
                access,
                clientId,
                expires,
                who.second.optString("login").ifEmpty { oldLogin },
                token.optString("refresh_token").ifEmpty { oldRefresh },
                scopes,
                who.second.optString("user_id")
            )
        }

        private fun post(url: String, form: Map<String, String>): Pair<Boolean, JSONObject> {
            val body = FormBody.Builder().apply { form.forEach { (k, v) -> add(k, v) } }.build()
            return read(http.newCall(Request.Builder().url(url).post(body).build()).execute())
        }

        fun get(url: String, authorization: String, clientId: String?): Pair<Boolean, JSONObject> {
            val request = Request.Builder().url(url).header("Authorization", authorization)
            if (clientId != null) request.header("Client-Id", clientId)
            return read(http.newCall(request.build()).execute())
        }

        fun postJson(url: String, auth: EventSubAuth, body: JSONObject): Triple<Int, JSONObject, String> {
            val request = Request.Builder().url(url)
                .header("Authorization", "Bearer " + auth.accessToken)
                .header("Client-Id", auth.clientId)
                .post(body.toString().toRequestBody(JSON_TYPE))
                .build()
            http.newCall(request).execute().use { resp ->
                val raw = resp.body?.string().orEmpty()
                return Triple(resp.code, runCatching { JSONObject(raw.ifBlank { "{}" }) }.getOrDefault(JSONObject()), raw)
            }
        }

        private fun read(resp: Response): Pair<Boolean, JSONObject> = resp.use {
            val raw = it.body?.string().orEmpty()
            it.isSuccessful to runCatching { JSONObject(raw.ifBlank { "{}" }) }.getOrDefault(JSONObject())
        }

        fun userIdFor(auth: EventSubAuth, login: String): String {
            val name = login.trim().trimStart('#').lowercase()
            val found = get("https://api.twitch.tv/helix/users?login=" + android.net.Uri.encode(name), "Bearer " + auth.accessToken, auth.clientId)
            return found.second.optJSONArray("data")?.optJSONObject(0)?.optString("id").orEmpty()
        }

        // Returns null when Twitch took the line, otherwise the reason to show.
        fun sendChat(auth: EventSubAuth, broadcasterId: String, message: String): String? {
            if (!auth.canSend()) return "Tap Connect in Setup so BluberryJam can send. Twitch needs permission to write chat."
            val text = message.replace('\r', ' ').replace('\n', ' ').trim().take(500)
            if (text.isEmpty()) return "Type a message first."
            if (broadcasterId.isEmpty() || auth.userId.isEmpty()) return "BluberryJam could not find that Twitch channel."
            val (code, doc, raw) = postJson("https://api.twitch.tv/helix/chat/messages", auth, JSONObject()
                .put("broadcaster_id", broadcasterId)
                .put("sender_id", auth.userId)
                .put("message", text))
            if (code == 401) return "Tap Connect in Setup so BluberryJam can send. Twitch needs permission to write chat."
            if (code !in 200..299) return "Twitch did not send that line. ($code ${raw.take(120)})"
            val row = doc.optJSONArray("data")?.optJSONObject(0) ?: return "Twitch did not send that line."
            if (row.optBoolean("is_sent")) return null
            return row.optJSONObject("drop_reason")?.optString("message")?.ifEmpty { null } ?: "Twitch did not send that line."
        }
    }
}

// One Twitch room over EventSub. Everything runs on its own worker thread;
// the callbacks are called from that thread.
class EventSubClient(
    private var auth: EventSubAuth,
    private val channel: String,
    private val line: (JSONObject) -> Unit,
    private val status: (String) -> Unit,
    private val listening: (Boolean) -> Unit,
    private val failed: (Exception) -> Unit,
    private val renew: (EventSubAuth) -> EventSubAuth
) {
    private val worker = Executors.newSingleThreadScheduledExecutor { Thread(it, "eventsub").apply { isDaemon = true } }
    private val badges = ConcurrentHashMap<String, Pair<String, String>>()
    private var socket: WebSocket? = null
    private var generation = 0
    private var heard = 0L
    private var window = 30_000L
    private var watchdog: ScheduledFuture<*>? = null
    private var retry: ScheduledFuture<*>? = null
    @Volatile private var stopped = false
    @Volatile var broadcasterId = ""
        private set

    fun start() {
        worker.execute {
            try {
                broadcasterId = EventSubAuth.userIdFor(auth, channel)
                if (auth.userId.isEmpty() || broadcasterId.isEmpty()) {
                    status("EventSub could not find $channel on Twitch.")
                    return@execute
                }
                loadBadges()
                connect(SOCKET_URL, carry = false)
            } catch (ex: Exception) {
                failed(ex)
                dropped()
            }
        }
    }

    fun stop() {
        stopped = true
        worker.execute {
            generation++
            socket?.close(1000, null)
            socket = null
            watchdog?.cancel(false)
            retry?.cancel(false)
        }
        worker.shutdown()
        listening(false)
    }

    private fun connect(url: String, carry: Boolean) {
        if (stopped) return
        val mine = ++generation
        socket?.close(1000, null)
        heard = System.currentTimeMillis()
        socket = EventSubAuth.http.newWebSocket(Request.Builder().url(url).build(), object : WebSocketListener() {
            override fun onMessage(webSocket: WebSocket, text: String) {
                runOnWorker { if (mine == generation) handle(text, carry) }
            }

            override fun onClosed(webSocket: WebSocket, code: Int, reason: String) {
                runOnWorker { if (mine == generation) dropped() }
            }

            override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
                runOnWorker {
                    if (mine != generation) return@runOnWorker
                    failed(Exception(t))
                    dropped()
                }
            }
        })
        status(if (carry) "EventSub reconnected." else "EventSub socket open.")
        watchdog?.cancel(false)
        watchdog = worker.scheduleWithFixedDelay({
            if (mine == generation && System.currentTimeMillis() - heard > window + 5000) {
                status("EventSub keepalive missed.")
                dropped()
            }
        }, 5, 5, TimeUnit.SECONDS)
    }

    private fun runOnWorker(block: () -> Unit) {
        if (stopped) return
        runCatching { worker.execute(block) }
    }

    private fun dropped() {
        if (stopped) return
        generation++
        socket?.cancel()
        socket = null
        watchdog?.cancel(false)
        listening(false)
        status("EventSub dropped. Retrying in 60s.")
        retry?.cancel(false)
        retry = worker.schedule({ connect(SOCKET_URL, carry = false) }, 60, TimeUnit.SECONDS)
    }

    private fun handle(raw: String, carry: Boolean) {
        heard = System.currentTimeMillis()
        val root = runCatching { JSONObject(raw) }.getOrNull() ?: return
        val meta = root.optJSONObject("metadata") ?: return
        val payload = root.optJSONObject("payload")
        when (meta.optString("message_type")) {
            "session_welcome" -> {
                val session = payload?.optJSONObject("session") ?: return
                val seconds = session.optInt("keepalive_timeout_seconds", 0)
                if (seconds > 0) window = seconds * 1000L
                status("EventSub session ready.")
                if (!carry) subscribe(session.optString("id")) else listening(true)
            }
            "session_reconnect" -> {
                val url = payload?.optJSONObject("session")?.optString("reconnect_url").orEmpty()
                status("EventSub moving servers.")
                if (url.isNotEmpty()) connect(url, carry = true)
            }
            "notification" -> {
                val event = payload?.optJSONObject("event") ?: return
                val type = meta.optString("subscription_type")
                if (type == "channel.chat.message") chat(event) else note(type, event)
            }
        }
    }

    private fun subscribe(sessionId: String) {
        try {
            auth = renew(auth)
        } catch (ex: Exception) {
            status(ex.message ?: "EventSub could not refresh the Twitch login.")
            return
        }
        val chat = JSONObject().put("broadcaster_user_id", broadcasterId).put("user_id", auth.userId)
        val room = JSONObject().put("broadcaster_user_id", broadcasterId)
        val heard = subscribeOne(sessionId, "channel.chat.message", "1", chat)
        if (!heard) {
            status("EventSub could not read $channel chat.")
            return
        }
        listening(true)
        var ok = true
        ok = subscribeOne(sessionId, "channel.update", "2", room) && ok
        ok = subscribeOne(sessionId, "stream.online", "1", room) && ok
        ok = subscribeOne(sessionId, "stream.offline", "1", room) && ok
        ok = subscribeOne(sessionId, "channel.chat.clear", "1", chat) && ok
        ok = subscribeOne(sessionId, "channel.chat_settings.update", "1", chat) && ok
        status(if (ok) "EventSub listening to $channel." else "EventSub listening to $channel. Some extras failed.")
    }

    private fun subscribeOne(sessionId: String, type: String, version: String, condition: JSONObject): Boolean = try {
        val body = JSONObject()
            .put("type", type)
            .put("version", version)
            .put("condition", condition)
            .put("transport", JSONObject().put("method", "websocket").put("session_id", sessionId))
        val (code, _, raw) = EventSubAuth.postJson("https://api.twitch.tv/helix/eventsub/subscriptions", auth, body)
        if (code !in 200..299) failed(Exception("EventSub $type failed: $code ${raw.take(200)}"))
        code in 200..299
    } catch (ex: Exception) {
        failed(ex)
        false
    }

    private fun chat(event: JSONObject) {
        val chatter = event.optString("chatter_user_name")
        val message = event.optJSONObject("message")
        val text = message?.optString("text").orEmpty()
        if (chatter.isEmpty() || text.isEmpty()) return
        val bits = event.optJSONObject("cheer")?.optInt("bits", 0) ?: 0
        var shown = if (bits > 0) "$text ($bits bits)" else text
        val from = event.optString("source_broadcaster_user_name")
        if (event.optString("source_broadcaster_user_id").isNotEmpty() && from.isNotEmpty()) shown += " · from $from"
        val reply = event.optJSONObject("reply")
        val parts = JSONArray()
        message?.optJSONArray("fragments")?.let { fragments ->
            for (i in 0 until fragments.length()) {
                val part = fragments.optJSONObject(i) ?: continue
                val partText = part.optString("text")
                val emoteId = part.optJSONObject("emote")?.optString("id").orEmpty()
                if (part.optString("type") == "emote" && emoteId.isNotEmpty()) {
                    parts.put(JSONObject().put("Type", "emote").put("Content", partText).put("Alt", partText)
                        .put("Src", "https://static-cdn.jtvnw.net/emoticons/v2/$emoteId/default/dark/2.0"))
                } else if (partText.isNotEmpty()) {
                    parts.put(JSONObject().put("Type", "text").put("Content", partText))
                }
            }
        }
        if (bits > 0) parts.put(JSONObject().put("Type", "text").put("Content", " ($bits bits)"))
        val badgeList = JSONArray()
        event.optJSONArray("badges")?.let { list ->
            for (i in 0 until list.length()) {
                val badge = list.optJSONObject(i) ?: continue
                val set = badge.optString("set_id")
                val pic = badges[set + "/" + badge.optString("id")] ?: continue
                badgeList.put(JSONObject().put("Src", pic.first).put("Alt", pic.second.ifEmpty { set }))
            }
        }
        line(JSONObject()
            .put("Platform", "twitch")
            .put("Source", "eventsub")
            .put("User", chatter)
            .put("Text", shown)
            .put("Time", YouTubeLive.stamp(Date()))
            .put("ReplyUser", reply?.optString("parent_user_name").orEmpty())
            .put("ReplyText", reply?.optString("parent_message_body").orEmpty())
            .put("NameColor", event.optString("color"))
            .put("Badges", badgeList)
            .put("Parts", parts))
    }

    private fun note(type: String, event: JSONObject) {
        val text = when (type) {
            "channel.update" -> {
                val title = event.optString("title")
                val category = event.optString("category_name")
                when {
                    title.isEmpty() && category.isEmpty() -> ""
                    category.isEmpty() -> "Title is now: $title"
                    title.isEmpty() -> "Category is now: $category"
                    else -> "Title is now: $title · $category"
                }
            }
            "stream.online" -> "Stream is live."
            "stream.offline" -> "Stream is offline."
            "channel.chat.clear" -> "Chat was cleared."
            "channel.chat_settings.update" -> {
                val bits = buildList {
                    if (event.optBoolean("slow_mode")) add("slow mode")
                    if (event.optBoolean("follower_mode")) add("followers only")
                    if (event.optBoolean("subscriber_mode")) add("subscribers only")
                    if (event.optBoolean("emote_mode")) add("emote only")
                }
                if (bits.isEmpty()) "Chat settings changed." else "Chat settings: " + bits.joinToString(", ") + "."
            }
            else -> ""
        }
        if (text.isEmpty()) return
        line(JSONObject()
            .put("Platform", "twitch")
            .put("Source", "eventsub")
            .put("User", "System")
            .put("Text", text)
            .put("Time", YouTubeLive.stamp(Date()))
            .put("Parts", JSONArray().put(JSONObject().put("Type", "text").put("Content", text))))
    }

    private fun loadBadges() {
        readBadges("https://api.twitch.tv/helix/chat/badges/global")
        readBadges("https://api.twitch.tv/helix/chat/badges?broadcaster_id=" + android.net.Uri.encode(broadcasterId))
    }

    private fun readBadges(url: String) {
        try {
            val (ok, doc) = EventSubAuth.get(url, "Bearer " + auth.accessToken, auth.clientId)
            if (!ok) return
            val data = doc.optJSONArray("data") ?: return
            for (i in 0 until data.length()) {
                val set = data.optJSONObject(i) ?: continue
                val setId = set.optString("set_id")
                val versions = set.optJSONArray("versions") ?: continue
                for (j in 0 until versions.length()) {
                    val version = versions.optJSONObject(j) ?: continue
                    val id = version.optString("id")
                    val image = version.optString("image_url_2x").ifEmpty { version.optString("image_url_1x") }
                    if (setId.isEmpty() || id.isEmpty() || image.isEmpty()) continue
                    badges["$setId/$id"] = image to version.optString("title", setId)
                }
            }
        } catch (ex: Exception) {
            failed(ex)
        }
    }
}
