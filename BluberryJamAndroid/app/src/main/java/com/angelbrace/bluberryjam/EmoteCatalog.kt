package com.angelbrace.bluberryjam

import android.content.Context
import org.json.JSONArray
import java.io.File
import java.util.Locale

// Channel files, live channel names, bundled emoji, and ascii — same shape as the PC emote picker.
object EmoteCatalog {
    data class Tile(
        val group: String,
        val category: String,
        val name: String,
        val token: String,
        val picture: String?
    )

    private var embedded: Map<String, String> = emptyMap()
    private var asciiTiles: List<Tile> = emptyList()
    private var emojiTiles: List<Tile> = emptyList()

    fun reload(emotesDir: File) {
        val map = LinkedHashMap<String, String>()
        if (emotesDir.isDirectory) {
            emotesDir.listFiles()?.forEach { file ->
                if (!file.isFile) return@forEach
                val stem = file.nameWithoutExtension
                val mark = stem.indexOf("__")
                if (mark <= 0) return@forEach
                val name = stem.substring(0, mark)
                val existing = map[name]
                if (existing == null || prefer(file.absolutePath, existing)) {
                    map[name] = file.absolutePath
                }
            }
        }
        embedded = map
    }

    fun loadAscii(context: Context, dataRoot: File): List<Tile> {
        val outFile = File(dataRoot, "ascii_emotes.txt")
        if (!outFile.exists()) {
            try {
                context.assets.open("ascii_emotes.txt").use { input ->
                    outFile.parentFile?.mkdirs()
                    outFile.outputStream().use { output -> input.copyTo(output) }
                }
            } catch (_: Exception) {
            }
        }
        asciiTiles = readAscii(outFile)
        return asciiTiles
    }

    fun loadEmoji(context: Context): List<Tile> {
        if (emojiTiles.isNotEmpty()) return emojiTiles
        emojiTiles = try {
            val raw = context.assets.open("emoji.json").bufferedReader().use { it.readText() }
            parseEmoji(JSONArray(raw))
        } catch (_: Exception) {
            emptyList()
        }
        return emojiTiles
    }

    fun embeddedTiles(): List<Tile> =
        embedded.entries
            .sortedBy { it.key.lowercase(Locale.US) }
            .map { (name, path) -> Tile("Embedded", "Embedded", name, name, path) }

    fun channelTiles(network: Map<String, String>): List<Tile> {
        val seen = HashSet<String>(embedded.keys.map { it.lowercase(Locale.US) })
        val out = ArrayList<Tile>(embedded.size + network.size)
        out.addAll(embeddedTiles())
        network.entries
            .sortedBy { it.key.lowercase(Locale.US) }
            .forEach { (name, url) ->
                if (!seen.add(name.lowercase(Locale.US))) return@forEach
                out.add(Tile("Channel", "Channel", name, name, url))
            }
        return out
    }

    fun emojiCategories(): List<String> =
        emojiTiles.map { it.category }.distinct()

    fun asciiCategories(): List<String> =
        asciiTiles.map { it.category }.distinct()

    fun matches(tile: Tile, query: String): Boolean {
        val q = query.trim()
        if (q.isEmpty()) return true
        return tile.name.contains(q, true)
            || tile.token.contains(q, true)
            || tile.category.contains(q, true)
    }

    fun giftBadge(count: Int): String? {
        if (count <= 0) return null
        var bestTier = 0
        var best: String? = null
        embedded.keys.forEach { name ->
            val tier = giftTier(name)
            if (tier in 1..count && tier >= bestTier) {
                bestTier = tier
                best = name
            }
        }
        return best?.let { fileFor(it) }
    }

    private fun giftTier(name: String): Int {
        val stem = name.trim()
        if (stem.startsWith("Gifter Leader", true)) return 0
        if (stem.startsWith("Sub Gifter", true)) return 1
        val space = stem.indexOf(' ')
        if (space <= 0) return 0
        val tier = stem.substring(0, space).toIntOrNull() ?: return 0
        return if (stem.contains("Gift Sub", true)) tier else 0
    }

    fun fileFor(name: String): String? {
        val key = name.trim()
        if (key.isEmpty()) return null
        embedded[key]?.let { return it }
        return embedded.entries.firstOrNull { it.key.equals(key, true) }?.value
    }

    fun pictureFor(tile: Tile, network: Map<String, String>): String? =
        tile.picture ?: network[tile.token] ?: network.entries.firstOrNull { it.key.equals(tile.token, true) }?.value

    private fun prefer(file: String, existing: String): Boolean =
        file.endsWith(".gif", true) && !existing.endsWith(".gif", true)

    private fun readAscii(path: File): List<Tile> {
        if (!path.isFile) return emptyList()
        val tiles = ArrayList<Tile>()
        var category = "ASCII"
        path.readLines().forEach { line ->
            val trimmed = line.trim()
            if (trimmed.startsWith("###") && trimmed.endsWith("###")) {
                category = trimmed.trim('#').trim().ifEmpty { "ASCII" }
                return@forEach
            }
            if (!trimmed.startsWith("|")) return@forEach
            val parts = trimmed.split('|').map { it.trim() }.filter { it.isNotEmpty() }
            if (parts.size < 2) return@forEach
            val glyph = parts[1].replace("\\\\", "\\")
            if (glyph.isEmpty()) return@forEach
            tiles.add(Tile("ASCII", category, parts[0], glyph, null))
        }
        return tiles
    }

    private fun parseEmoji(array: JSONArray): List<Tile> {
        val rows = ArrayList<Pair<Int, Tile>>()
        for (i in 0 until array.length()) {
            val item = array.optJSONObject(i) ?: continue
            val retired = item.optString("obsoleted_by", "")
            if (retired.isNotEmpty()) continue
            if (item.has("has_img_google") && !item.optBoolean("has_img_google", true)) continue
            val unified = item.optString("unified", "")
            if (unified.isEmpty()) continue
            val token = unicode(unified)
            if (token.isEmpty()) continue
            var category = item.optString("category", "Emoji").ifBlank { "Emoji" }
            var name = item.optString("short_name", token).replace('_', ' ')
            val order = if (item.has("sort_order")) item.optInt("sort_order", Int.MAX_VALUE) else Int.MAX_VALUE
            rows.add(order to Tile("Emoji", category, name, token, null))
        }
        return rows.sortedBy { it.first }.map { it.second }.distinctBy { it.token }
    }

    private fun unicode(unified: String): String {
        val out = StringBuilder()
        unified.split('-').forEach { part ->
            val code = part.toIntOrNull(16) ?: return@forEach
            out.appendCodePoint(code)
        }
        return out.toString()
    }
}