package com.angelbrace.bluberryjam

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.setValue
import org.json.JSONObject
import java.io.File
import java.text.SimpleDateFormat
import java.util.Calendar
import java.util.Locale

// The phone's ForgetMeNot: one color per chatter, per platform, for one stream session.
class BluberryBoard {
    companion object {
        const val GREEN = "green"
        const val BLUE = "blue"
        const val MAGENTA = "magenta"
        const val GREY = "grey"

        const val DEFAULT_HELLO = "blu9Hii, blu9Hihi, BLUHihi, hello, hi, sup, wb, airaciHi, allyooAhii, annaja7Hi, antony128Hi, averyjeanHi, baftyHi, bugcat1Hi, elisHiii, emberp10Hi, fireda7Hi, hextirHII, HiHand, hinovaWave, indiag1Hii, indiag1Hiiiiii, jennazraelHi, jenseHi2u, joanne9Hi, knatHi, loditoHi, lovlie1Hii, luaHi5, lyxxaHih, missgHI, nkoHi, normin2HI, nurser2NurseGHOSTHIIII, pcnetHI, r3neexHI, redder6HI, roboxpHi, rynxHi, seecatHiya, senpai121Hi, sherry59HI3, sotchiHi, soviHii, squchaPHi, superr32Hi, telishHI, tschezHi, VoHiYo"
        const val DEFAULT_GOODBYE = "blu9Byee, blu9Byebye, BLUByes, byes, bye, goodbye, goodnight, night, niters, 2020ByeGuys, airaciBye, badgecolByee, element37ByeByeNow, peepoBye, shanaDeadpoolByeByeDance, tschezBye"
        const val DEFAULT_GIFT = "Thank you @nick for the gift subs! blu9Hii"

        private const val QUIET_MS = 15 * 60_000L
        private const val DAY_HOUR = 7
        private const val SAVE_EVERY_MS = 60_000L

        private val bots = setOf(
            "system", "streamelements", "streamlabs", "soundalerts", "nightbot", "fossabot", "moobot", "kappa",
            "bluberryjam", "duochat"
        )

        fun isChatter(name: String): Boolean {
            val nick = name.trim().trimStart('@')
            return nick.isNotEmpty() && nick.lowercase() !in bots
        }

        fun next(state: String): String = when (state) {
            GREEN -> BLUE
            BLUE -> MAGENTA
            MAGENTA -> GREY
            GREY -> GREEN
            else -> BLUE
        }

        fun label(state: String): String = when (state) {
            GREEN -> "Green - here"
            BLUE -> "Blue - greeted"
            MAGENTA -> "Magenta - parted"
            GREY -> "Grey - not tracked"
            else -> "not seen yet"
        }

        fun fillGift(template: String, nick: String): String {
            val name = nick.trim().trimStart('@')
            val line = template.replace(Regex("@nickname\\b|@nick\\b", RegexOption.IGNORE_CASE), "@$name")
            return line.split(' ').filter { it.isNotEmpty() }.joinToString(" ")
        }

        private fun words(raw: String, fallback: String): Set<String> {
            val source = raw.ifBlank { fallback }
            val set = source.split(',').map { it.trim().lowercase() }.filter { it.isNotEmpty() }.toSet()
            return set.ifEmpty { fallback.split(',').map { it.trim().lowercase() }.filter { it.isNotEmpty() }.toSet() }
        }
    }

    val states = mutableStateMapOf<String, String>()
    var revision by mutableIntStateOf(0)
        private set
    private var file: File? = null
    private var helloWords = words(DEFAULT_HELLO, DEFAULT_HELLO)
    private var goodbyeWords = words(DEFAULT_GOODBYE, DEFAULT_GOODBYE)
    private var lastChat = 0L
    private var savedAt = 0L

    // The session runs from `start` until 7 AM, or until 15 minutes after the stream ends if it is still live at 7.
    var start = 0L
        private set
    private var endedAt = 0L
    private var live: Boolean? = null
    var chatterNotes: ChatterNotes? = null

    fun stateOf(platform: String, nick: String): String {
        revision
        return states[key(platform, nick)].orEmpty()
    }

    private fun touch() {
        revision++
    }

    private fun isMe(user: String, me: List<String>): Boolean =
        me.any { who -> user.equals(who.trim(), ignoreCase = true) }

    fun setWords(hello: String, goodbye: String) {
        helloWords = words(hello, DEFAULT_HELLO)
        goodbyeWords = words(goodbye, DEFAULT_GOODBYE)
    }

    fun load(target: File) {
        file = target
        states.clear()
        runCatching {
            if (!target.exists()) return@runCatching
            val json = JSONObject(target.readText())
            lastChat = json.optLong("LastChat")
            start = json.optLong("Start")
            endedAt = json.optLong("Ended")
            val saved = json.optJSONObject("States") ?: return@runCatching
            saved.keys().forEach { name ->
                val state = saved.optString(name)
                if (state in setOf(GREEN, BLUE, MAGENTA, GREY)) states[name] = state
            }
        }
        if (start == 0L) start = dayStart(System.currentTimeMillis())
    }

