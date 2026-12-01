package com.angelbrace.bluberryjam

import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.atan2
import kotlin.math.cos
import kotlin.math.hypot
import kotlin.math.sin
import kotlin.math.sqrt

data class WordBubble(
    val key: String,
    val label: String,
    val count: Int,
    val rank: Int,
    val x: Double,
    val y: Double,
    val r: Double,
    val lines: List<ChatMessage>
)

data class WordCloudResult(
    val messages: Int,
    val wordsKept: Int,
    val wordsTotal: Int,
    val bubbles: List<WordBubble>
)

fun buildCloud(
    messages: List<ChatMessage>,
    scope: String,
    stopWords: Set<String>,
    limit: Int,
    user: String,
    hideCommon: Boolean
): WordCloudResult {
    val cap = limit.coerceIn(1, 1000)
    val counts = LinkedHashMap<String, Tally>()
    val everyWord = HashSet<String>()
    var seen = 0
    for (msg in messages) {
        if ((scope == "twitch" || scope == "youtube") && !msg.platform.equals(scope, ignoreCase = true)) continue
        if (user.isNotEmpty() && !msg.user.equals(user, ignoreCase = true)) continue
        seen++
        val mentioned = HashSet<String>()
        for (source in sources(msg)) {
            scan(source) { key, raw ->
                everyWord.add(key)
                if (hideCommon && (key.length < 4 || stopWords.contains(key))) return@scan
                val tally = counts.getOrPut(key) { Tally() }
                tally.count++
                tally.variants[raw] = (tally.variants[raw] ?: 0) + 1
                if (mentioned.add(key)) tally.lines.add(msg)
            }
        }
    }
    val ranked = counts.map { (key, tally) ->
        var label = key
        var best = -1
        for ((raw, spells) in tally.variants) {
            if (spells > best) {
                best = spells
                label = raw
            }
        }
        Draft(key, label, tally.count, tally.lines)
    }.sortedWith(compareByDescending<Draft> { it.count }.thenBy(String.CASE_INSENSITIVE_ORDER) { it.key })
        .take(cap)
        .sortedWith(compareBy<Draft> { it.count }.thenBy(String.CASE_INSENSITIVE_ORDER) { it.key })
    return WordCloudResult(seen, counts.size, everyWord.size, pack(ranked))
}

fun wordSummary(result: WordCloudResult, hideCommon: Boolean): String {
    val kept = result.wordsKept
    val total = result.wordsTotal
    return if (hideCommon && kept < total) "$kept/$total Words" else "$kept Words"
}

fun usefulWords(msg: ChatMessage, stopWords: Set<String>): List<String> {
    val found = mutableListOf<String>()
    fun take(value: String?) {
        if (value.isNullOrBlank()) return
        val word = StringBuilder()
        fun keep() {
            val text = word.toString().trim('\'')
            word.clear()
            if (text.length < 4 || stopWords.contains(text.lowercase())) return
            if (found.any { it.equals(text, ignoreCase = true) }) return
            found.add(text)
        }
        for (ch in value) {
            val letter = if (ch == '\u2019') '\'' else ch
            if (letter.isLetterOrDigit() || letter == '\'') word.append(letter) else keep()
        }
        keep()
    }
    take(msg.text)
    for (part in msg.parts) take(if (part.type == "emote") part.alt else part.content)
    return found
}

fun wordsMatch(left: String, right: String): Boolean {
    return left.contains(right, ignoreCase = true) || right.contains(left, ignoreCase = true)
}

private fun sources(msg: ChatMessage): List<String> {
    if (msg.parts.isNotEmpty()) {
        val parts = visibleParts(msg).second
        return parts.map { part ->
            if (part.type == "emote") part.alt.ifEmpty { part.content } else part.content
        }.filter { it.isNotEmpty() }
    }
    return if (msg.text.isEmpty()) emptyList() else listOf(msg.text)
}

