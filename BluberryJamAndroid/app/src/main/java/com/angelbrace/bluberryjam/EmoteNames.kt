package com.angelbrace.bluberryjam

import android.os.Handler
import android.os.Looper
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import okhttp3.Request
import org.json.JSONArray
import org.json.JSONObject
import java.io.File

// One channel's emote names. A whole word in chat maps to a picture address.
// Pictures themselves stay on the network; Coil keeps one after it is shown.
object EmoteNames {
    var names by mutableStateOf<Map<String, String>>(emptyMap())
        private set

    private val main = Handler(Looper.getMainLooper())

    fun refresh(folder: File, channelId: String, auth: EventSubAuth): Boolean {
        val id = channelId.trim()
        if (id.isEmpty()) {
            publish(emptyMap())
            return false
        }
        val saved = read(file(folder, id))
        publish(saved)
        val found = LinkedHashMap<String, String>()
        var any = false
        fun take(load: (MutableMap<String, String>) -> Boolean) {
            val piece = LinkedHashMap<String, String>()
            val ok = try {
                load(piece)
            } catch (_: Exception) {
                false
            }
            if (!ok) return
            any = true
            found.putAll(piece)
        }
        take { twitch(auth, "https://api.twitch.tv/helix/chat/emotes/global", it) }
        take { bttv("https://api.betterttv.net/3/cached/emotes/global", global = true, it) }
        take { ffz("https://api.frankerfacez.com/v1/set/global", it) }
        take { seven("https://7tv.io/v3/emote-sets/global", it) }
        take { twitch(auth, "https://api.twitch.tv/helix/chat/emotes?broadcaster_id=" + android.net.Uri.encode(id), it) }
        take { bttv("https://api.betterttv.net/3/cached/users/twitch/" + android.net.Uri.encode(id), global = false, it) }
        take { ffz("https://api.frankerfacez.com/v1/room/id/" + android.net.Uri.encode(id), it) }
        take { seven("https://7tv.io/v3/users/twitch/" + android.net.Uri.encode(id), it) }
        if (!any || found.isEmpty()) return saved.isNotEmpty()
        publish(found)
        write(file(folder, id), found)
        return true
    }

    // Whole words only, and the letters must match. A word that is not an emote stays text.
    fun words(text: String, known: Map<String, String>): List<ChatPart> {
        if (text.isEmpty() || known.isEmpty()) return listOf(ChatPart(content = text))
        val out = ArrayList<ChatPart>()
        val plain = StringBuilder()
        val word = StringBuilder()
        fun flushWord() {
            val token = word.toString()
            word.setLength(0)
            if (token.isEmpty()) return
            val url = known[token]
            if (url == null) {
                plain.append(token)
                return
            }
            if (plain.isNotEmpty()) {
                out.add(ChatPart(content = plain.toString()))
                plain.setLength(0)
            }
            out.add(ChatPart(type = "emote", content = token, src = url, alt = token))
        }
        for (ch in text) {
            if (ch.isWhitespace()) {
                flushWord()
                plain.append(ch)
            } else {
                word.append(ch)
            }
        }
        flushWord()
        if (plain.isNotEmpty()) out.add(ChatPart(content = plain.toString()))
        return out.ifEmpty { listOf(ChatPart(content = text)) }
    }

    private fun publish(map: Map<String, String>) {
        val copy = map.toMap()
        if (Looper.myLooper() == Looper.getMainLooper()) names = copy
        else main.post { names = copy }
    }

    private fun file(folder: File, channelId: String) = File(folder, "emote-names-$channelId.json")

    private fun read(file: File): Map<String, String> {
        if (!file.isFile) return emptyMap()
        return try {
            val json = JSONObject(file.readText())
            buildMap {
                val keys = json.keys()
                while (keys.hasNext()) {
                    val name = keys.next()
                    val url = json.optString(name)
                    if (name.isNotEmpty() && url.startsWith("https://")) put(name, url)
                }
            }
        } catch (_: Exception) {
            emptyMap()
        }
    }

    private fun write(file: File, map: Map<String, String>) {
        try {
            file.parentFile?.mkdirs()
            val json = JSONObject()
            map.forEach { (name, url) -> json.put(name, url) }
            file.writeText(json.toString())
        } catch (_: Exception) {
        }
    }

