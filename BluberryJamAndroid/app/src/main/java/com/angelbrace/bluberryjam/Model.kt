package com.angelbrace.bluberryjam

data class ChatBadge(val src: String = "", val alt: String = "")

data class ChatPart(
    val type: String = "text",
    val content: String = "",
    val src: String = "",
    val alt: String = ""
)

data class ChatMessage(
    val id: Long,
    val platform: String,
    val user: String,
    val login: String = "",
    val text: String,
    val time: String,
    val replyUser: String = "",
    val replyText: String = "",
    val subYears: String = "",
    val nameColor: String = "",
    val badges: List<ChatBadge> = emptyList(),
    val parts: List<ChatPart> = emptyList(),
    val feed: String = "",
    val source: String = "",
    val bits: Int = 0,
    val ephemeral: Boolean = false
) {
    // Lines carry "yyyy-MM-dd HH:mm:ss"; older logs carry a short clock time already.
    val shownTime: String
        get() {
            val stamp = Regex("^\\d{4}-\\d{2}-\\d{2} (\\d{2}):(\\d{2}):(\\d{2})$").find(time) ?: return time
            val (h, m, s) = stamp.destructured
            val hour = h.toInt()
            val twelve = if (hour % 12 == 0) 12 else hour % 12
            return "$twelve:$m:$s ${if (hour < 12) "AM" else "PM"}"
        }

    fun sameAs(other: ChatMessage): Boolean {
        return platform.equals(other.platform, ignoreCase = true) &&
            user.equals(other.user, ignoreCase = true) &&
            time == other.time &&
            text == other.text
    }
}

fun shortReply(user: String, preview: String): String {
    val name = user.trim().trimStart('@')
    val words = preview.trim().split(' ').filter { it.isNotEmpty() }
    val shown = if (words.size > 2) words[0] + " " + words[1] + "..." else words.joinToString(" ")
    return when {
        name.isEmpty() && shown.isEmpty() -> "Replying to"
        name.isEmpty() -> "Replying to: $shown"
        shown.isEmpty() -> "Replying to @$name"
        else -> "Replying to @$name: $shown"
    }
}

fun plainBody(msg: ChatMessage): String {
    val (reply, parts) = visibleParts(msg)
    val body = if (msg.parts.isEmpty()) {
        msg.text
    } else {
        parts.joinToString("") { part ->
            if (part.type == "emote") part.alt.ifEmpty { part.content } else part.content
        }
    }
    return if (reply.isEmpty()) body else if (body.isEmpty()) reply else "$reply $body"
}

fun plainLine(msg: ChatMessage): String {
    return "[${msg.time}] ${msg.platform} ${msg.user}: ${plainBody(msg)}"
}

fun visibleParts(msg: ChatMessage): Pair<String, List<ChatPart>> {
    if (msg.replyUser.isNotBlank() || msg.replyText.isNotBlank()) {
        return shortReply(msg.replyUser, msg.replyText) to msg.parts
    }
    return splitSavedReply(msg.parts)
}

private fun splitSavedReply(parts: List<ChatPart>): Pair<String, List<ChatPart>> {
    val start = parts.indexOfFirst { part ->
        part.type != "emote" && part.content.trim().startsWith("Replying to", ignoreCase = true)
    }
    if (start < 0) return "" to parts

    var cursor = start + 1
    var replyUser = ""
    if (cursor < parts.size && parts[cursor].type != "emote" && parts[cursor].content.trimStart().startsWith("@")) {
        replyUser = parts[cursor].content.trim().trimStart('@')
        cursor++
    } else {
        val match = Regex("^Replying to\\s+@?([A-Za-z0-9_]+)", RegexOption.IGNORE_CASE)
            .find(parts[start].content.trim())
        if (match != null) replyUser = match.groupValues[1]
    }

    val rest = parts.drop(cursor)
    val split = rest.indexOfFirst { it.type == "emote" && it.src.isNotEmpty() }
    val quote: List<ChatPart>
    val message: List<ChatPart>
    when {
        split >= 0 -> {
            quote = rest.take(split)
            message = rest.drop(split)
        }
        rest.size > 1 -> {
            quote = rest.take(rest.size - 1)
            message = rest.takeLast(1)
        }
        else -> {
            quote = rest
            message = emptyList()
        }
    }
    val preview = quote.filter { it.type != "emote" }.joinToString(" ") { it.content }
    if (replyUser.isBlank() && preview.isBlank()) return "" to parts
    val kept = parts.take(start) + message
    return shortReply(replyUser, preview) to kept
}
