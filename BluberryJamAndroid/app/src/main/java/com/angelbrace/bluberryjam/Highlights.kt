package com.angelbrace.bluberryjam

import android.media.AudioAttributes
import android.media.AudioFormat
import android.media.AudioTrack
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.toArgb
import kotlin.math.exp
import kotlin.math.sin

data class HighlightWord(val word: String, val color: String, val note: String = "No Sound")

data class HighlightSound(val word: String, val note: String)

data class HighlightTone(val name: String, val fill: Color, val ink: Color)

data class HighlightSpan(val text: String, val color: String?)

val highlightTones = listOf(
    HighlightTone("Orange", Color(0xFFFF9800), Color.Black),
    HighlightTone("Yellow", Color(0xFFFFEB3B), Color.Black),
    HighlightTone("Green", Color(0xFF69F0AE), Color.Black),
    HighlightTone("Aquamarine", Color(0xFF7FFFD4), Color.Black),
    HighlightTone("Light pink", Color(0xFFFFB6C1), Color.Black),
    HighlightTone("Purple", Color(0xFF7E57C2), Color.White),
    HighlightTone("Red", Color(0xFFE53935), Color.White)
)

fun noteForColor(color: String): String {
    val index = highlightTones.indexOfFirst { it.name.equals(color, ignoreCase = true) }
    return highlightNotes.drop(1).getOrElse(index) { "Do" }
}

fun highlightTone(name: String): HighlightTone =
    highlightTones.firstOrNull { it.name.equals(name, ignoreCase = true) } ?: highlightTones.first()

val highlightNotes = listOf("No Sound", "Do", "Re", "Mi", "Fa", "So", "La", "Ti", "High Do")

fun canonicalNote(note: String?): String {
    if (note.isNullOrBlank()) return "No Sound"
    return highlightNotes.firstOrNull { it.equals(note, ignoreCase = true) } ?: "No Sound"
}

fun highlightFrequency(note: String): Double = when (canonicalNote(note)) {
    "Do" -> 523.25
    "Re" -> 587.33
    "Mi" -> 659.25
    "Fa" -> 698.46
    "So" -> 783.99
    "La" -> 880.00
    "Ti" -> 987.77
    "High Do" -> 1046.50
    else -> 0.0
}

fun notesInText(text: String, rules: List<HighlightSound>): List<String> {
    if (text.isEmpty()) return emptyList()
    val used = BooleanArray(text.length)
    val found = mutableListOf<String>()
    rules.filter { it.word.isNotBlank() }
        .sortedByDescending { it.word.length }
        .forEach { rule ->
            var index = 0
            while (index <= text.length - rule.word.length) {
                val at = text.indexOf(rule.word, index, ignoreCase = true)
                if (at < 0) break
                val end = at + rule.word.length
                val free = (at == 0 || !text[at - 1].isLetterOrDigit()) &&
                    (end == text.length || !text[end].isLetterOrDigit()) &&
                    (at until end).all { !used[it] }
                if (free) {
                    for (i in at until end) used[i] = true
                    if (highlightFrequency(rule.note) > 0) found.add(canonicalNote(rule.note))
                }
                index = at + 1
            }
        }
    return found
}

private var bellTrack: AudioTrack? = null

// 0–100, same meaning as the Windows sound volume. The note buttons and the timer chime use it.
var highlightVolume: Int = 100

fun playHighlightBells(notes: List<String>) {
    if (highlightVolume <= 0) return
    val freqs = notes.map { highlightFrequency(it) }.filter { it > 0.0 }.distinct().sorted()
    if (freqs.isEmpty()) return
    try {
        bellTrack?.let {
            it.stop()
            it.release()
        }
    } catch (_: Exception) {
    }
    bellTrack = null
    try {
        val pcm = buildBellPcm(freqs)
        val track = AudioTrack.Builder()
            .setAudioAttributes(
                AudioAttributes.Builder()
                    .setUsage(AudioAttributes.USAGE_MEDIA)
                    .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION)
                    .build()
            )
            .setAudioFormat(
                AudioFormat.Builder()
                    .setEncoding(AudioFormat.ENCODING_PCM_16BIT)
                    .setSampleRate(44100)
                    .setChannelMask(AudioFormat.CHANNEL_OUT_MONO)
                    .build()
            )
            .setTransferMode(AudioTrack.MODE_STATIC)
            .setBufferSizeInBytes(pcm.size * 2)
            .build()
        track.write(pcm, 0, pcm.size)
        track.play()
        bellTrack = track
    } catch (_: Exception) {
    }
}

private fun buildBellPcm(freqs: List<Double>): ShortArray {
    val rate = 44100
    val tone = (rate * 0.34).toInt()
    val step = (rate * 0.18).toInt()
    val total = step * (freqs.size - 1) + tone
    val samples = ShortArray(total)
    freqs.forEachIndexed { index, freq ->
        val start = index * step
        for (i in 0 until tone) {
            val t = i / rate.toDouble()
            val env = if (t < 0.01) t / 0.01 else exp(-(t - 0.01) * 9.0)
            val wave = sin(2 * Math.PI * freq * t) + 0.28 * sin(2 * Math.PI * freq * 2.4 * t)
            val gain = 0.22 * (highlightVolume.coerceIn(0, 100) / 100.0)
            val mixed = samples[start + i] + (env * wave * gain * 32767).toInt()
            samples[start + i] = mixed.coerceIn(-32767, 32767).toShort()
        }
    }
    return samples
}