    private fun twitch(auth: EventSubAuth, url: String, into: MutableMap<String, String>): Boolean {
        val base = if ('?' in url) "$url&first=100" else "$url?first=100"
        var page = base
        var ok = false
        repeat(15) {
            if (page.isEmpty()) return ok
            val (good, doc) = EventSubAuth.get(page, "Bearer " + auth.accessToken, auth.clientId)
            if (!good) return ok
            ok = true
            val data = doc.optJSONArray("data") ?: JSONArray()
            for (i in 0 until data.length()) {
                val item = data.optJSONObject(i) ?: continue
                val name = item.optString("name")
                val id = item.optString("id")
                if (name.isEmpty() || id.isEmpty()) continue
                into[name] = "https://static-cdn.jtvnw.net/emoticons/v2/$id/default/dark/2.0"
            }
            val cursor = doc.optJSONObject("pagination")?.optString("cursor").orEmpty()
            page = if (cursor.isEmpty()) "" else base + "&after=" + android.net.Uri.encode(cursor)
        }
        return ok
    }

    private fun bttv(url: String, global: Boolean, into: MutableMap<String, String>): Boolean {
        val body = fetch(url) ?: return false
        if (global) {
            val list = runCatching { JSONArray(body) }.getOrNull() ?: return false
            takeBttv(list, into)
            return true
        }
        val doc = runCatching { JSONObject(body) }.getOrNull() ?: return false
        takeBttv(doc.optJSONArray("channelEmotes"), into)
        takeBttv(doc.optJSONArray("sharedEmotes"), into)
        return true
    }

    private fun takeBttv(list: JSONArray?, into: MutableMap<String, String>) {
        if (list == null) return
        for (i in 0 until list.length()) {
            val item = list.optJSONObject(i) ?: continue
            val name = item.optString("code")
            val id = item.optString("id")
            if (name.isEmpty() || id.isEmpty()) continue
            into[name] = "https://cdn.betterttv.net/emote/$id/2x"
        }
    }

    private fun ffz(url: String, into: MutableMap<String, String>): Boolean {
        val body = fetch(url) ?: return false
        val doc = runCatching { JSONObject(body) }.getOrNull() ?: return false
        val sets = doc.optJSONObject("sets") ?: return false
        val keys = sets.keys()
        while (keys.hasNext()) {
            val emotes = sets.optJSONObject(keys.next())?.optJSONArray("emoticons") ?: continue
            for (i in 0 until emotes.length()) {
                val emote = emotes.optJSONObject(i) ?: continue
                val name = emote.optString("name")
                val urls = emote.optJSONObject("urls") ?: continue
                val picture = https(urls.optString("2").ifEmpty { urls.optString("1") })
                if (name.isEmpty() || picture.isEmpty()) continue
                into[name] = picture
            }
        }
        return true
    }

    private fun seven(url: String, into: MutableMap<String, String>): Boolean {
        val body = fetch(url) ?: return false
        val doc = runCatching { JSONObject(body) }.getOrNull() ?: return false
        val emotes = doc.optJSONArray("emotes")
            ?: doc.optJSONObject("emote_set")?.optJSONArray("emotes")
            ?: return false
        for (i in 0 until emotes.length()) {
            val emote = emotes.optJSONObject(i) ?: continue
            val data = emote.optJSONObject("data")
            val name = emote.optString("name").ifEmpty { data?.optString("name").orEmpty() }
            val host = data?.optJSONObject("host") ?: continue
            val file = sevenFile(host)
            val root = https(host.optString("url"))
            if (name.isEmpty() || file.isEmpty() || root.isEmpty()) continue
            into[name] = root.trimEnd('/') + "/" + file
        }
        return true
    }

    private fun sevenFile(host: JSONObject): String {
        val files = host.optJSONArray("files") ?: return ""
        var gif = ""
        var png = ""
        var webp = ""
        for (i in 0 until files.length()) {
            val name = files.optJSONObject(i)?.optString("name").orEmpty()
            when {
                name.equals("2x.gif", ignoreCase = true) -> gif = name
                name.equals("2x.png", ignoreCase = true) -> png = name
                name.equals("2x.webp", ignoreCase = true) -> webp = name
            }
        }
        return gif.ifEmpty { png }.ifEmpty { webp }
    }

    private fun https(url: String): String {
        val text = url.trim()
        return when {
            text.startsWith("//") -> "https:$text"
            text.startsWith("https://") -> text
            else -> ""
        }
    }

    private fun fetch(url: String): String? {
        EventSubAuth.http.newCall(Request.Builder().url(url).build()).execute().use { resp ->
            if (!resp.isSuccessful) return null
            return resp.body?.string()?.takeIf { it.isNotBlank() }
        }
    }
}
