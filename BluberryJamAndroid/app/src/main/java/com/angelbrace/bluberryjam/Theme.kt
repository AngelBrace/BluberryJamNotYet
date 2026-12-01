package com.angelbrace.bluberryjam

import androidx.compose.ui.graphics.Color
import kotlin.math.abs
import kotlin.math.roundToInt

data class Palette(
    val name: String,
    val window: Color,
    val bar: Color,
    val text: Color,
    val muted: Color,
    val border: Color
)

fun palette(name: String): Palette {
    return when (name.trim().lowercase()) {
        "monochrome" -> Palette("Monochrome", rgb(0x1C, 0x1C, 0x1C), rgb(0x2A, 0x2A, 0x2A), rgb(0xE6, 0xE6, 0xE6), rgb(0xA0, 0xA0, 0xA0), rgb(0x4A, 0x4A, 0x4A))
        "white" -> Palette("White", rgb(0xF7, 0xF7, 0xF8), rgb(0xFF, 0xFF, 0xFF), rgb(0x1A, 0x1A, 0x1A), rgb(0x5C, 0x5C, 0x5C), rgb(0xD0, 0xD0, 0xD4))
        "pink" -> Palette("Pink", rgb(0xF8, 0xE8, 0xEF), rgb(0xF3, 0xD0, 0xE0), rgb(0x3A, 0x20, 0x30), rgb(0x7A, 0x50, 0x60), rgb(0xE2, 0xB0, 0xC4))
        "twitch" -> Palette("Twitch", rgb(0x1A, 0x10, 0x28), rgb(0x2D, 0x1B, 0x4E), rgb(0xEF, 0xEF, 0xF1), rgb(0xC4, 0xB6, 0xDC), rgb(0x5A, 0x3E, 0x8A))
        "youtube" -> Palette("YouTube", rgb(0x14, 0x0A, 0x0A), rgb(0x3D, 0x10, 0x10), rgb(0xF4, 0xF4, 0xF4), rgb(0xD0, 0xA0, 0xA0), rgb(0x8A, 0x30, 0x30))
        "aurora" -> Palette("Aurora", rgb(0x0B, 0x10, 0x20), rgb(0x15, 0x1B, 0x2E), rgb(0xE8, 0xEE, 0xFC), rgb(0x9A, 0xA6, 0xC2), rgb(0x2A, 0x35, 0x54))
        "heat" -> Palette("Heat", rgb(0x14, 0x0C, 0x08), rgb(0x2A, 0x18, 0x10), rgb(0xF4, 0xF0, 0xEC), rgb(0xC4, 0xA8, 0x98), rgb(0x5C, 0x38, 0x28))
        "ink" -> Palette("Ink", rgb(0x12, 0x16, 0x1C), rgb(0x1E, 0x24, 0x2E), rgb(0xE6, 0xEA, 0xF0), rgb(0x9A, 0xA6, 0xB4), rgb(0x3A, 0x44, 0x54))
        "blusky", "blu sky" -> Palette("BluSky", rgb(0xE3, 0xF2, 0xFD), rgb(0xBB, 0xDE, 0xFB), rgb(0x0D, 0x2B, 0x45), rgb(0x3D, 0x6B, 0x8C), rgb(0x64, 0xB5, 0xF6))
        else -> Palette("Dark", rgb(0x0E, 0x0E, 0x10), rgb(0x18, 0x18, 0x1B), rgb(0xEF, 0xEF, 0xF1), rgb(0xAA, 0xAA, 0xAA), rgb(0x2F, 0x2F, 0x35))
    }
}

val themeNames = listOf("Dark", "Monochrome", "White", "Pink", "BluSky", "Twitch", "YouTube", "Aurora", "Heat", "Ink")

fun bubbleFill(theme: String, t: Double): Color {
    val shade = t.coerceIn(0.0, 1.0)
    return when (theme.trim().lowercase()) {
        "aurora" -> fromHsl(195 + shade * 150, 0.75, (58 - shade * 12) / 100)
        "heat" -> heat(shade)
        "ink", "monochrome" -> ink(shade)
        "white" -> rgb(0x6E, 0x6A, 0xF5)
        "pink" -> rgb(0xE8, 0x9A, 0xB8)
        "blusky" -> rgb(0x4F, 0xC3, 0xF7)
        "youtube" -> rgb(0xFF, 0x8A, 0x80)
        else -> rgb(0xC4, 0xB5, 0xFD)
    }
}

fun bubbleLabel(fill: Color): Color {
    val brightness = 0.299 * fill.red * 255 + 0.587 * fill.green * 255 + 0.114 * fill.blue * 255
    return if (brightness >= 150) rgb(0x0B, 0x10, 0x20) else rgb(0xF7, 0xF8, 0xFC)
}

fun darkensTwitchText(theme: String): Boolean {
    val name = theme.trim().lowercase()
    return name == "white" || name == "pink" || name == "blusky"
}

private fun heat(t: Double): Color {
    val red = (255 * minOf(1.0, t * 1.4)).roundToInt()
    val green = (255 * maxOf(0.0, 1 - abs(t - 0.45) * 2)).roundToInt()
    val blue = (255 * maxOf(0.0, 1 - t * 1.3)).roundToInt()
    return rgb(red, green, blue)
}

private fun ink(t: Double): Color {
    val v = (70 + t * 160).roundToInt()
    return rgb(v, minOf(255, v + 8), minOf(255, v + 18))
}

private fun fromHsl(hue: Double, saturation: Double, lightness: Double): Color {
    val h = ((hue % 360) + 360) % 360
    val chroma = (1 - abs(2 * lightness - 1)) * saturation
    val section = h / 60
    val x = chroma * (1 - abs(section % 2 - 1))
    val (r, g, b) = when {
        section < 1 -> Triple(chroma, x, 0.0)
        section < 2 -> Triple(x, chroma, 0.0)
        section < 3 -> Triple(0.0, chroma, x)
        section < 4 -> Triple(0.0, x, chroma)
        section < 5 -> Triple(x, 0.0, chroma)
        else -> Triple(chroma, 0.0, x)
    }
    val match = lightness - chroma / 2
    return Color((r + match).toFloat().coerceIn(0f, 1f), (g + match).toFloat().coerceIn(0f, 1f), (b + match).toFloat().coerceIn(0f, 1f))
}

private fun rgb(r: Int, g: Int, b: Int): Color {
    return Color(r.coerceIn(0, 255) / 255f, g.coerceIn(0, 255) / 255f, b.coerceIn(0, 255) / 255f)
}

data class TabStep(val font: Int, val padH: Int, val padV: Int)

val tabSteps = listOf(
    TabStep(10, 7, 2),
    TabStep(11, 8, 3),
    TabStep(12, 10, 4),
    TabStep(15, 13, 6),
    TabStep(18, 16, 8)
)

val tabStepNames = listOf("Smaller", "Small", "Normal", "Large", "Larger")

val messageFonts = listOf(10, 11, 12, 13, 14, 15, 16, 18, 20, 22, 24, 28)
val messageHeights = listOf(0, 2, 4, 6, 8, 10, 12, 14, 16, 20, 24, 28, 32)
