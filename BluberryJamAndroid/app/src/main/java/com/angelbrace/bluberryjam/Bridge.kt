package com.angelbrace.bluberryjam

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Color
import android.view.View
import android.webkit.CookieManager
import android.webkit.JavascriptInterface
import android.webkit.ConsoleMessage
import android.webkit.RenderProcessGoneDetail
import android.webkit.WebChromeClient
import android.webkit.WebResourceError
import android.webkit.WebResourceRequest
import android.webkit.WebResourceResponse
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebViewClient

private const val DESKTOP_AGENT =
    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36"

class JsBridge(private val store: DuoStore) {
    @JavascriptInterface
    fun postMessage(json: String) {
        store.post(json)
    }
}

@SuppressLint("SetJavaScriptEnabled")
fun chatWebView(context: Context, store: DuoStore): WebView {
    return WebView(context).apply {
        setBackgroundColor(Color.parseColor("#0E0E10"))
        settings.javaScriptEnabled = true
        settings.domStorageEnabled = true
        settings.mediaPlaybackRequiresUserGesture = false
        settings.mixedContentMode = WebSettings.MIXED_CONTENT_COMPATIBILITY_MODE
        settings.userAgentString = DESKTOP_AGENT
        settings.useWideViewPort = true
        settings.loadWithOverviewMode = false
        settings.loadsImagesAutomatically = true
        settings.javaScriptCanOpenWindowsAutomatically = false
        settings.setSupportZoom(true)
        settings.builtInZoomControls = true
        settings.displayZoomControls = false
        setRendererPriorityPolicy(WebView.RENDERER_PRIORITY_IMPORTANT, false)
        CookieManager.getInstance().setAcceptCookie(true)
        CookieManager.getInstance().setAcceptThirdPartyCookies(this, true)
        addJavascriptInterface(JsBridge(store), "BluberryJamAndroid")
        addOnAttachStateChangeListener(object : View.OnAttachStateChangeListener {
            override fun onViewAttachedToWindow(v: View) = store.viewAttached(this@apply)
            override fun onViewDetachedFromWindow(v: View) {}
        })
        webChromeClient = object : WebChromeClient() {
            override fun onConsoleMessage(consoleMessage: ConsoleMessage): Boolean {
                val level = consoleMessage.messageLevel()
                if (level == ConsoleMessage.MessageLevel.ERROR || level == ConsoleMessage.MessageLevel.WARNING) {
                    store.record("Console ${level.name}: ${consoleMessage.message()} (${consoleMessage.sourceId()}:${consoleMessage.lineNumber()})")
                }
                return true
            }

            override fun onReceivedTitle(view: WebView?, title: String?) {
                store.record("Page title: ${title.orEmpty()} ${view?.url.orEmpty()}")
            }

            override fun onProgressChanged(view: WebView?, newProgress: Int) {
                if (newProgress == 100) store.record("Page finished loading ${view?.url.orEmpty()}")
            }
        }
        webViewClient = object : WebViewClient() {
            override fun onPageFinished(view: WebView, url: String?) {
                store.pageEvent(view, "done", url)
                try {
                    val script = view.context.assets.open("scraper.js").bufferedReader().use { it.readText() }
                    view.evaluateJavascript(script, null)
                    store.pageEvent(view, "scraper", url)
                } catch (ex: Exception) {
                    store.pageEvent(view, "scraper-failed", ex.message)
                }
            }

            override fun onReceivedError(view: WebView, request: WebResourceRequest, error: WebResourceError) {
                if (!request.isForMainFrame) return
                store.pageEvent(view, "error", "${error.errorCode} ${error.description} ${request.url}")
            }

            override fun onReceivedHttpError(view: WebView, request: WebResourceRequest, errorResponse: WebResourceResponse) {
                if (!request.isForMainFrame) return
                store.pageEvent(view, "http", "${errorResponse.statusCode} ${request.url}")
            }

            override fun onRenderProcessGone(view: WebView, detail: RenderProcessGoneDetail): Boolean {
                store.record("Renderer stopped. crashed=${detail.didCrash()} url=${view.url.orEmpty()}")
                return true
            }
        }
    }
}
