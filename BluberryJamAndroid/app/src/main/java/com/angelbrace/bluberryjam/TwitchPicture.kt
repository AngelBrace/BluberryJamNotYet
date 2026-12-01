package com.angelbrace.bluberryjam

import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder

object TwitchPicture {
    class Offline : Exception()

    fun playlist(channel: String): String {
        val name = channel.trim().trimStart('#').lowercase()
        val body = JSONObject()
            .put(
                "query",
                "query(\$login:String!){streamPlaybackAccessToken(channelName:\$login,params:{platform:\"web\",playerBackend:\"mediaplayer\",playerType:\"site\"}){value signature}}"
            )
            .put("variables", JSONObject().put("login", name))
        val conn = (URL("https://gql.twitch.tv/gql").openConnection() as HttpURLConnection).apply {
            requestMethod = "POST"
            setRequestProperty("Client-ID", "kimne78kx3ncx6brgo4mv6wki5h1ko")
            setRequestProperty("Content-Type", "application/json")
            doOutput = true
            connectTimeout = 15000
            readTimeout = 15000
        }
        try {
            conn.outputStream.use { it.write(body.toString().toByteArray(Charsets.UTF_8)) }
            val code = conn.responseCode
            val text = (if (code in 200..299) conn.inputStream else conn.errorStream)
                ?.bufferedReader()?.use { it.readText() }.orEmpty()
            if (code !in 200..299) throw IllegalStateException("refused")
            val token = JSONObject(text).getJSONObject("data").getJSONObject("streamPlaybackAccessToken")
            val value = URLEncoder.encode(token.getString("value"), "UTF-8").replace("+", "%20")
            val sig = URLEncoder.encode(token.getString("signature"), "UTF-8").replace("+", "%20")
            val playlist = "https://usher.ttvnw.net/api/channel/hls/$name.m3u8?allow_source=true&allow_audio_only=true&sig=$sig&token=$value"
            val check = (URL(playlist).openConnection() as HttpURLConnection).apply {
                requestMethod = "GET"
                setRequestProperty(
                    "User-Agent",
                    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36"
                )
                connectTimeout = 15000
                readTimeout = 15000
            }
            try {
                val listed = check.responseCode
                if (listed == 404) throw Offline()
                if (listed !in 200..299) throw IllegalStateException("playlist")
            } finally {
                check.disconnect()
            }
            return playlist
        } finally {
            conn.disconnect()
        }
    }
}
