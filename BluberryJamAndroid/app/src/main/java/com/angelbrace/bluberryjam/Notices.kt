package com.angelbrace.bluberryjam

// The same notice replies as the PC Gifts/Subs list. @nick is the person on the orange button.
object Notices {
    data class Kind(val id: String, val label: String, val reply: String, val chord: String, val about: String)

    data class Choice(
        val id: String,
        val reply: String,
        val replyOn: Boolean = true,
        val soundOn: Boolean = true,
        val chord: String = ""
    )

    data class Hit(val id: String, val nick: String, val gifts: Int)

    val kinds = listOf(
        Kind("sub", "Sub", "@nick W", "Do Re Mi", "Someone subscribes"),
        Kind("resub", "Resub", "@nick W", "Do Re Mi", "Someone resubscribes"),
        Kind("subgift", "Gifted sub", "@nick W", "So Ti High Do", "Someone gifts a subscription"),
        Kind("anonsubgift", "Anonymous gift", "@nick W", "So Ti High Do", "An anonymous gifted subscription"),
        Kind("submysterygift", "Community gifts", "@nick W", "So Ti High Do", "A batch of community gift subscriptions"),
        Kind("giftpaidupgrade", "Gift kept going", "@nick W", "Fa So La", "Someone continues a gifted subscription"),
        Kind("anongiftpaidupgrade", "Anonymous gift kept going", "@nick W", "Fa So La", "Someone continues an anonymous gift"),
        Kind("primepaidupgrade", "Prime to paid", "@nick W", "Fa So La", "A Prime subscription becomes paid"),
        Kind("standardpayforward", "Pay it forward", "@nick W", "Re Fa La", "Someone gifts the next person"),
        Kind("communitypayforward", "Community pay forward", "@nick W", "Re Fa La", "A community gift is passed on"),
        Kind("raid", "Raid", "Welcome to the channel Raiders!", "Do Mi So", "Another channel raids in"),
        Kind("unraid", "Raid cancelled", "", "Do Mi So", "A raid is cancelled"),
        Kind("announcement", "Announcement", "", "Fa La High Do", "A channel announcement"),
        Kind("bitsbadgetier", "Bits badge", "@nick W", "Mi So Ti", "Someone earns a Bits badge"),
        Kind("viewermilestone", "Watch milestone", "", "Mi Ti", "Someone reaches a watch milestone"),
        Kind("ritual", "New chatter", "", "Do So", "Someone chats for the first time"),
        Kind("sharedchatnotice", "Shared chat", "", "Re La", "A shared chat notice")
    )

    fun defaults(giftReply: String = ""): List<Choice> {
        val gift = giftReply.trim()
        return kinds.map { kind ->
            val reply = if (gift.isNotEmpty() && kind.id in GIFT_IDS) gift else kind.reply
            Choice(kind.id, reply, chord = kind.chord)
        }
    }

    fun classify(text: String, user: String): Hit? {
        val line = text.trim()
        if (line.isEmpty()) return null
        val id = kindOf(line) ?: return null
        val nick = nickFor(id, line, user)
        return Hit(id, nick, giftCount(id, line))
    }

    fun fill(template: String, nick: String): String {
        val name = nick.trim().trimStart('@')
        val line = if (name.isEmpty()) {
            template.replace(Regex("@nickname\\b|@nick\\b", RegexOption.IGNORE_CASE), "")
        } else {
            template.replace(Regex("@nickname\\b|@nick\\b", RegexOption.IGNORE_CASE), "@$name")
        }
        return line.split(' ').filter { it.isNotEmpty() }.joinToString(" ")
    }

    private val GIFT_IDS = setOf("subgift", "anonsubgift", "submysterygift")

    private fun kindOf(text: String): String? {
        val lower = text.lowercase()
        return when {
            lower.contains("paying forward") && lower.contains("community") -> "communitypayforward"
            lower.contains("paying forward") -> "standardpayforward"
            lower.contains("continuing") && lower.contains("anonymous") -> "anongiftpaidupgrade"
            lower.contains("continuing") && lower.contains("gift") -> "giftpaidupgrade"
            lower.contains("converted") && lower.contains("prime") -> "primepaidupgrade"
            lower.contains("is gifting") && lower.contains("community") -> "submysterygift"
            lower.startsWith("an anonymous") && lower.contains("gift") && lower.contains("sub") -> "anonsubgift"
            lower.contains("gift") && lower.contains("sub") -> "subgift"
            lower.contains("subscribed") && (lower.contains("month") || lower.contains("resub")) -> "resub"
            lower.contains("subscribed") -> "sub"
            lower.contains("raid") && lower.contains("cancel") -> "unraid"
            lower.contains("raid") -> "raid"
            lower.contains("bits badge") -> "bitsbadgetier"
            lower.contains("watch") && (lower.contains("streak") || lower.contains("milestone")) -> "viewermilestone"
            lower.contains("new here") || lower.contains("first time chatting") -> "ritual"
            lower.contains("shared chat") -> "sharedchatnotice"
            else -> null
        }
    }

    private fun nickFor(id: String, text: String, user: String): String {
        if (id == "anonsubgift" || id == "anongiftpaidupgrade") return "Anonymous"
        val shown = user.trim().trimStart('@')
        if (BluberryBoard.isChatter(shown) && !shown.equals("System", true)) return shown
        val lead = Regex("^@?([A-Za-z0-9_]{2,25})\\b").find(text)?.groupValues?.get(1).orEmpty()
        return if (lead.isEmpty()) "Anonymous" else lead
    }

    private fun giftCount(id: String, text: String): Int {
        if (id !in GIFT_IDS) return 0
        val total = Regex("gifted a total of (\\d+)", RegexOption.IGNORE_CASE).find(text)?.groupValues?.get(1)?.toIntOrNull()
        if (total != null && total > 0) return total
        val mass = Regex("(?:is gifting|gifted) (\\d+)", RegexOption.IGNORE_CASE).find(text)?.groupValues?.get(1)?.toIntOrNull()
        if (mass != null && mass > 0) return mass
        return 1
    }
}
