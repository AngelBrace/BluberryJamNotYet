package com.angelbrace.bluberryjam

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.setValue
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.text.SimpleDateFormat
import java.util.Locale

data class ChatterNoteRecord(
    var key: String = "",
    var platform: String = "",
    var nick: String = "",
    var text: String = "",
    var timeZoneId: String = "",
    var friend: Boolean = false,
    var nice: Boolean = false,
    var naughty: Boolean = false,
    var alsoKnown: List<String> = emptyList(),
    var nameColor: String = "",
    var subYears: String = "",
    var lastSeen: String = "",
    var firstSeen: String = ""
)

class ChatterNotes(private val file: File) {
    private val byKey = linkedMapOf<String, ChatterNoteRecord>()
    private var dirty = false
    var revision by mutableIntStateOf(0)
        private set

    fun load() {
        byKey.clear()
        if (!file.exists()) return
        runCatching {
            val array = JSONArray(file.readText())
            for (i in 0 until array.length()) {
                val json = array.optJSONObject(i) ?: continue
                val note = readOne(json)
                if (note.nick.isBlank()) continue
                if (note.key.isBlank()) note.key = keyFor(note.platform, note.nick)
                byKey[note.key] = note
            }
        }
        revision++
    }

    fun save() {
        runCatching {
            file.parentFile?.mkdirs()
            val array = JSONArray()
            byKey.values.forEach { array.put(writeOne(it)) }
            file.writeText(array.toString(2))
            dirty = false
            revision++
        }
    }

    fun remember(msg: ChatMessage) {
        val nick = clean(msg.user)
        if (nick.isEmpty() || isBot(nick)) return
        val platform = msg.platform.trim().lowercase().ifEmpty { "twitch" }
        val key = keyFor(platform, nick)
        val created = !byKey.containsKey(key)
        val note = byKey.getOrPut(key) {
            val now = stampNow()
            ChatterNoteRecord(key = key, platform = platform, nick = nick, firstSeen = now, lastSeen = now)
        }
        if (created) dirty = true
        var changed = false
        note.lastSeen = stampNow()
        if (note.firstSeen.isEmpty()) note.firstSeen = note.lastSeen
        if (msg.nameColor.isNotBlank() && msg.nameColor != note.nameColor) {
            note.nameColor = msg.nameColor
            changed = true
        }
        if (msg.subYears.isNotBlank() && msg.subYears != note.subYears) {
            note.subYears = msg.subYears
            changed = true
        }
        if (changed) {
            dirty = true
            revision++
        }
    }

    fun flush() {
        if (dirty) save()
        else return
        dirty = false
    }

    fun forNick(nick: String, platform: String = ""): ChatterNoteRecord {
        val who = clean(nick)
        val found = find(who, platform)
        return found ?: ChatterNoteRecord(nick = who, platform = platform.ifEmpty { "twitch" })
    }

    fun summary(nick: String): String = detail(forNick(nick))

    fun text(nick: String): String = forNick(nick).text.trim()

    fun hasMark(nick: String): Boolean {
        val note = forNick(nick)
        return note.text.isNotBlank() || note.friend || note.nice || note.naughty
    }

    fun write(
        nick: String,
        platform: String,
        text: String,
        friend: Boolean,
        nice: Boolean,
        naughty: Boolean,
        alsoRaw: String
    ): Boolean {
        val who = clean(nick)
        if (who.isEmpty()) return false
        val platformKey = platform.trim().lowercase().ifEmpty { "twitch" }
        val also = parseAlso(alsoRaw, who)
        val key = keyFor(platformKey, who)
        val existing = byKey[key]
        val zone = existing?.timeZoneId ?: ""
        val blank = text.isBlank() && !friend && !nice && !naughty && also.isEmpty() && zone.isBlank()
        if (blank) {
            if (byKey.remove(key) != null) save()
            return true
        }
        val note = existing ?: byKey.getOrPut(key) {
            val now = stampNow()
            ChatterNoteRecord(key = key, platform = platformKey, nick = who, firstSeen = now, lastSeen = now)
        }
        note.text = text.trim()
        note.friend = friend
        note.nice = nice
        note.naughty = naughty
        note.alsoKnown = also
        note.lastSeen = stampNow()
        save()
        return true
    }

    fun listedAlso(nick: String): List<String> {
        val who = clean(nick)
        val names = linkedSetOf<String>()
        findAll(who).forEach { note ->
            names.addAll(note.alsoKnown.map { clean(it) }.filter { it.isNotEmpty() && !it.equals(who, true) })
        }
        return names.toList()
    }