    // live is null when the stream could not be checked. Returns a line for the status bar when something changed.
    fun tick(isLive: Boolean?, now: Long = System.currentTimeMillis()): String? {
        val was = live
        if (isLive != null) live = isLive
        var said: String? = null
        if (isLive == true && endedAt > 0) {
            endedAt = 0
            save()
            said = "The stream is live again. Berries stay."
        } else if (isLive == false && endedAt == 0L && (was == true || (was == null && states.isNotEmpty()))) {
            endedAt = now
            save()
            said = "The stream ended. Berries clear in 15 minutes."
        }
        if (endedAt > 0 && now - endedAt >= QUIET_MS) {
            reset(now)
            return "The stream ended 15 minutes ago. Berries were cleared."
        }
        val day = dayStart(now)
        if (start < day && endedAt == 0L && !streaming(now)) {
            reset(day)
            return "It is past 7 AM. Berries start fresh for the day."
        }
        return said
    }

    private fun streaming(now: Long) = live ?: (now - lastChat < QUIET_MS)

    private fun reset(from: Long) {
        states.clear()
        start = from
        endedAt = 0
        touch()
        save()
    }

    // Everyone who speaks arrives Green. My own lines greet or part each @nick in them.
    fun heard(lines: List<ChatMessage>, me: List<String>) {
        val now = System.currentTimeMillis()
        var changed = false
        lastChat = now
        for (msg in lines) changed = note(msg, me) || changed
        if (changed) touch()
        if (changed || now - savedAt > SAVE_EVERY_MS) save()
    }

    // Replays the log in time order. Later hello or goodbye lines set the final color for each nick.
    fun rebuild(lines: List<ChatMessage>, me: List<String>): Int {
        val manualGrey = states.filterValues { it == GREY }.keys.toSet()
        val format = SimpleDateFormat("yyyy-MM-dd HH:mm:ss", Locale.US)
        states.clear()
        val ordered = lines.sortedWith(
            compareBy(
                { msg -> runCatching { format.parse(msg.time)?.time }.getOrNull() ?: Long.MAX_VALUE },
                { it.id }
            )
        )
        for (msg in ordered) {
            val at = runCatching { format.parse(msg.time)?.time }.getOrNull()
            if (at != null && at < start) continue
            note(msg, me)
            if (at != null && at > lastChat) lastChat = at
        }
        manualGrey.forEach { states[it] = GREY }
        touch()
        save()
        return states.size
    }

    fun clear() {
        reset(System.currentTimeMillis())
    }

    private fun dayStart(now: Long): Long {
        val clock = Calendar.getInstance().apply {
            timeInMillis = now
            set(Calendar.HOUR_OF_DAY, DAY_HOUR)
            set(Calendar.MINUTE, 0)
            set(Calendar.SECOND, 0)
            set(Calendar.MILLISECOND, 0)
        }
        if (clock.timeInMillis > now) clock.add(Calendar.DAY_OF_MONTH, -1)
        return clock.timeInMillis
    }

    private fun note(msg: ChatMessage, me: List<String>): Boolean {
        val user = msg.user.trim()
        if (!isChatter(user)) return false
        if (me.isNotEmpty() && (isMe(user, me) || isMe(msg.login, me))) {
            return said(msg.platform, greetingText(msg), msg.replyUser, me, write = false)
        }
        val berry = key(msg.platform, user)
        if (berry in states) return false
        inheritColor(msg.platform, user)?.let {
            states[berry] = it
            touch()
            return true
        }
        states[berry] = GREEN
        touch()
        return true
    }

    private fun inheritColor(platform: String, nick: String): String? {
        val notes = chatterNotes ?: return null
        val names = linkedSetOf(notes.primary(platform, nick))
        names.addAll(notes.others(nick))
        for (name in names) {
            val state = states[key(platform, name)] ?: continue
            if (state == BLUE || state == MAGENTA) return state
        }
        return null
    }

    private fun mirrorAliases(platform: String, nick: String, state: String) {
        val notes = chatterNotes ?: return
        if (state != BLUE && state != MAGENTA) return
        for (other in notes.others(nick)) {
            val berry = key(platform, other)
            if (states[berry] == GREY) continue
            if (states[berry] == state) continue
            states[berry] = state
        }
    }

    private fun greetingText(msg: ChatMessage): String {
        val body = plainBody(msg).trim()
        val text = msg.text.trim()
        if (text.isEmpty() || body.contains(text, ignoreCase = true)) return body
        return if (body.isEmpty()) text else "$body $text"
    }

    fun said(platform: String, text: String, replyUser: String = "", me: List<String> = emptyList(), write: Boolean = true): Boolean {
        val words = text.split(Regex("[^A-Za-z0-9_]+")).filter { it.isNotEmpty() }.map { it.lowercase() }
        val state = when {
            words.any { it in goodbyeWords } -> MAGENTA
            words.any { it in helloWords } -> BLUE
            else -> return false
        }
        val nicks = linkedSetOf<String>()
        Regex("@([A-Za-z0-9_]{2,25})").findAll(text).forEach { nicks.add(it.groupValues[1]) }
        if (replyUser.isNotBlank()) nicks.add(replyUser.trim().trimStart('@'))
        var changed = false
        for (nick in nicks) {
            if (!isChatter(nick) || isMe(nick, me)) continue
            val berry = key(platform, nick)
            if (states[berry] == GREY) continue
            if (states[berry] == state) continue
            states[berry] = state
            mirrorAliases(platform, nick, state)
            changed = true
        }
        if (changed) {
            touch()
            if (write) save()
        }
        return changed
    }

