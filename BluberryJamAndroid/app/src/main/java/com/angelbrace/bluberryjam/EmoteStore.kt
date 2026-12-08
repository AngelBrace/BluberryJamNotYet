package com.angelbrace.bluberryjam

import android.net.Uri
import okhttp3.OkHttpClient
import okhttp3.Request
import java.io.File
import java.security.MessageDigest
import java.util.Locale
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.Executors
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger

// Same on-disk layout as the Windows EmoteStore: BluberryJam/Emotes/name__key.ext
object EmoteStore {
    private val http = OkHttpClient.Builder()
        .connectTimeout(20, TimeUnit.SECONDS)
        .readTimeout(30, TimeUnit.SECONDS)
        .build()
    private val index = ConcurrentHashMap<String, String>()
    private val pending = ConcurrentHashMap.newKeySet<String>()
    private val queue = LinkedBlockingQueue<Job>()
    private val workers = Executors.newFixedThreadPool(4)
    @Volatile
    private var started = false
    private var folder: File = File(".")

    var onSaved: (() -> Unit)? = null

    data class SaveResult(val saved: Int, val already: Int, val missed: Int)

    private data class Job(
        val key: String,
        val name: String,
        val source: String,
        val fetch: String,
        val notify: Boolean = false
    )

    fun start(emotesDir: File) {
        folder = emotesDir.apply { mkdirs() }
        index.clear()
        if (!emotesDir.isDirectory) return
        emotesDir.listFiles()?.forEach { file ->
            if (!file.isFile || file.name.endsWith(".part")) return@forEach
            val key = keyFromFile(file.name)
            if (key.isNotEmpty()) index[key] = file.absolutePath
        }
        if (started) return
        started = true
        repeat(4) {
            workers.execute {
                while (true) {
                    val job = try {
                        queue.take()
                    } catch (_: InterruptedException) {
                        break
                    }
                    val saved = save(job)
                    if (saved) pending.remove(job.key)
                    if (saved && job.notify) onSaved?.invoke()
                }
            }
        }
    }

    fun allowed(url: String): Boolean {
        if (!url.startsWith("http", true)) return false
        val host = runCatching { Uri.parse(url).host?.lowercase(Locale.US) }.getOrNull() ?: return false
        if (host == "giphy.com" || host.endsWith(".giphy.com")) return true
        if (host.endsWith(".jtvnw.net")) return true
        if (host.contains("betterttv.net")) return true
        if (host.contains("frankerfacez.com")) return true
        if (host.contains("7tv.app")) return true
        return false
    }

    fun localUri(src: String): String? {
        if (!src.startsWith("http", true)) return null
        val key = tryKey(src)?.first ?: return null
        val path = index[key] ?: return null
        val file = File(path)
        return if (file.isFile) file.absolutePath else null
    }

    fun ensure(src: String, name: String) {
        if (!allowed(src)) return
        val (key, fetch) = tryKey(src) ?: return
        index[key]?.let { if (File(it).isFile) return }
        if (!pending.add(key)) return
        queue.offer(Job(key, safeName(name), src, fetch, notify = true))
    }

    fun ensureFromMessage(msg: ChatMessage) {
        msg.parts.forEach { part ->
            val src = part.src
            if (src.isBlank() || !allowed(src)) return@forEach
            val name = part.alt.ifBlank { part.content }.ifBlank { "emote" }
            ensure(src, name)
        }
        msg.badges.forEach { badge ->
            val src = badge.src
            if (src.isBlank() || !allowed(src)) return@forEach
            ensure(src, badge.alt.ifBlank { "badge" })
        }
    }

    fun downloadAll(items: List<Pair<String, String>>, progress: ((Int, Int) -> Unit)? = null): SaveResult {
        var saved = 0
        var already = 0
        var missed = 0
        val jobs = ArrayList<Job>()
        val seen = HashSet<String>()
        for ((name, url) in items) {
            val src = url.trim()
            if (src.isEmpty() || !src.startsWith("http", true)) continue
            val (key, fetch) = tryKey(src) ?: continue
            if (!seen.add(key)) continue
            if (index[key]?.let { File(it).isFile } == true) {
                already++
                continue
            }
            jobs.add(Job(key, safeName(name), src, fetch, notify = false))
        }
        val total = jobs.size
        jobs.forEachIndexed { i, job ->
            if (save(job)) saved++ else missed++
            progress?.invoke(i + 1, total)
        }
        if (saved > 0) onSaved?.invoke()
        return SaveResult(saved, already, missed)
    }

    private fun save(job: Job): Boolean {
        index[job.key]?.let { if (File(it).isFile) return true }
        val bytes = fetch(job.fetch) ?: if (job.fetch != job.source) fetch(job.source) else null
        if (bytes == null || bytes.isEmpty() || bytes.size > 8_000_000) return false
        val ext = extension(bytes, job.fetch)
        val path = File(folder, "${job.name}__${job.key}$ext")
        val partial = File(path.parentFile, path.name + ".part")
        try {
            folder.mkdirs()
            partial.writeBytes(bytes)
            if (path.exists()) path.delete()
            partial.renameTo(path)
            index[job.key] = path.absolutePath
            return true
        } catch (_: Exception) {
            partial.delete()
            return false
        }
    }