    fun others(nick: String): List<String> {
        val who = clean(nick)
        val names = linkedSetOf<String>()
        names.addAll(listedAlso(who))
        findAll(who).forEach { note ->
            if (!note.nick.equals(who, true)) names.add(note.nick)
        }
        return names.filter { !it.equals(who, true) }
    }

    fun primary(platform: String, nick: String): String {
        val who = clean(nick)
        for (note in findAll(who)) {
            if (!note.nick.equals(who, true) && note.alsoKnown.any { it.equals(who, true) }) return note.nick
        }
        return who
    }

    private fun findAll(nick: String): List<ChatterNoteRecord> =
        byKey.values.filter { it.nick.equals(nick, true) || it.alsoKnown.any { a -> a.equals(nick, true) } }

    private fun find(nick: String, platform: String): ChatterNoteRecord? {
        if (nick.isEmpty()) return null
        val plat = platform.trim().lowercase()
        if (plat.isNotEmpty()) byKey[keyFor(plat, nick)]?.let { return it }
        return findAll(nick).firstOrNull()
    }

    private fun detail(note: ChatterNoteRecord): String {
        val bits = mutableListOf<String>()
        if (note.platform.isNotEmpty()) bits.add(if (note.platform == "youtube") "YouTube" else "Twitch")
        if (note.subYears.isNotEmpty()) bits.add(note.subYears)
        if (note.friend) bits.add("Friend")
        if (note.nice) bits.add("Nice")
        if (note.naughty) bits.add("Naughty")
        if (note.alsoKnown.isNotEmpty()) bits.add("Also " + note.alsoKnown.joinToString(" ") { "@$it" })
        if (note.lastSeen.isNotEmpty()) bits.add(note.lastSeen)
        return bits.joinToString(" · ")
    }

    companion object {
        private val stamp = SimpleDateFormat("yyyy-MM-dd HH:mm:ss", Locale.US)

        fun parseAlso(text: String, self: String): List<String> {
            val seen = mutableSetOf<String>()
            val out = mutableListOf<String>()
            Regex("@([A-Za-z0-9_]{1,25})").findAll(text).forEach {
                val n = clean(it.groupValues[1])
                if (n.isEmpty() || n.equals(self, true)) return@forEach
                if (seen.add(n.lowercase())) out.add(n)
            }
            return out
        }

        fun clean(raw: String): String = raw.trim().trimStart('@')

        fun keyFor(platform: String, nick: String): String {
            val plat = platform.trim().lowercase()
            val who = clean(nick).lowercase()
            return if (plat.isEmpty()) who else "$plat\u001f$who"
        }

        private fun isBot(nick: String): Boolean =
            nick.equals("System", true) || nick.equals("StreamElements", true) || nick.equals("BluberryJam", true)

        private fun stampNow(): String = stamp.format(java.util.Date())

        private fun readOne(json: JSONObject): ChatterNoteRecord {
            fun field(vararg names: String): String {
                names.forEach { if (json.has(it)) return json.optString(it) }
                return ""
            }
            val also = mutableListOf<String>()
            val raw = json.optJSONArray("AlsoKnown") ?: json.optJSONArray("alsoKnown")
            if (raw != null) {
                for (i in 0 until raw.length()) also.add(clean(raw.optString(i)))
            }
            return ChatterNoteRecord(
                key = field("Key", "key"),
                platform = field("Platform", "platform"),
                nick = clean(field("Nick", "nick")),
                text = field("Text", "text"),
                timeZoneId = field("TimeZoneId", "timeZoneId"),
                friend = json.optBoolean("Friend", json.optBoolean("friend")),
                nice = json.optBoolean("Nice", json.optBoolean("nice")),
                naughty = json.optBoolean("Naughty", json.optBoolean("naughty")),
                alsoKnown = also,
                nameColor = field("NameColor", "nameColor"),
                subYears = field("SubYears", "subYears"),
                lastSeen = field("LastSeen", "lastSeen"),
                firstSeen = field("FirstSeen", "firstSeen")
            )
        }

        private fun writeOne(note: ChatterNoteRecord): JSONObject {
            val also = JSONArray()
            note.alsoKnown.forEach { also.put(it) }
            return JSONObject()
                .put("Key", note.key)
                .put("Platform", note.platform)
                .put("Nick", note.nick)
                .put("Text", note.text)
                .put("TimeZoneId", note.timeZoneId)
                .put("Friend", note.friend)
                .put("Nice", note.nice)
                .put("Naughty", note.naughty)
                .put("AlsoKnown", also)
                .put("NameColor", note.nameColor)
                .put("SubYears", note.subYears)
                .put("LastSeen", note.lastSeen)
                .put("FirstSeen", note.firstSeen)
        }
    }
}
