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
                    // Twitch closing the socket is a reconnect, not an error to dump.
                    if (!remoteClosed(t)) failed(Exception(t))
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
        if (!heard.ok) {
            failed(Exception("EventSub channel.chat.message failed: ${heard.status} ${heard.body.take(200)}"))
            status("EventSub could not read $channel chat.")
            return
        }
        listening(true)
        var ok = true
        ok = subscribeOne(sessionId, "channel.update", "2", room).ok && ok
        ok = subscribeOne(sessionId, "stream.online", "1", room).ok && ok
        ok = subscribeOne(sessionId, "stream.offline", "1", room).ok && ok
        ok = subscribeOne(sessionId, "channel.chat.clear", "1", chat).ok && ok
        ok = subscribeOne(sessionId, "channel.chat_settings.update", "1", chat).ok && ok
        ok = subscribeOne(sessionId, "channel.chat.notification", "1", chat).ok && ok
        ok = subscribeOne(sessionId, "channel.chat.message_delete", "1", chat).ok && ok
        ok = subscribeOne(sessionId, "channel.chat.clear_user_messages", "1", chat).ok && ok
        val owner = auth.userId.isNotEmpty() && auth.userId == broadcasterId
        val streamer = subscribeStreamer(sessionId, room, owner)
        status(when {
            streamer == "limited" -> "These feeds need the channel owner or a moderator. Chat and gifts keep running."
            streamer == "on" -> "EventSub listening. Redeems, raids, bits, and the other streamer events are on."
            streamer == "declined" -> "EventSub listening. Some streamer events were declined."
            ok -> "EventSub listening to $channel."
            else -> "EventSub listening to $channel. Some extras failed."
        })
    }

    // Owner-only feeds are attempted. A viewer 403 becomes one notice. It is not logged as a failure, and it is not reported as listening.
    private fun subscribeStreamer(sessionId: String, room: JSONObject, owner: Boolean): String {
        var denied = false
        var declined = false
        var heard = 0
        val follow = JSONObject().put("broadcaster_user_id", broadcasterId).put("moderator_user_id", auth.userId)
        fun take(type: String, version: String, condition: JSONObject) {
            val reply = subscribeOne(sessionId, type, version, condition)
            if (reply.ok) {
                heard++
                return
            }
            if (reply.unknown) return
            if (reply.status == 403 && reply.body.contains("authorization", ignoreCase = true)) {
                denied = true
                if (owner) failed(Exception("EventSub $type failed: ${reply.status} ${reply.body.take(200)}"))
                return
            }
            declined = true
            failed(Exception("EventSub $type failed: ${reply.status} ${reply.body.take(200)}"))
        }
        take("channel.channel_points_custom_reward_redemption.add", "1", room)
        take("channel.channel_points_automatic_reward_redemption.add", "1", room)
        take("channel.cheer", "1", room)
        take("channel.follow", "2", follow)
        take("channel.poll.begin", "1", room)
        take("channel.poll.progress", "1", room)
        take("channel.poll.end", "1", room)
        take("channel.prediction.begin", "1", room)
        take("channel.prediction.progress", "1", room)
        take("channel.prediction.lock", "1", room)
        take("channel.prediction.end", "1", room)
        take("channel.hype_train.begin", "2", room)
        take("channel.hype_train.progress", "2", room)
        take("channel.hype_train.end", "2", room)
        return when {
            denied && !owner -> "limited"
            denied || declined -> "declined"
            heard > 0 -> "on"
            else -> "declined"
        }
    }

    private data class SubReply(val ok: Boolean, val status: Int, val body: String, val unknown: Boolean)

    private fun subscribeOne(sessionId: String, type: String, version: String, condition: JSONObject): SubReply = try {
        val body = JSONObject()
            .put("type", type)
            .put("version", version)
            .put("condition", condition)
            .put("transport", JSONObject().put("method", "websocket").put("session_id", sessionId))
        val (code, _, raw) = EventSubAuth.postJson("https://api.twitch.tv/helix/eventsub/subscriptions", auth, body)
        val unknown = code !in 200..299 && (
            raw.contains("unknown", true) || raw.contains("not supported", true) ||
                raw.contains("unrecognized", true) || raw.contains("invalid version", true)
            )
        SubReply(code in 200..299, code, raw, unknown)
    } catch (ex: Exception) {
        failed(ex)
        SubReply(false, 0, ex.message.orEmpty(), false)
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
        val row = JSONObject()
        val badgeList = JSONArray()
        event.optJSONArray("badges")?.let { list ->
            for (i in 0 until list.length()) {
                val badge = list.optJSONObject(i) ?: continue
                val set = badge.optString("set_id")
                val pic = badges[set + "/" + badge.optString("id")] ?: continue
                badgeList.put(JSONObject().put("Src", pic.first).put("Alt", pic.second.ifEmpty { set }))
            }
        }
        row.put("Platform", "twitch")
            .put("Source", "eventsub")
            .put("User", chatter)
            .put("Text", shown)
            .put("Time", YouTubeLive.stamp(Date()))
            .put("ReplyUser", reply?.optString("parent_user_name").orEmpty())
            .put("ReplyText", reply?.optString("parent_message_body").orEmpty())
            .put("NameColor", event.optString("color"))
            .put("Badges", badgeList)
            .put("Parts", parts)
        if (bits > 0) row.put("Feed", "bits").put("Bits", bits)
        line(row)
    }

    private fun note(type: String, event: JSONObject) {
        if (streamerLine(type, event)) return
        val notice = if (type == "channel.chat.notification") readNotification(event) else null
        var user = "System"
        var feed = "system"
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
            "channel.chat.clear" -> {
                feed = "moderation"
                "Chat was cleared."
            }
            "channel.chat.message_delete" -> {
                feed = "moderation"
                val who = event.optString("target_user_name")
                if (who.isNotEmpty()) user = who
                "A message was removed."
            }
            "channel.chat.clear_user_messages" -> {
                feed = "moderation"
                val who = event.optString("target_user_name")
                if (who.isNotEmpty()) user = who
                if (who.isNotEmpty()) "Messages cleared." else "A user's messages were cleared."
            }
            "channel.chat_settings.update" -> {
                val bits = buildList {
                    if (event.optBoolean("slow_mode")) add("slow mode")
                    if (event.optBoolean("follower_mode")) add("followers only")
                    if (event.optBoolean("subscriber_mode")) add("subscribers only")
                    if (event.optBoolean("emote_mode")) add("emote only")
                }
                if (bits.isEmpty()) "Chat settings changed." else "Chat settings: " + bits.joinToString(", ") + "."
            }
            "channel.chat.notification" -> {
                feed = notice?.feed ?: "system"
                if (notice != null && notice.named && notice.who.isNotEmpty()) user = notice.who
                notice?.text.orEmpty()
            }
            else -> ""
        }
        if (text.isEmpty()) return
        postEvent(user, text, feed, notice?.total ?: 0)
    }

    private fun streamerLine(type: String, event: JSONObject): Boolean {
        when (type) {
            "channel.channel_points_custom_reward_redemption.add" -> postRedeem(event, false)
            "channel.channel_points_automatic_reward_redemption.add" -> postRedeem(event, true)
            "channel.cheer" -> postCheer(event)
            "channel.follow" -> postFollow(event)
            "channel.poll.begin" -> postPoll(event, "Started")
            "channel.poll.progress" -> postPoll(event, "Updated")
            "channel.poll.end" -> postPoll(event, "Ended")
            "channel.prediction.begin" -> postPrediction(event, "Started")
            "channel.prediction.progress" -> postPrediction(event, "Updated")
            "channel.prediction.lock" -> postPrediction(event, "Locked")
            "channel.prediction.end" -> postPrediction(event, "Ended")
            "channel.hype_train.begin" -> postHype(event, "Started")
            "channel.hype_train.progress" -> postHype(event, "Updated")
            "channel.hype_train.end" -> postHype(event, "Ended")
            else -> return false
        }
        return true
    }

    private fun postRedeem(event: JSONObject, automatic: Boolean) {
        var user = event.optString("user_name").ifEmpty { event.optString("user_login") }
        val reward = event.optJSONObject("reward")
        var title = reward?.optString("title").orEmpty()
        if (title.isEmpty()) title = rewardName(reward?.optString("type").orEmpty())
        val cost = reward?.optInt("cost", 0) ?: 0
        if (title.isEmpty()) title = if (automatic) "Automatic reward" else "Reward"
        var input = event.optString("user_input").trim()
        if (input.isEmpty()) input = event.optJSONObject("message")?.optString("text").orEmpty().trim()
        var text = "$title · ${grouped(cost)} points"
        if (input.isNotEmpty()) text += " · $input"
        if (user.isEmpty()) user = "System"
        postEvent(user, text, "redeems", 0)
    }

    private fun postCheer(event: JSONObject) {
        val anon = event.optBoolean("is_anonymous")
        var user = if (anon) "Anonymous" else event.optString("user_name").ifEmpty { event.optString("user_login") }
        if (user.isEmpty()) user = "Anonymous"
        val bits = event.optInt("bits", 0)
        val message = event.optString("message").trim()
        var text = "${grouped(bits)} bits."
        if (message.isNotEmpty()) text += " $message"
        postEvent(user, text, "bits", bits)
    }

    private fun postFollow(event: JSONObject) {
        val user = event.optString("user_name").ifEmpty { event.optString("user_login") }
        if (user.isEmpty()) return
        postEvent(user, "Followed.", "follows", 0)
    }

    private fun postPoll(event: JSONObject, status: String) {
        val title = event.optString("title").ifEmpty { "Poll" }
        var text = "$status."
        val lead = leadingChoice(event)
        if (lead.isNotEmpty()) text += " $lead."
        postEvent(title, text, "polls", 0)
    }

    private fun postPrediction(event: JSONObject, status: String) {
        val title = event.optString("title").ifEmpty { "Prediction" }
        var text = "$status."
        if (status == "Ended") {
            val winner = winningOutcome(event)
            if (winner.isNotEmpty()) text = "Ended. Winner: $winner."
        }
        postEvent(title, text, "predictions", 0)
    }

    private fun postHype(event: JSONObject, status: String) {
        val level = event.optInt("level", 0)
        var text = "$status."
        if (level > 0) text += " Level $level."
        val progress = event.optInt("progress", 0)
        val goal = event.optInt("goal", 0)
        if (progress > 0 || goal > 0) text += " ${grouped(progress)} of ${grouped(goal)}."
        else if (status == "Ended") {
            val total = event.optInt("total", 0)
            if (total > 0) text += " ${grouped(total)}."
        }
        postEvent("Hype Train", text, "hypetrain", 0)
    }

    private fun postEvent(user: String, text: String, feed: String, bits: Int) {
        val row = JSONObject()
            .put("Platform", "twitch")
            .put("Source", "eventsub")
            .put("User", user)
            .put("Text", text)
            .put("Time", YouTubeLive.stamp(Date()))
            .put("Feed", feed)
            .put("Parts", JSONArray().put(JSONObject().put("Type", "text").put("Content", text)))
        if (bits > 0) row.put("Bits", bits)
        line(row)
    }

    private data class NoticeFacts(val text: String, val feed: String, val who: String, val total: Int, val named: Boolean)

    private fun readNotification(event: JSONObject): NoticeFacts {
        val kind = event.optString("notice_type")
        var who = event.optString("chatter_user_name")
        var text = event.optJSONObject("message")?.optString("text").orEmpty()
        var total = 0
        var viewers = 0
        var badgeBits = 0
        if (kind == "raid" || kind == "shared_chat_raid") {
            val raid = event.optJSONObject(if (kind == "shared_chat_raid") "shared_chat_raid" else "raid")
            viewers = raid?.optInt("viewer_count", 0) ?: 0
            val named = raid?.optString("user_name").orEmpty()
            if (named.isNotEmpty()) who = named
        }
        if (kind == "bits_badge_tier" || kind == "shared_chat_bits_badge_tier") {
            val field = if (kind == "shared_chat_bits_badge_tier") "shared_chat_bits_badge_tier" else "bits_badge_tier"
            badgeBits = event.optJSONObject(field)?.optInt("tier", 0) ?: 0
        }
        if (kind == "community_sub_gift" || kind == "shared_chat_community_sub_gift") {
            val field = if (kind == "community_sub_gift") "community_sub_gift" else "shared_chat_community_sub_gift"
            val gift = event.optJSONObject(field)
            val nSubs = gift?.optInt("total", 0) ?: 0
            if (nSubs > 0) total = nSubs
        }
        var line = when (kind) {
            "sub", "shared_chat_sub" -> if (who.isNotEmpty()) "$who subscribed." else "A new subscriber."
            "resub", "shared_chat_resub" -> if (who.isNotEmpty()) "$who resubscribed." else "A resubscriber."
            "sub_gift", "shared_chat_sub_gift" -> if (who.isNotEmpty()) "$who gifted a sub." else "A gift sub."
            "community_sub_gift", "shared_chat_community_sub_gift" -> communityGift(who, total)
            "gift_paid_upgrade", "shared_chat_gift_paid_upgrade" -> if (who.isNotEmpty()) "$who continued a gifted sub." else "A gifted sub continued."
            "raid", "shared_chat_raid" -> if (viewers > 0) "${grouped(viewers)} viewers." else "Raiding."
            else -> if (who.isNotEmpty()) "$who — ${kind.ifEmpty { "notice" }}" else ""
        }
        if (kind == "announcement" || kind == "shared_chat_announcement") {
            if (text.isEmpty()) text = event.optString("system_message").trim()
            line = text.ifEmpty { "Announcement." }
            text = ""
        } else if (kind == "bits_badge_tier" || kind == "shared_chat_bits_badge_tier") {
            line = if (badgeBits > 0) "${grouped(badgeBits)} bit badge." else "Bits badge."
            if (text.isNotEmpty()) line += " $text"
            text = ""
        }
        if (text.isNotEmpty() && line.isNotEmpty()) line += " $text"
        else if (line.isEmpty()) line = text
        val feed = when (kind) {
            "raid", "shared_chat_raid" -> "raids"
            "announcement", "shared_chat_announcement" -> "announcements"
            "bits_badge_tier", "shared_chat_bits_badge_tier" -> "bits"
            else -> "system"
        }
        val named = kind == "announcement" || kind == "shared_chat_announcement" ||
            kind == "raid" || kind == "shared_chat_raid" ||
            kind == "bits_badge_tier" || kind == "shared_chat_bits_badge_tier"
        return NoticeFacts(line, feed, who, total, named)
    }

    private fun communityGift(who: String, total: Int): String {
        val gift = if (total > 0) "gifted $total ${if (total == 1) "sub." else "subs."}" else "gifted subs."
        if (who.isNotEmpty()) return "$who $gift"
        return if (total > 0) "A community gift. $total ${if (total == 1) "sub." else "subs."}" else "A community gift."
    }

    private fun leadingChoice(event: JSONObject): String {
        val choices = event.optJSONArray("choices") ?: return ""
        var best = ""
        var votes = -1
        for (i in 0 until choices.length()) {
            val choice = choices.optJSONObject(i) ?: continue
            val count = choice.optInt("votes", choice.optInt("channel_points", 0))
            if (count > votes) {
                votes = count
                best = choice.optString("title")
            }
        }
        return best
    }

    private fun winningOutcome(event: JSONObject): String {
        val id = event.optString("winning_outcome_id")
        val outcomes = event.optJSONArray("outcomes") ?: return ""
        for (i in 0 until outcomes.length()) {
            val outcome = outcomes.optJSONObject(i) ?: continue
            if (id.isNotEmpty() && outcome.optString("id") == id) return outcome.optString("title")
        }
        return ""
    }

    private fun rewardName(type: String): String = when (type) {
        "send_highlighted_message" -> "Highlighted message"
        "single_message_bypass_sub_mode" -> "Sub-only bypass"
        "random_sub_emote_unlock" -> "Random sub emote"
        "chosen_sub_emote_unlock" -> "Chosen sub emote"
        "chosen_modified_sub_emote_unlock" -> "Modified sub emote"
        "message_effect" -> "Message effect"
        "gigantify_an_emote" -> "Gigantify an emote"
        "celebration" -> "Celebration"
        "" -> ""
        else -> type.replace('_', ' ')
    }

    private fun grouped(n: Int): String = String.format(java.util.Locale.US, "%,d", n)

    private fun remoteClosed(error: Throwable): Boolean {
        var cur: Throwable? = error
        while (cur != null) {
            if (cur is java.io.IOException) return true
            val msg = cur.message.orEmpty()
            if (msg.contains("closed the WebSocket", true) || msg.contains("forcibly closed", true) || msg.contains("Socket closed", true))
                return true
            cur = cur.cause
        }
        return false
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