private fun scan(value: String, take: (String, String) -> Unit) {
    val word = StringBuilder()
    fun keep() {
        val text = word.toString().trim('\'')
        word.clear()
        if (text.isEmpty()) return
        take(text.lowercase(), text)
    }
    for (ch in value) {
        val letter = if (ch == '\u2019') '\'' else ch
        if (letter.isLetterOrDigit() || letter == '\'') word.append(letter) else keep()
    }
    keep()
}

private class Tally {
    var count = 0
    val variants = LinkedHashMap<String, Int>()
    val lines = mutableListOf<ChatMessage>()
}

private class Draft(val key: String, val label: String, val count: Int, val lines: List<ChatMessage>)

private class Circle(val x: Double, val y: Double, val r: Double, val item: Draft, val rank: Int)

private data class Point(val x: Double, val y: Double)

private data class Candidate(val turn: Double, val distance: Double, val point: Point)

private fun pack(items: List<Draft>): List<WordBubble> {
    if (items.isEmpty()) return emptyList()
    val circles = mutableListOf(Circle(0.0, 0.0, 1.0, items[0], 1))
    if (items.size > 1) circles.add(Circle(3.0, 0.0, 2.0, items[1], 2))
    for (i in 2 until items.size) {
        val rank = i + 1
        val radius = rank.toDouble()
        val last = circles.last()
        val prev = circles[circles.size - 2]
        val vx = last.x - prev.x
        val vy = last.y - prev.y
        var candidates = candidates(circles, last, radius, vx, vy, true)
        if (candidates.isEmpty()) candidates = candidates(circles, last, radius, vx, vy, false)
        val placed = if (candidates.isNotEmpty()) {
            candidates.minWith(compareBy<Candidate> { it.turn }.thenBy { it.distance }).point
        } else {
            var fallback = Point(last.x + last.r + radius, last.y)
            for (step in 0 until 36) {
                val angle = step * PI / 18
                val point = Point(
                    last.x + cos(angle) * (last.r + radius),
                    last.y + sin(angle) * (last.r + radius)
                )
                if (!overlaps(point, radius, circles)) {
                    fallback = point
                    break
                }
            }
            fallback
        }
        circles.add(Circle(placed.x, placed.y, radius, items[i], rank))
    }
    return circles.map { circle ->
        WordBubble(circle.item.key, circle.item.label, circle.item.count, circle.rank, circle.x, circle.y, circle.r, circle.item.lines)
    }
}

private fun candidates(
    circles: List<Circle>,
    last: Circle,
    radius: Double,
    vx: Double,
    vy: Double,
    preferCounterClockwise: Boolean
): List<Candidate> {
    val found = mutableListOf<Candidate>()
    for (j in 0 until circles.size - 1) {
        for (point in intersections(last.x, last.y, last.r + radius, circles[j].x, circles[j].y, circles[j].r + radius)) {
            if (overlaps(point, radius, circles)) continue
            val wx = point.x - last.x
            val wy = point.y - last.y
            val cross = vx * wy - vy * wx
            if (preferCounterClockwise && cross <= 0) continue
            var turn = atan2(wy, wx) - atan2(vy, vx)
            while (turn <= -PI) turn += PI * 2
            while (turn > PI) turn -= PI * 2
            found.add(Candidate(turn, hypot(point.x, point.y), point))
        }
    }
    return found
}

private fun intersections(x1: Double, y1: Double, r1: Double, x2: Double, y2: Double, r2: Double): List<Point> {
    val dx = x2 - x1
    val dy = y2 - y1
    val distance = hypot(dx, dy)
    if (distance == 0.0 || distance > r1 + r2 + 1e-8 || distance < abs(r1 - r2) - 1e-8) return emptyList()
    val along = (r1 * r1 - r2 * r2 + distance * distance) / (2 * distance)
    val heightSquared = r1 * r1 - along * along
    if (heightSquared < -1e-8) return emptyList()
    val height = sqrt(maxOf(0.0, heightSquared))
    val midX = x1 + along * dx / distance
    val midY = y1 + along * dy / distance
    val offsetX = -dy / distance * height
    val offsetY = dx / distance * height
    val points = mutableListOf(Point(midX + offsetX, midY + offsetY))
    if (height > 1e-8) points.add(Point(midX - offsetX, midY - offsetY))
    return points
}