    fun tap(platform: String, nick: String): String {
        val berry = key(platform, nick)
        val state = next(states[berry].orEmpty())
        states[berry] = state
        mirrorAliases(platform, nick, state)
        touch()
        save()
        return state
    }

    fun setColor(platform: String, nick: String, state: String) {
        val next = state.trim().lowercase()
        if (next !in setOf(GREEN, BLUE, MAGENTA, GREY)) return
        val berry = key(platform, nick)
        if (states[berry] == next) return
        states[berry] = next
        mirrorAliases(platform, nick, next)
        touch()
        save()
    }

    private fun key(platform: String, nick: String) =
        platform.trim().lowercase() + "\u001f" + nick.trim().trimStart('@').lowercase()

    private fun save() {
        val target = file ?: return
        savedAt = System.currentTimeMillis()
        runCatching {
            val saved = JSONObject()
            states.forEach { (name, state) -> saved.put(name, state) }
            target.parentFile?.mkdirs()
            target.writeText(
                JSONObject().put("Start", start).put("Ended", endedAt).put("LastChat", lastChat).put("States", saved).toString()
            )
        }
    }
}

// One editable line in a Bluberry Messages list. Color is set only when the first word is a color.
data class BerryRow(val color: String?, val message: String)

data class BerryPrompt(val platform: String, val nick: String)

data class BluberryLists(
    val green: List<String>,
    val blue: List<String>,
    val magenta: List<String>,
    val grey: List<String>
) {
    fun lines(state: String): List<String> = when (state) {
        BluberryBoard.BLUE -> blue
        BluberryBoard.MAGENTA -> magenta
        BluberryBoard.GREY -> grey
        else -> green
    }

    fun with(state: String, rows: List<String>): BluberryLists = when (state) {
        BluberryBoard.BLUE -> copy(blue = rows)
        BluberryBoard.MAGENTA -> copy(magenta = rows)
        BluberryBoard.GREY -> copy(grey = rows)
        else -> copy(green = rows)
    }

    fun text(state: String) = lines(state).joinToString("\n")

    companion object {
        val defaultGreen = listOf(
            "Blue @nickname blu9Hihi",
            "Blue @nickname blu9Hihi hi",
            "Blue @nickname blu9Hihi greetings",
            "Blue",
            "Magenta",
            "Grey",
            "Green"
        )
        val defaultBlue = listOf(
            "Magenta @ blu9Byebye",
            "Magenta @ blu9Byebye seeya",
            "Magenta @ blu9Byebye take care",
            "Magenta @ blu9Byebye goodnight",
            "Magenta",
            "Grey",
            "Green",
            "Blue"
        )
        val defaultMagenta = listOf(
            "@ wb",
            "@ welcome back",
            "Grey",
            "Green",
            "Blue",
            "Magenta"
        )
        val defaultGrey = listOf(
            "Green",
            "Blue",
            "Magenta",
            "Grey"
        )
        val defaultGifts = listOf(
            "@ blu9LoveMew",
            "@ W"
        )

        fun defaults() = BluberryLists(defaultGreen, defaultBlue, defaultMagenta, defaultGrey)

        private val colors = mapOf(
            "green" to BluberryBoard.GREEN,
            "blue" to BluberryBoard.BLUE,
            "magenta" to BluberryBoard.MAGENTA,
            "grey" to BluberryBoard.GREY
        )

        fun parse(raw: String): BerryRow {
            val line = raw.trim()
            if (line.isEmpty()) return BerryRow(null, "")
            val space = line.indexOfFirst { it.isWhitespace() }
            val first = if (space < 0) line else line.substring(0, space)
            val rest = if (space < 0) "" else line.substring(space).trim()
            val color = colors[first.lowercase()]
            return if (color != null) BerryRow(color, rest) else BerryRow(null, line)
        }

        // @nickname and a lone @ become @Nick. @AlreadyANick stays as written.
        fun fill(message: String, nick: String): String {
            val at = "@" + nick.trim().trimStart('@')
            val source = message
            val out = StringBuilder(source.length + at.length)
            var i = 0
            while (i < source.length) {
                if (source[i].isWhitespace()) {
                    out.append(source[i])
                    i++
                    continue
                }
                val start = i
                while (i < source.length && !source[i].isWhitespace()) i++
                val token = source.substring(start, i)
                out.append(
                    when {
                        token.equals("@nickname", ignoreCase = true) -> at
                        token == "@" -> at
                        else -> token
                    }
                )
            }
            return out.toString().trim()
        }

        fun linesFrom(text: String): List<String> =
            text.replace("\r\n", "\n").replace('\r', '\n')
                .split('\n')
                .map { it.trim() }
                .filter { it.isNotEmpty() }
    }
}