    private fun fetch(url: String): ByteArray? {
        return try {
            val request = Request.Builder().url(url).get().build()
            http.newCall(request).execute().use { response ->
                if (!response.isSuccessful) return null
                response.body?.bytes()
            }
        } catch (_: Exception) {
            null
        }
    }

    private fun tryKey(src: String): Pair<String, String>? {
        var key = ""
        var fetch = src
        tryId(src, "/emoticons/v2/")?.let { id ->
            key = "twitch-$id"
            fetch = preferScale(src, "2.0", "1.0", "3.0", "4.0")
            return key to fetch
        }
        if (src.contains("betterttv.net", true)) {
            tryId(src, "/emote/")?.let { id ->
                key = "bttv-$id"
                fetch = preferScale(src, "2x", "1x", "3x")
                return key to fetch
            }
        }
        if (src.contains("frankerfacez.com", true)) {
            (tryId(src, "/emote/") ?: tryId(src, "/emoticon/"))?.let { id ->
                key = "ffz-$id"
                fetch = preferScale(src, "2", "1", "4")
                return key to fetch
            }
        }
        if (src.contains("7tv.app", true)) {
            tryId(src, "/emote/")?.let { id ->
                key = "7tv-$id"
                fetch = preferScale(src, "2x.png", "1x.webp", "2x.webp", "1x.png", "3x.webp", "4x.webp")
                return key to fetch
            }
        }
        tryId(src, "/badges/v1/")?.let { id ->
            key = "badge-$id"
            fetch = preferScale(src, "2", "1", "3", "4")
            return key to fetch
        }
        if (src.contains("badge", true)) {
            key = "badge-${shortHash(stripScale(src))}"
            return key to src
        }
        key = "img-${shortHash(src)}"
        return key to src
    }

    private fun tryId(src: String, marker: String): String? {
        val index = src.indexOf(marker, ignoreCase = true)
        if (index < 0) return null
        val start = index + marker.length
        if (start >= src.length) return null
        var end = start
        while (end < src.length && src[end] != '/' && src[end] != '?' && src[end] != '#') end++
        if (end == start) return null
        return src.substring(start, end)
    }

    private fun lastSegment(src: String): String {
        var path = src
        val query = path.indexOf('?')
        if (query >= 0) path = path.substring(0, query)
        val slash = path.lastIndexOf('/')
        return if (slash < 0) path else path.substring(slash + 1)
    }

    private fun withLastSegment(src: String, segment: String): String {
        val query = src.indexOf('?')
        val path = if (query >= 0) src.substring(0, query) else src
        val tail = if (query >= 0) src.substring(query) else ""
        val slash = path.lastIndexOf('/')
        if (slash < 0) return src
        return path.substring(0, slash + 1) + segment + tail
    }

    private fun preferScale(src: String, preferred: String, vararg sizes: String): String {
        val last = lastSegment(src)
        for (size in sizes) {
            if (last.equals(size, true)) return withLastSegment(src, preferred)
        }
        return src
    }

    private fun stripScale(src: String): String {
        val last = lastSegment(src)
        if (last in listOf("1", "2", "3", "4", "1.0", "2.0", "3.0", "1x", "2x", "3x")) {
            return src.substring(0, src.lastIndexOf('/'))
        }
        return src
    }

    private fun shortHash(text: String): String {
        val digest = MessageDigest.getInstance("SHA-256").digest(text.toByteArray(Charsets.UTF_8))
        return digest.take(4).joinToString("") { "%02x".format(it) }
    }

    private fun safeName(name: String): String {
        val bad = charArrayOf('\\', '/', ':', '*', '?', '"', '<', '>', '|')
        val cleaned = buildString {
            for (ch in name) {
                if (ch == '_' || ch in bad) continue
                append(ch)
                if (length >= 40) break
            }
        }.trim().trim('.')
        return cleaned.ifEmpty { "emote" }
    }

    private fun keyFromFile(fileName: String): String {
        val stem = fileName.substringBeforeLast('.')
        val split = stem.lastIndexOf("__")
        if (split < 0 || split + 2 >= stem.length) return ""
        return stem.substring(split + 2)
    }

    private fun extension(bytes: ByteArray, url: String): String {
        if (bytes.size >= 3 && bytes[0] == 0x47.toByte() && bytes[1] == 0x49.toByte() && bytes[2] == 0x46.toByte()) return ".gif"
        if (bytes.size >= 4 && bytes[0] == 0x89.toByte() && bytes[1] == 0x50.toByte()) return ".png"
        if (bytes.size >= 2 && bytes[0] == 0xFF.toByte() && bytes[1] == 0xD8.toByte()) return ".jpg"
        val path = url.substringBefore('?').lowercase(Locale.US)
        return when {
            path.endsWith(".gif") -> ".gif"
            path.endsWith(".webp") -> ".webp"
            path.endsWith(".jpg") || path.endsWith(".jpeg") -> ".jpg"
            path.endsWith(".png") -> ".png"
            else -> ".png"
        }
    }
}