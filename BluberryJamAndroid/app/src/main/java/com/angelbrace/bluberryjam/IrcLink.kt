package com.angelbrace.bluberryjam

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.os.Build
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import androidx.core.app.NotificationCompat
import androidx.core.content.ContextCompat
import org.json.JSONObject
import java.io.BufferedReader
import java.io.BufferedWriter
import java.io.File
import java.io.InputStreamReader
import java.io.OutputStreamWriter
import java.net.HttpURLConnection
import java.net.URL
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicInteger
import javax.net.ssl.SSLSocket
import javax.net.ssl.SSLSocketFactory

object IrcHub {
    private val main = Handler(Looper.getMainLooper())
    private val alive = AtomicBoolean(false)
    private val generation = AtomicInteger()
    private val gate = Any()
    @Volatile private var writer: BufferedWriter? = null
    @Volatile private var socket: SSLSocket? = null
    @Volatile private var channel = ""
    @Volatile var login: String = ""
    @Volatile var ready: Boolean = false
    var onLines: ((List<Pair<String, String>>) -> Unit)? = null
    var onNicks: ((List<NickLine>) -> Unit)? = null
    var onStatus: ((String) -> Unit)? = null
    var onSignedIn: ((String) -> Unit)? = null
    private val room = IrcRoom()
    private val pendingChat = mutableListOf<Pair<String, String>>()
    private val flushGate = Any()
    private var nicksDirty = false
    private var flushPosted = false
    @Volatile private var namesSettled = false

    fun savedLogin(context: Context): String {
        val cred = read(context) ?: return ""
        login = cred.login
        main.post { onSignedIn?.invoke(cred.login) }
        return cred.login
    }

    fun signIn(context: Context, rawToken: String, channelName: String) {
        val token = rawToken.trim().removePrefix("oauth:").trim()
        if (token.isEmpty()) {
            status("Paste the IRC sign-in from the Windows app.")
            return
        }
        Thread {
            try {
                val who = validate(token)
                write(context, token, who)
                login = who
                main.post { onSignedIn?.invoke(who) }
                status("Signed in as $who.")
                connect(context, who, token, channelName)
            } catch (_: Exception) {
                status("Twitch did not accept that sign-in.")
            }
        }.start()
    }

    fun connectSaved(context: Context, channelName: String) {
        val cred = read(context) ?: return
        if (cred.token.isEmpty() || cred.login.isEmpty()) return
        login = cred.login
        connect(context, cred.login, cred.token, channelName)
    }

    fun join(context: Context, channelName: String) {
        val next = cleanChannel(channelName)
        if (next.isEmpty() || next.equals(channel, ignoreCase = true)) return
        val previous = channel
        channel = next
        if (!ready) {
            connectSaved(context, next)
            return
        }
        sendRaw(if (previous.isEmpty()) "JOIN #$next" else "PART #$previous\r\nJOIN #$next")
        status("IRC joined #$next.")
    }

    fun send(text: String) {
        val room = channel
        val body = text.trim()
        if (!ready || room.isEmpty() || body.isEmpty()) {
            status(if (login.isEmpty()) "Sign in to IRC in Setup." else "Choose a Twitch channel first.")
            return
        }
        sendRaw("PRIVMSG #$room :$body")
    }

    fun disconnect(context: Context) {
        dropSocket()
        context.stopService(Intent(context, IrcService::class.java))
    }

    private fun dropSocket() {
        generation.incrementAndGet()
        alive.set(false)
        ready = false
        namesSettled = false
        room.clear()
        synchronized(flushGate) {
            pendingChat.clear()
            nicksDirty = true
        }
        closeSocket()
        scheduleFlush()
    }