fun buildChatBubbles(messages: List<ChatMessage>, scope: String, limit: Int, start: Int = 0): List<ChatBubble> {
    val cap = limit.coerceIn(1, 1000)
    val matched = messages.filter { msg ->
        scope == "all" || msg.platform.equals(scope, ignoreCase = true)
    }
    val chosen = if (matched.size <= cap) matched else {
        val from = start.coerceIn(0, matched.size - cap)
        matched.subList(from, from + cap)
    }
    val drafts = chosen.map { msg ->
        val body = plainBody(msg)
        DraftMessage(msg, body, chatRadius(body))
    }.sortedWith(compareBy<DraftMessage> { it.body.length }.thenBy { it.message.time })
    return packMessages(drafts)
}

private fun chatRadius(body: String): Double {
    val length = body.length.coerceAtLeast(8)
    return (14 + kotlin.math.sqrt(length.toDouble()) * 4.2).coerceIn(16.0, 62.0)
}

private data class DraftMessage(val message: ChatMessage, val body: String, val radius: Double)

private fun packMessages(items: List<DraftMessage>): List<ChatBubble> {
    if (items.isEmpty()) return emptyList()
    val circles = mutableListOf(Circle(0.0, 0.0, items[0].radius, Draft(items[0].message.user, items[0].body, 1, listOf(items[0].message)), 1))
    if (items.size > 1) {
        val gap = items[0].radius + items[1].radius
        circles.add(Circle(gap, 0.0, items[1].radius, Draft(items[1].message.user, items[1].body, 1, listOf(items[1].message)), 2))
    }
    for (i in 2 until items.size) {
        val radius = items[i].radius
        val last = circles.last()
        val prev = circles[circles.size - 2]
        val placed = placeCircle(circles, last, radius, last.x - prev.x, last.y - prev.y)
        circles.add(Circle(placed.x, placed.y, radius, Draft(items[i].message.user, items[i].body, 1, listOf(items[i].message)), i + 1))
    }
    return circles.mapIndexed { index, circle ->
        val item = items[index]
        ChatBubble(item.message, item.body, circle.x, circle.y, circle.r)
    }
}

data class ChatBubble(val message: ChatMessage, val body: String, val x: Double, val y: Double, val r: Double)

private fun placeCircle(circles: List<Circle>, last: Circle, radius: Double, vx: Double, vy: Double): Point {
    var candidates = messageCandidates(circles, last, radius, vx, vy, true)
    if (candidates.isEmpty()) candidates = messageCandidates(circles, last, radius, vx, vy, false)
    if (candidates.isNotEmpty()) return candidates.minWith(compareBy<Candidate> { it.turn }.thenBy { it.distance }).point
    var fallback = Point(last.x + last.r + radius, last.y)
    for (step in 0 until 36) {
        val angle = step * PI / 18
        val point = Point(last.x + cos(angle) * (last.r + radius), last.y + sin(angle) * (last.r + radius))
        if (!overlaps(point, radius, circles)) return point
    }
    return fallback
}

private fun messageCandidates(
    circles: List<Circle>,
    last: Circle,
    radius: Double,
    vx: Double,
    vy: Double,
    preferCounterClockwise: Boolean
): List<Candidate> {
    val found = mutableListOf<Candidate>()
    for (j in 0 until circles.size - 1) {
        for (point in intersections(last.x, last.y, last.r + radius, circles[j].x, circles[j].y, circles[j].r + radius)) {
            if (overlaps(point, radius, circles)) continue
            val wx = point.x - last.x
            val wy = point.y - last.y
            if (preferCounterClockwise && vx * wy - vy * wx <= 0) continue
            var turn = atan2(wy, wx) - atan2(vy, vx)
            while (turn <= -PI) turn += PI * 2
            while (turn > PI) turn -= PI * 2
            found.add(Candidate(turn, hypot(point.x, point.y), point))
        }
    }
    return found
}

private fun overlaps(point: Point, radius: Double, circles: List<Circle>): Boolean {
    return circles.any { hypot(point.x - it.x, point.y - it.y) + 1e-7 < it.r + radius }
}
