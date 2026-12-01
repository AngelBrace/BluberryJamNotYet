package com.angelbrace.bluberryjam

import android.os.Build
import android.os.Bundle
import android.view.WindowManager
import android.webkit.WebView
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.DisposableEffect
import coil.ImageLoader
import coil.compose.LocalImageLoader
import coil.decode.GifDecoder
import coil.decode.ImageDecoderDecoder

class MainActivity : ComponentActivity() {
    private lateinit var store: DuoStore
    private lateinit var twitch: WebView
    private lateinit var youtube: WebView

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        store = DuoStore(applicationContext)
        store.load()
        twitch = chatWebView(this, store)
        youtube = chatWebView(this, store)
        store.attach(twitch, youtube)
        val loader = ImageLoader.Builder(this)
            .components {
                if (android.os.Build.VERSION.SDK_INT >= 28) add(ImageDecoderDecoder.Factory())
                else add(GifDecoder.Factory())
            }
            .build()
        if (Build.VERSION.SDK_INT >= 33) {
            requestPermissions(arrayOf(android.Manifest.permission.POST_NOTIFICATIONS), 41)
        }
        setContent {
            DisposableEffect(store.keepScreenOn) {
                if (store.keepScreenOn) window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
                else window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
                onDispose { }
            }
            CompositionLocalProvider(LocalImageLoader provides loader) {
                DuoApp(store, twitch, youtube)
            }
        }
        store.openSavedRooms()
    }

    override fun onResume() {
        super.onResume()
        if (::twitch.isInitialized) {
            twitch.onResume()
            youtube.onResume()
            store.resumeVideo()
        }
    }

    override fun onPause() {
        if (::twitch.isInitialized) {
            twitch.onPause()
            youtube.onPause()
            store.pauseVideo()
        }
        super.onPause()
    }

    override fun onDestroy() {
        if (::twitch.isInitialized) {
            twitch.destroy()
            youtube.destroy()
            store.destroyVideo()
            store.stopReaders()
            IrcHub.disconnect(applicationContext)
        }
        super.onDestroy()
    }
}
