package com.angelbrace.bluberryjam

data class NickLine(val header: Boolean, val text: String, val prefix: String, val login: String)

class IrcRoom {
    private val gate = Any()
    private val users = HashMap<String, IrcUser>()

    fun clear() {
        synchronized(gate) { users.clear() }
    }

    fun arrive(login: String, display: String, badges: List<String>, late: Boolean): Boolean {
        val key = login.trim()
        if (key.isEmpty()) return false
        synchronized(gate) {
            val existing = users[key.lowercase()]
            if (existing != null) {
                val name = shown(display, key)
                val renamed = existing.name != name
                existing.name = name
                return renamed || addBadges(existing, badges)
            }
            val user = IrcUser(key, shown(display, key), spoken = !late, arrivedLate = late)
            addBadges(user, badges)
            users[key.lowercase()] = user
            return true
        }
    }

    fun leave(login: String): Boolean {
        val key = login.trim()
        if (key.isEmpty()) return false
        synchronized(gate) { return users.remove(key.lowercase()) != null }
    }

    fun spoke(login: String, display: String, badges: List<String>): Boolean {
        val key = login.trim()
        if (key.isEmpty()) return false
        synchronized(gate) {
            var user = users[key.lowercase()]
            val created = user == null
            if (user == null) {
                user = IrcUser(key, "", spoken = false, arrivedLate = false)
                users[key.lowercase()] = user
            }
            val name = shown(display, key)
            val renamed = user.name != name
            val firstWords = !user.spoken && user.arrivedLate
            user.name = name
            user.spoken = true
            val badgesChanged = addBadges(user, badges)
            return created || renamed || firstWords || badgesChanged
        }
    }

    fun lines(channel: String): List<NickLine> {
        synchronized(gate) {
            val grouped = users.values.groupBy { section(it, channel) }
            val rows = ArrayList<NickLine>()
            for (index in sections.indices) {
                val group = grouped[index] ?: continue
                rows.add(NickLine(header = true, text = sections[index], prefix = "", login = ""))
                for (user in group.sortedBy { it.name.lowercase() }) {
                    rows.add(NickLine(header = false, text = user.name, prefix = marks(user), login = user.login))
                }
            }
            return rows
        }
    }

    private fun section(user: IrcUser, channel: String): Int {
        if (user.arrivedLate && !user.spoken) return 7
        if (user.login.equals(channel, ignoreCase = true) || has(user, "broadcaster")) return 0
        if (has(user, "staff") || has(user, "admin") || has(user, "global_mod") || has(user, "moderator")) return 1
        if (has(user, "vip")) return 2
        if (has(user, "subscriber") || has(user, "founder")) return 3
        if (has(user, "premium") || has(user, "turbo")) return 4
        if (has(user, "bits")) return 5
        return 6
    }

    private fun marks(user: IrcUser): String {
        val set = HashSet<String>()
        user.badges.forEach { token ->
            val id = token.substringBefore('/').trim()
            if (id.isNotEmpty()) set.add(id.lowercase())
        }
        val marks = StringBuilder()
        if ("broadcaster" in set) marks.append('~')
        if ("staff" in set || "admin" in set) marks.append('&')
        if ("global_mod" in set) marks.append('*')
        if ("moderator" in set) marks.append('@')
        if ("vip" in set) marks.append('!')
        if ("subscriber" in set || "founder" in set) marks.append('%')
        if ("premium" in set || "turbo" in set) marks.append('+')
        if ("bits" in set) marks.append('$')
        return marks.toString()
    }

    private fun has(user: IrcUser, set: String): Boolean {
        return user.badges.any { it.substringBefore('/').equals(set, ignoreCase = true) }
    }

    private fun addBadges(user: IrcUser, badges: List<String>): Boolean {
        var added = false
        for (badge in badges) {
            if (badge.isNotEmpty() && user.badges.add(badge)) added = true
        }
        return added
    }

    private fun shown(display: String, login: String): String {
        val name = display.replace("\r", "").replace("\n", "").trim()
        return if (name.isEmpty()) login else name
    }

    private class IrcUser(
        val login: String,
        var name: String,
        var spoken: Boolean,
        val arrivedLate: Boolean
    ) {
        val badges = HashSet<String>()
    }

    private companion object {
        val sections = arrayOf(
            "Founder",
            "Mods",
            "VIPs",
            "Subscribers",
            "Prime and Turbo",
            "Bits",
            "Viewers",
            "Newbies"
        )
    }
}