    private fun connect(context: Context, who: String, token: String, channelName: String) {
        val room = cleanChannel(channelName)
        if (room.isEmpty()) {
            status("Signed in as $who. Choose a Twitch channel to join.")
            return
        }
        dropSocket()
        val gen = generation.incrementAndGet()
        channel = room
        alive.set(true)
        val notices = Build.VERSION.SDK_INT < 33 ||
            ContextCompat.checkSelfPermission(context, android.Manifest.permission.POST_NOTIFICATIONS) ==
            android.content.pm.PackageManager.PERMISSION_GRANTED
        if (notices) {
            ContextCompat.startForegroundService(context, Intent(context, IrcService::class.java))
        } else {
            status("Allow notices so IRC can stay connected.")
        }
        Thread {
            try {
                val ssl = (SSLSocketFactory.getDefault().createSocket("irc.chat.twitch.tv", 6697) as SSLSocket)
                ssl.startHandshake()
                val out = BufferedWriter(OutputStreamWriter(ssl.outputStream, Charsets.UTF_8))
                synchronized(gate) {
                    socket = ssl
                    writer = out
                }
                writeLine(out, "CAP REQ :twitch.tv/membership twitch.tv/tags twitch.tv/commands")
                writeLine(out, "PASS oauth:$token")
                writeLine(out, "NICK $who")
                val reader = BufferedReader(InputStreamReader(ssl.inputStream, Charsets.UTF_8))
                var joined = false
                while (alive.get() && generation.get() == gen) {
                    val raw = reader.readLine() ?: break
                    val line = parse(raw)
                    if (line.command.equals("PING", ignoreCase = true)) {
                        writeLine(out, "PONG :${line.trailing}")
                        continue
                    }
                    if (line.command == "001" && !joined) {
                        joined = true
                        ready = true
                        writeLine(out, "JOIN #$room")
                        status("IRC joined #$room.")
                        continue
                    }
                    if (line.command.equals("RECONNECT", ignoreCase = true)) break
                    if (isAuthFailure(line)) {
                        status("Twitch refused the IRC sign-in.")
                        break
                    }
                    handle(line)
                }
            } catch (_: Exception) {
                if (alive.get()) status("IRC disconnected.")
            } finally {
                if (generation.get() == gen) {
                    ready = false
                    alive.set(false)
                    closeSocket()
                }
            }
        }.start()
    }

    private fun handle(line: IrcWire) {
        when {
            line.command.equals("PRIVMSG", ignoreCase = true) -> {
                if (!forRoom(line)) return
                val said = line.trailing
                val shown = line.tag("display-name").ifBlank { line.nick }
                val login = line.nick.ifBlank { shown }
                if (shown.isBlank() || said.isBlank()) return
                if (room.spoke(login, shown, badges(line))) noteNicks()
                noteChat(shown, said)
            }
            line.command.equals("JOIN", ignoreCase = true) -> {
                if (!forRoom(line)) return
                val shown = line.tag("display-name").ifBlank { line.nick }
                if (room.arrive(line.nick, shown, badges(line), namesSettled)) noteNicks()
            }
            line.command.equals("PART", ignoreCase = true) -> {
                if (!forRoom(line)) return
                if (room.leave(line.nick)) noteNicks()
            }
            line.command == "353" -> {
                if (!forRoom(line)) return
                var changed = false
                for (token in line.trailing.split(' ')) {
                    if (token.isEmpty()) continue
                    val name = token.trimStart('@', '+', '~', '&', '%', '!')
                    if (name.isEmpty()) continue
                    val marks = if (token.startsWith("@")) listOf("moderator") else emptyList()
                    if (room.arrive(name, name, marks, late = false)) changed = true
                }
                if (changed) noteNicks()
            }
            line.command == "366" -> {
                namesSettled = true
                noteNicks()
            }
            line.command.equals("USERSTATE", ignoreCase = true) -> {
                val shown = line.tag("display-name").ifBlank { login }
                if (shown.isBlank()) return
                if (room.spoke(login.ifBlank { shown }, shown, badges(line))) noteNicks()
            }
        }
    }

    private fun forRoom(line: IrcWire): Boolean {
        val roomName = channel
        if (roomName.isEmpty()) return false
        val named = line.args.firstOrNull { it.startsWith("#") }?.trimStart('#') ?: return true
        return named.equals(roomName, ignoreCase = true)
    }

    private fun badges(line: IrcWire): List<String> {
        return line.tag("badges").split(',').map { it.trim() }.filter { it.isNotEmpty() }
    }

    private fun noteChat(nick: String, text: String) {
        synchronized(flushGate) {
            pendingChat.add(nick to text)
            scheduleFlushLocked()
        }
    }

    private fun noteNicks() {
        synchronized(flushGate) {
            nicksDirty = true
            scheduleFlushLocked()
        }
    }

    private fun scheduleFlush() {
        synchronized(flushGate) { scheduleFlushLocked() }
    }

    private fun scheduleFlushLocked() {
        if (flushPosted) return
        flushPosted = true
        main.post { flushHub() }
    }

    private fun flushHub() {
        val chats: List<Pair<String, String>>
        val publish: Boolean
        synchronized(flushGate) {
            chats = pendingChat.toList()
            pendingChat.clear()
            publish = nicksDirty
            nicksDirty = false
            flushPosted = false
        }
        if (chats.isNotEmpty()) onLines?.invoke(chats)
        if (publish) onNicks?.invoke(room.lines(channel))
    }