// Three short tones, then the same phrase twice more. Not a highlight note.
fun playTimerChime() {
    if (highlightVolume <= 0) return
    try {
        bellTrack?.let {
            it.stop()
            it.release()
        }
    } catch (_: Exception) {
    }
    bellTrack = null
    try {
        val pcm = buildTimerChime()
        val track = AudioTrack.Builder()
            .setAudioAttributes(
                AudioAttributes.Builder()
                    .setUsage(AudioAttributes.USAGE_MEDIA)
                    .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION)
                    .build()
            )
            .setAudioFormat(
                AudioFormat.Builder()
                    .setEncoding(AudioFormat.ENCODING_PCM_16BIT)
                    .setSampleRate(44100)
                    .setChannelMask(AudioFormat.CHANNEL_OUT_MONO)
                    .build()
            )
            .setTransferMode(AudioTrack.MODE_STATIC)
            .setBufferSizeInBytes(pcm.size * 2)
            .build()
        track.write(pcm, 0, pcm.size)
        track.play()
        bellTrack = track
    } catch (_: Exception) {
    }
}

private fun buildTimerChime(): ShortArray {
    val rate = 44100
    val tones = doubleArrayOf(659.25, 783.99, 1046.50)
    val tone = (rate * 0.13).toInt()
    val gap = (rate * 0.045).toInt()
    val pause = (rate * 0.20).toInt()
    val phrase = tones.size * (tone + gap)
    val samples = ShortArray(phrase * 3 + pause * 2)
    var cursor = 0
    val gain = 0.42 * (highlightVolume.coerceIn(0, 100) / 100.0)
    for (rep in 0 until 3) {
        for (freq in tones) {
            for (i in 0 until tone) {
                val t = i / rate.toDouble()
                val env = if (t < 0.006) t / 0.006 else exp(-(t - 0.006) * 12.0)
                val wave = sin(2 * Math.PI * freq * t) + 0.22 * sin(4 * Math.PI * freq * t)
                samples[cursor + i] = (env * wave * gain * 32767).toInt().coerceIn(-32767, 32767).toShort()
            }
            cursor += tone + gap
        }
        if (rep < 2) cursor += pause
    }
    return samples
}

fun highlightSpans(text: String, rules: List<Pair<String, String>>, query: String): List<HighlightSpan> {
    if (text.isEmpty()) return emptyList()
    val used = BooleanArray(text.length)
    val colors = Array(text.length) { "" }
    fun claim(start: Int, end: Int, color: String) {
        for (i in start until end) {
            used[i] = true
            colors[i] = color
        }
    }
    rules.filter { it.first.isNotBlank() }
        .sortedByDescending { it.first.length }
        .forEach { (word, color) ->
            var index = 0
            while (index <= text.length - word.length) {
                val at = text.indexOf(word, index, ignoreCase = true)
                if (at < 0) break
                val end = at + word.length
                val free = (at == 0 || !text[at - 1].isLetterOrDigit()) &&
                    (end == text.length || !text[end].isLetterOrDigit()) &&
                    (at until end).all { !used[it] }
                if (free) claim(at, end, highlightTone(color).name)
                index = at + 1
            }
        }
    val needle = query.trim()
    if (needle.isNotEmpty() && rules.none { it.first.equals(needle, ignoreCase = true) }) {
        var index = 0
        while (index <= text.length - needle.length) {
            val at = text.indexOf(needle, index, ignoreCase = true)
            if (at < 0) break
            val end = at + needle.length
            if ((at until end).all { !used[it] }) claim(at, end, "Orange")
            index = at + 1
        }
    }
    val spans = mutableListOf<HighlightSpan>()
    var cursor = 0
    while (cursor < text.length) {
        val color = colors[cursor].ifEmpty { null }
        var end = cursor + 1
        while (end < text.length && (colors[end].ifEmpty { null } == color)) end++
        spans.add(HighlightSpan(text.substring(cursor, end), color))
        cursor = end
    }
    return spans
}

fun messageHitsHighlight(msg: ChatMessage, rules: List<Pair<String, String>>): Boolean {
    if (rules.isEmpty()) return false
    fun hit(text: String) = highlightSpans(text, rules, "").any { it.color != null }
    if (hit(msg.user)) return true
    if (msg.replyUser.isNotEmpty() || msg.replyText.isNotEmpty()) {
        if (hit(shortReply(msg.replyUser, msg.replyText))) return true
    }
    if (msg.parts.isNotEmpty()) {
        return msg.parts.any { !it.type.equals("emote", ignoreCase = true) && hit(it.content) }
    }
    return hit(msg.text)
}

fun highlightForWhole(text: String, rules: List<Pair<String, String>>): HighlightTone? {
    if (text.isEmpty()) return null
    val spans = highlightSpans(text, rules, "")
    val only = spans.singleOrNull() ?: return null
    val color = only.color ?: return null
    return if (only.text.length == text.length) highlightTone(color) else null
}

fun drawHighlightedLine(
    canvas: android.graphics.Canvas,
    line: String,
    centerX: Float,
    baseline: Float,
    paint: android.graphics.Paint,
    rules: List<Pair<String, String>>
) {
    if (line.isEmpty()) return
    val spans = highlightSpans(line, rules, "")
    paint.textAlign = android.graphics.Paint.Align.LEFT
    val widths = spans.map { paint.measureText(it.text) }
    var x = centerX - widths.sum() / 2f
    spans.forEachIndexed { index, span ->
        val width = widths[index]
        val tone = span.color?.let { highlightTone(it) }
        if (tone != null) {
            val background = android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG).apply { color = tone.fill.toArgb() }
            canvas.drawRect(x, baseline + paint.ascent(), x + width, baseline + paint.descent(), background)
            paint.color = tone.ink.toArgb()
        } else {
            paint.color = android.graphics.Color.WHITE
        }
        canvas.drawText(span.text, x, baseline, paint)
        x += width
    }
}