    private fun sendRaw(command: String) {
        val out = writer ?: return
        try {
            command.split("\r\n").forEach { writeLine(out, it) }
        } catch (_: Exception) {
            status("The line was not sent.")
        }
    }

    private fun writeLine(out: BufferedWriter, command: String) {
        synchronized(gate) {
            out.write(command)
            out.write("\r\n")
            out.flush()
        }
    }

    private fun closeSocket() {
        synchronized(gate) {
            runCatching { writer?.close() }
            runCatching { socket?.close() }
            writer = null
            socket = null
        }
    }

    private fun status(text: String) {
        main.post { onStatus?.invoke(text) }
    }

    private fun cleanChannel(name: String) = name.trim().trimStart('#').lowercase()

    private fun isAuthFailure(line: IrcWire): Boolean {
        return line.command.equals("NOTICE", ignoreCase = true) &&
            line.trailing.contains("authentication failed", ignoreCase = true)
    }

    private fun validate(token: String): String {
        val conn = (URL("https://id.twitch.tv/oauth2/validate").openConnection() as HttpURLConnection).apply {
            requestMethod = "GET"
            setRequestProperty("Authorization", "OAuth $token")
            connectTimeout = 15000
            readTimeout = 15000
        }
        try {
            val code = conn.responseCode
            val body = (if (code in 200..299) conn.inputStream else conn.errorStream)?.bufferedReader()?.use { it.readText() }.orEmpty()
            if (code !in 200..299) throw IllegalStateException("refused")
            val who = JSONObject(body).optString("login")
            if (who.isBlank()) throw IllegalStateException("refused")
            return who
        } finally {
            conn.disconnect()
        }
    }

    private fun authFile(context: Context) = File(context.filesDir, "irc-auth.json")

    private fun read(context: Context): IrcSecret? {
        return try {
            val file = authFile(context)
            if (!file.exists()) return null
            val json = JSONObject(file.readText())
            val token = json.optString("AccessToken")
            val who = json.optString("Login")
            if (token.isBlank() || who.isBlank()) null else IrcSecret(token, who)
        } catch (_: Exception) {
            null
        }
    }

    private fun write(context: Context, token: String, who: String) {
        authFile(context).writeText(JSONObject().put("AccessToken", token).put("Login", who).toString())
    }

    private fun parse(raw: String): IrcWire {
        var rest = raw
        val tags = linkedMapOf<String, String>()
        if (rest.startsWith("@")) {
            val cut = rest.indexOf(' ')
            val blob = if (cut < 0) rest.drop(1) else rest.substring(1, cut)
            rest = if (cut < 0) "" else rest.substring(cut + 1)
            blob.split(';').forEach { pair ->
                val eq = pair.indexOf('=')
                if (eq > 0) tags[pair.substring(0, eq)] = pair.substring(eq + 1)
            }
        }
        var nick = ""
        if (rest.startsWith(":")) {
            val cut = rest.indexOf(' ')
            val prefix = if (cut < 0) rest.drop(1) else rest.substring(1, cut)
            rest = if (cut < 0) "" else rest.substring(cut + 1)
            nick = prefix.substringBefore('!')
        }
        val bang = rest.indexOf(" :")
        val head = if (bang < 0) rest else rest.substring(0, bang)
        val trailing = if (bang < 0) "" else rest.substring(bang + 2)
        val parts = head.split(' ').filter { it.isNotEmpty() }
        return IrcWire(parts.firstOrNull().orEmpty(), nick, trailing, tags, parts.drop(1))
    }

    private data class IrcSecret(val token: String, val login: String)
    private data class IrcWire(
        val command: String,
        val nick: String,
        val trailing: String,
        val tags: Map<String, String>,
        val args: List<String>
    ) {
        fun tag(name: String) = tags[name].orEmpty()
    }
}

class IrcService : Service() {
    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        val manager = getSystemService(NotificationManager::class.java)
        if (Build.VERSION.SDK_INT >= 26) {
            manager.createNotificationChannel(
                NotificationChannel("bluberryjam-irc", "Chat", NotificationManager.IMPORTANCE_LOW)
            )
        }
        val note: Notification = NotificationCompat.Builder(this, "bluberryjam-irc")
            .setSmallIcon(android.R.drawable.stat_notify_chat)
            .setContentTitle("BluberryJam is in chat")
            .setOngoing(true)
            .build()
        if (Build.VERSION.SDK_INT >= 29) {
            startForeground(7, note, ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC)
        } else {
            startForeground(7, note)
        }
        return START_NOT_STICKY
    }
}
