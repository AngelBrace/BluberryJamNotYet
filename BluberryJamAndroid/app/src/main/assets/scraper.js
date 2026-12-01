(function () {
  if (window.__bluberryJam) return;
  window.__bluberryJam = true;

  const seenLines = new Set();
  const seenLimit = 5000;

  function freshLine(user, time, text) {
    const key = user + "\u001f" + time + "\u001f" + text;
    if (seenLines.has(key)) return false;
    seenLines.add(key);
    if (seenLines.size > seenLimit) seenLines.delete(seenLines.values().next().value);
    return true;
  }

  function send(msg) {
    const json = JSON.stringify(msg);
    if (window.BluberryJamAndroid && window.BluberryJamAndroid.postMessage) window.BluberryJamAndroid.postMessage(json);
    else if (window.chrome && window.chrome.webview) window.chrome.webview.postMessage(json);
  }

  function clean(s) { return (s || "").replace(/\s+/g, " ").trim(); }

  let stampCursor = null;

  function pad(n) { return String(n).padStart(2, "0"); }

  function formatStamp(date) {
    return date.getFullYear() + "-" + pad(date.getMonth() + 1) + "-" + pad(date.getDate())
      + " " + pad(date.getHours()) + ":" + pad(date.getMinutes()) + ":" + pad(date.getSeconds());
  }

  function epochDate(value) {
    let n = typeof value === "string" ? Number(value) : value;
    if (typeof n !== "number" || !isFinite(n) || n < 1e9) return null;
    while (n > 1e14) n = n / 1000;
    if (n < 1e12) n = n * 1000;
    const date = new Date(n);
    const year = date.getFullYear();
    if (isNaN(date.getTime()) || year < 2020 || year > 2100) return null;
    return date;
  }

  function propsDate(props) {
    if (!props || typeof props !== "object") return null;
    const bags = [props, props.message, props.msg, props.data];
    for (const bag of bags) {
      if (!bag || typeof bag !== "object") continue;
      for (const field of ["timestamp", "sentAt", "tmiSentTs", "tmi-sent-ts"]) {
        if (!(field in bag)) continue;
        const value = bag[field];
        if (value instanceof Date && !isNaN(value.getTime())) return value;
        const date = epochDate(value);
        if (date) return date;
      }
    }
    return null;
  }

  function readHost(node) {
    if (!node || node.nodeType !== 1) return null;
    try {
      const own = epochDate(node.timestamp) || epochDate(node.data?.timestamp);
      if (own) return own;
      for (const name of ["timestamp", "datetime", "data-timestamp"]) {
        const date = epochDate(node.getAttribute?.(name));
        if (date) return date;
      }
      for (const key of Object.keys(node)) {
        if (!key.startsWith("__reactFiber$") && !key.startsWith("__reactProps$") && !key.startsWith("__reactInternalInstance$"))
          continue;
        let fiber = node[key];
        for (let i = 0; fiber && i < 14; i++) {
          const found = propsDate(fiber.memoizedProps || fiber.pendingProps || fiber);
          if (found) return found;
          fiber = fiber.return;
        }
      }
    } catch (e) {}
    return null;
  }

  function clockCandidates(day, hour, minute, second) {
    const hours = hour >= 13 ? [hour] : hour === 12 ? [0, 12] : [hour, hour + 12];
    const found = [];
    for (const h of hours) {
      found.push(new Date(day.getFullYear(), day.getMonth(), day.getDate(), h, minute, second, 0));
      found.push(new Date(day.getFullYear(), day.getMonth(), day.getDate() + 1, h, minute, second, 0));
    }
    return found;
  }

  function chooseClock(hour, minute, second) {
    const now = new Date();
    const day = new Date(now.getFullYear(), now.getMonth(), now.getDate());
    const previous = stampCursor ? stampCursor.getTime() : null;
    let best = null;
    let bestScore = Infinity;
    for (const candidate of clockCandidates(day, hour, minute, second)) {
      const future = candidate.getTime() - now.getTime() - 2 * 60 * 1000;
      let score;
      if (previous == null)
        score = future > 0 ? future + 1e12 : Math.abs(now.getTime() - candidate.getTime());
      else {
        const deltaMin = (candidate.getTime() - previous) / 60000;
        score = deltaMin >= -90 ? Math.abs(deltaMin) : Math.abs(deltaMin) + 1440;
        if (future > 0) score += 1e9;
      }
      if (score < bestScore) {
        bestScore = score;
        best = candidate;
      }
    }
    return best;
  }

  function parseVisible(text) {
    const raw = clean(text).replace(/\u202f/g, " ").replace(/\u00a0/g, " ");
    if (!raw) return null;
    const relative = raw.match(/^(\d+)\s+(second|minute|hour|day)s?\s+ago$/i);
    if (relative) {
      const n = Number(relative[1]);
      const unit = relative[2].toLowerCase();
      const date = new Date();
      if (unit.startsWith("second")) date.setSeconds(date.getSeconds() - n);
      else if (unit.startsWith("minute")) date.setMinutes(date.getMinutes() - n);
      else if (unit.startsWith("hour")) date.setHours(date.getHours() - n);
      else date.setDate(date.getDate() - n);
      return date;
    }
    const full = raw.match(/^(\d{4})-(\d{2})-(\d{2})[ T](\d{1,2}):(\d{2})(?::(\d{2}))?$/);
    if (full)
      return new Date(+full[1], +full[2] - 1, +full[3], +full[4], +full[5], +(full[6] || 0));
    const clock = raw.match(/^(\d{1,2}):(\d{2})(?::(\d{2}))?\s*([ap])\.?\s*m\.?$/i);
    if (clock) {
      let h = +clock[1] % 12;
      if (clock[4].toLowerCase() === "p") h += 12;
      const now = new Date();
      const date = new Date(now.getFullYear(), now.getMonth(), now.getDate(), h, +clock[2], +(clock[3] || 0));
      if (stampCursor && date.getTime() < stampCursor.getTime() - 3 * 60 * 60 * 1000)
        date.setDate(date.getDate() + 1);
      if (!stampCursor && date.getTime() > now.getTime() + 2 * 60 * 1000)
        date.setDate(date.getDate() - 1);
      return date;
    }
    const bare = raw.match(/^(\d{1,2}):(\d{2})(?::(\d{2}))?$/);
    if (!bare) return null;
    const hour = +bare[1];
    const minute = +bare[2];
    if (hour > 23 || minute > 59) return null;
    return chooseClock(hour, minute, +(bare[3] || 0));
  }

  function remember(date) {
    if (date && !isNaN(date.getTime())) stampCursor = date;
    return date;
  }

  function visibleClock(el) {
    if (!el) return "";
    return clean(el.getAttribute?.("aria-label")) || clean(el.getAttribute?.("title")) || clean(el.textContent);
  }

  function lineStamp(roots, visibleText) {
    const list = Array.isArray(roots) ? roots : [roots];
    for (const root of list) {
      if (!root || root.nodeType !== 1) continue;
      const exact = readHost(root);
      if (exact) return formatStamp(remember(exact));
      const nodes = root.querySelectorAll?.("[timestamp], time, [datetime]") || [];
      for (const node of nodes) {
        const found = readHost(node);
        if (found) return formatStamp(remember(found));
      }
    }
    const parsed = parseVisible(visibleText);
    if (parsed) return formatStamp(remember(parsed));
    return formatStamp(remember(new Date()));
  }

  function watchTwitch(once) {
    let sent = 0;
    function isBadgeImage(el) {
      return !!el.closest?.(".chat-badge, .chat-line__message--badges, [data-a-target='chat-badge']");
    }

    function isMention(el) {
      return el.classList?.contains("mention-fragment")
        || el.classList?.contains("mention")
        || el.getAttribute?.("data-a-target") === "chat-message-mention";
    }

    function emoteName(img) {
      return clean(img.getAttribute("alt"))
        || clean(img.getAttribute("title"))
        || clean(img.closest("button")?.getAttribute("aria-label"))
        || "emote";
    }

    function imageSrc(img) {
      return img.currentSrc || img.src || img.getAttribute("src") || "";
    }

    function addImage(img, parts, badges, seenSrc) {
      const src = imageSrc(img);
      if (!src.startsWith("http")) return;
      const alt = img.getAttribute("alt") || img.getAttribute("title") || "";
      const altL = alt.toLowerCase();
      const cls = (img.className || "").toString().toLowerCase();
      const badge = isBadgeImage(img)
        || !!img.closest?.("[data-a-target='chat-badge-carousel']")
        || cls.includes("badge")
        || src.includes("badge")
        || altL.includes("subscriber")
        || altL.includes("moderator")
        || altL.includes("vip")
        || altL.includes("badge")
        || altL.includes("year")
        || altL.includes("month");
      if (badge) {
        if (seenSrc.has(src)) return;
        seenSrc.add(src);
        badges.push({ Src: src, Alt: alt || "badge" });
        return;
      }
      const emote = cls.includes("emote")
        || cls.includes("chat-image")
        || !!img.closest?.(".chat-image__container, .chat-image-wrapper, .chat-line__message--emote-button");
      if (!emote) return;
      parts.push({ Type: "emote", Src: src, Alt: alt || emoteName(img) });
    }

    function walkMessage(node, parts, badges, seenSrc) {
      if (!node) return;
      if (node.nodeType === 3) {
        const parent = node.parentElement;
        if (parent?.closest(".chat-badge, .chat-line__message--badges, [data-a-target='chat-badge'], .chat-line__username-container, .chat-line__timestamp"))
          return;
        const t = clean(node.textContent);
        if (t && t !== ":") parts.push({ Type: "text", Content: t });
        return;
      }
      if (node.nodeType !== 1) return;
      if (node.matches?.(".chat-line__timestamp, [data-a-target='chat-timestamp'], .chat-author__display-name, .chat-line__username, [data-a-target='chat-message-username']"))
        return;
      const marker = (node.getAttribute?.("data-a-target") || "") + " " + (node.getAttribute?.("data-test-selector") || "");
      if (/reply/i.test(marker) && !node.matches?.(".chat-line__message, [data-a-target='chat-line-message']"))
        return;
      if (node.tagName === "IMG") {
        addImage(node, parts, badges, seenSrc);
        return;
      }
      if (isMention(node) && !node.parentElement?.closest(".mention-fragment, .mention, [data-a-target='chat-message-mention']")) {
        const t = clean(node.textContent);
        if (t) parts.push({ Type: "text", Content: t });
        return;
      }
      if (node.classList?.contains("text-fragment")
          && !node.querySelector(".mention-fragment, .mention, [data-a-target='chat-message-mention'], img")) {
        const t = clean(node.textContent);
        if (t) parts.push({ Type: "text", Content: t });
        return;
      }
      for (const child of node.childNodes) walkMessage(child, parts, badges, seenSrc);
    }

    function insideReply(node) {
      let current = node;
      for (let i = 0; current && i < 8; i++) {
        const marker = (current.getAttribute?.("data-a-target") || "") + " " + (current.getAttribute?.("data-test-selector") || "");
        if (/reply/i.test(marker)) return true;
        current = current.parentElement;
      }
      return false;
    }

    function userElement(line) {
      const names = line.querySelectorAll(".chat-author__display-name, .chat-line__username, [data-a-target='chat-message-username']");
      for (const name of names) {
        if (insideReply(name)) continue;
        const text = clean(name.textContent).replace(/^@/, "");
        if (text) return name;
      }
      return null;
    }

    function rgbHex(raw) {
      const rgb = (raw || "").match(/^rgba?\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)/i);
      if (!rgb) return "";
      const hex = n => Number(n).toString(16).padStart(2, "0");
      return ("#" + hex(rgb[1]) + hex(rgb[2]) + hex(rgb[3])).toUpperCase();
    }

    function nickColor(el, line) {
      if (!el) return "";
      const styled = el.querySelector?.(".chat-author__display-name, [style*='color']") || el;
      const inline = (styled.getAttribute("style") || "").match(/(?:^|;)\s*color\s*:\s*([^;]+)/i);
      const raw = inline ? inline[1].trim() : (getComputedStyle(styled).color || "");
      const hex = rgbHex(raw);
      if (!hex) return "";
      if (!inline) {
        // A name with no color of its own inherits the page text color, dark or light.
        const page = rgbHex(getComputedStyle(line || document.body).color || "");
        if (lightHex(hex) || hex === page) return "";
      }
      return hex;
    }

    function lightHex(hex) {
      const r = parseInt(hex.slice(1, 3), 16);
      const g = parseInt(hex.slice(3, 5), 16);
      const b = parseInt(hex.slice(5, 7), 16);
      return (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255 > 0.9;
    }

    function handleLine(line) {
      if (!line || line.dataset.dc) return;
      if (line.closest?.(".user-notice-line, [data-test-selector='user-notice-line'], [data-a-target='user-notice-line']"))
        return;

      const nameEl = userElement(line);
      const user = nameEl ? clean(nameEl.textContent).replace(/^@/, "") : "";
      if (!user) return;

      const parts = [];
      const badges = [];
      const seenSrc = new Set();
      line.querySelectorAll("img.chat-badge, [data-a-target='chat-badge-carousel'] img, [data-a-target='chat-badge'] img, .chat-line__message--badges img").forEach(img => {
        addImage(img, parts, badges, seenSrc);
      });
      const body = line.querySelector("[data-a-target='chat-line-message-body'], [data-test-selector='chat-line-message-body']");
      walkMessage(body || line, parts, badges, seenSrc);
      if (parts.length === 0 && badges.length === 0) return;
      line.dataset.dc = "1";
      const reply = replyInfo(line);
      let text = clean(parts.map(p => p.Type === "text" ? p.Content : p.Alt).join(" ")).replace(/\s+([,.:;!?])/g, "$1");
      if (reply.user) {
        const escaped = reply.user.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
        if (!new RegExp("@" + escaped + "(?![A-Za-z0-9_])", "i").test(text)) {
          const mention = "@" + reply.user;
          text = text ? mention + " " + text : mention;
          parts.unshift({ Type: "text", Content: mention });
        }
      }
      const timeEl = line.querySelector(".chat-line__timestamp, time, [data-a-target='chat-timestamp']");
      const time = lineStamp([line, timeEl], visibleClock(timeEl));
      if (!freshLine(user, time, text)) return;

      const yearMatch = (line.textContent || "").match(/(\d+)-Year/i);

      const payload = {
        Platform: "twitch",
        User: user,
        Text: text,
        Time: time,
        NameColor: nickColor(nameEl, line),
        SubYears: yearMatch ? yearMatch[1] + "-Year" : "",
        Badges: badges,
        Parts: parts,
        ReplyUser: reply.user,
        ReplyText: reply.preview
      };
      if (user.toLowerCase() === "streamelements") payload.Kind = "streamelements";
      send(payload);
      sent++;
    }

    function replyInfo(line) {
      const reply = line.querySelector("[data-a-target='reply-line'], [data-test-selector='reply-line'], [data-a-target*='reply'], [data-test-selector*='reply'], .ffz--fix-reply-line");
      if (!reply) return { user: "", preview: "" };
      const nameEl = reply.querySelector(".chat-author__display-name, [data-a-target='chat-message-mention'], .mention-fragment");
      let user = clean(nameEl?.textContent).replace(/^@/, "");
      const body = reply.querySelector("[data-a-target='reply-line-message'], [data-test-selector='reply-line-message']");
      let preview = clean((body || reply).textContent).replace(/^Replying to\s*/i, "");
      if (user) {
        const escaped = user.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
        preview = preview.replace(new RegExp("^@?" + escaped + "\\s*:?\\s*", "i"), "");
      } else {
        const match = preview.match(/^@?([A-Za-z0-9_]+)\s*:?\s*/);
        if (match) {
          user = match[1];
          preview = preview.slice(match[0].length);
        }
      }
      return { user, preview };
    }

    const noticeSelector = ".user-notice-line, [data-test-selector='user-notice-line'], [data-a-target='user-notice-line']";

    function isSupportNotice(text) {
      if (!text) return false;
      if (/\braid(?:ing|ed|s)?\b/i.test(text) || /\bredeem(?:ed|s)?\b/i.test(text)) return false;
      if (/^an anonymous user\b/i.test(text)) return false;
      if (/\bgift(?:ed|ing)\b/i.test(text) && /\bsub/i.test(text)) return true;
      if (/^\S+\s+has subscribed for\b/i.test(text) && !/\bgift/i.test(text)) return false;
      return /\bsubscribed\b/i.test(text);
    }

    function supportUser(line) {
      const named = line.querySelector("[data-a-user], .chat-author__display-name, [data-a-target='chat-message-username']");
      if (!named) return "";
      const login = clean(named.getAttribute?.("data-a-user"));
      if (/^[A-Za-z0-9_]{1,25}$/.test(login)) return login;
      const shown = clean(named.textContent).replace(/^@/, "");
      return /^[A-Za-z0-9_]{1,25}$/.test(shown) ? shown : "";
    }

    function handleNotice(line) {
      if (!line || line.dataset.dcNotice) return;
      const text = clean(line.innerText || line.textContent);
      if (!text) return;
      const timeEl = line.querySelector("time, .chat-line__timestamp, [data-a-target='chat-timestamp']");
      const visible = visibleClock(timeEl);
      const parsed = parseVisible(visible);
      if (!once && parsed && Date.now() - parsed.getTime() > 20000) {
        line.dataset.dcNotice = "1";
        return;
      }
      line.dataset.dcNotice = "1";
      const support = isSupportNotice(text);
      const user = support ? supportUser(line) : "";
      if (once) {
        send({
          Platform: "twitch",
          User: user || "System",
          Text: text,
          Time: lineStamp([line, timeEl], visible)
        });
        sent++;
        return;
      }
      send({
        Kind: "system",
        Platform: "twitch",
        User: user,
        Text: text,
        Time: lineStamp([line, timeEl], visible),
        Support: support && !!user
      });
    }

    function collect(node) {
      if (!node || node.nodeType !== 1) return;
      const lineSelector = ".chat-line__message, [data-a-target='chat-line-message']";
      if (node.matches?.(lineSelector)) handleLine(node);
      node.querySelectorAll?.(lineSelector).forEach(handleLine);
      const parent = node.closest?.(lineSelector);
      if (parent) handleLine(parent);
      if (node.matches?.(noticeSelector)) handleNotice(node);
      node.querySelectorAll?.(noticeSelector).forEach(handleNotice);
      const notice = node.closest?.(noticeSelector);
      if (notice) handleNotice(notice);
    }

    const lineSelector = ".chat-line__message, [data-a-target='chat-line-message']";
    function scanPainted() {
      document.querySelectorAll(lineSelector).forEach(handleLine);
      document.querySelectorAll(noticeSelector).forEach(handleNotice);
    }

    if (once) {
      const started = Date.now();
      let marked = 0;
      let last = 0;
      const timer = setInterval(() => {
        scanPainted();
        if (sent !== marked) {
          marked = sent;
          last = Date.now();
        }
        const quiet = last > 0 && Date.now() - last > 800;
        const idle = last === 0 && Date.now() - started > 2500;
        if (quiet || idle || Date.now() - started > 8000) {
          clearInterval(timer);
          send({ Kind: "web-history", Platform: "twitch", Count: sent });
        }
      }, 400);
      scanPainted();
      return;
    }

    const obs = new MutationObserver(muts => {
      for (const m of muts) {
        for (const n of m.addedNodes) collect(n);
      }
    });

    obs.observe(document.documentElement, { childList: true, subtree: true });
    document.querySelectorAll(lineSelector).forEach(handleLine);
  }

  function watchYouTube() {
    const lineSelector = [
      "yt-live-chat-text-message-renderer",
      "yt-live-chat-paid-message-renderer",
      "yt-live-chat-paid-sticker-renderer",
      "yt-live-chat-membership-item-renderer",
      "yt-live-chat-viewer-engagement-message-renderer",
      "yt-live-chat-banner-renderer"
    ].join(", ");
    const observed = new WeakSet();

    function textOf(el) {
      if (!el) return "";
      const direct = clean(el.textContent);
      if (direct) return direct;
      return clean(el.shadowRoot?.textContent);
    }

    function find(el, selector) {
      if (!el) return null;
      return el.querySelector?.(selector) || el.shadowRoot?.querySelector(selector) || null;
    }

    function walk(node, parts) {
      if (!node) return;
      if (node.nodeType === 3) {
        const t = clean(node.textContent);
        if (t) parts.push({ Type: "text", Content: t });
        return;
      }
      if (node.nodeType !== 1 && node.nodeType !== 11) return;
      if (node.tagName === "IMG") {
        const src = node.currentSrc || node.src || node.getAttribute("src") || "";
        if (src.startsWith("http")) {
          parts.push({
            Type: "emote",
            Src: src,
            Alt: clean(node.getAttribute("alt")) || clean(node.getAttribute("shared-tooltip-text")) || "emote"
          });
        }
        return;
      }
      if (node.shadowRoot) walk(node.shadowRoot, parts);
      for (const child of node.childNodes) walk(child, parts);
    }

    function collectBadges(item) {
      const badges = [];
      const seen = new Set();
      const hosts = [];
      const take = (root) => {
        root?.querySelectorAll?.("yt-live-chat-author-badge-renderer, #chat-badges img, #author-badges img, #author-photo img, yt-img-shadow img")
          .forEach(el => hosts.push(el));
      };
      take(item);
      take(item.shadowRoot);
      for (const host of hosts) {
        const imgs = [];
        if (host.tagName === "IMG") imgs.push(host);
        host.querySelectorAll?.("img").forEach(img => imgs.push(img));
        host.shadowRoot?.querySelectorAll("img").forEach(img => imgs.push(img));
        for (const img of imgs) {
          const src = img.currentSrc || img.src || img.getAttribute("src") || "";
          if (!src.startsWith("http") || seen.has(src)) continue;
          seen.add(src);
          badges.push({ Src: src, Alt: clean(img.getAttribute("alt")) || "badge" });
        }
      }
      return badges;
    }

    function handleItem(item) {
      if (!item || item.nodeType !== 1 || item.dataset.dc || !item.matches?.(lineSelector)) return;

      const messageEl = find(item, "#message") || find(item, "#content") || find(item, "#header-subtext");
      const parts = [];
      const amount = textOf(find(item, "#purchase-amount"));
      if (amount) parts.push({ Type: "text", Content: amount });
      if (messageEl) walk(messageEl, parts);
      if (parts.length === 0) {
        const fallback = textOf(messageEl);
        if (fallback) parts.push({ Type: "text", Content: fallback });
      }
      const user = textOf(find(item, "#author-name"));
      if (!user || parts.length === 0) {
        if (!item.dataset.dcWait) {
          item.dataset.dcWait = "1";
          setTimeout(() => handleItem(item), 500);
        }
        return;
      }

      item.dataset.dc = "1";
      const text = clean(parts.map(p => p.Type === "text" ? p.Content : p.Alt).join(" "));
      const timeEl = find(item, "#timestamp") || find(item, "time");
      const time = lineStamp([item, timeEl], visibleClock(timeEl) || textOf(timeEl));
      if (!freshLine(user, time, text)) return;

      send({
        Platform: "youtube",
        User: user,
        Text: text,
        Time: time,
        SubYears: "",
        Badges: collectBadges(item),
        Parts: parts
      });
    }

    function visit(root, fn) {
      if (!root) return;
      if (root.nodeType === 1) fn(root);
      const list = root.querySelectorAll ? root.querySelectorAll("*") : [];
      for (const el of list) fn(el);
    }

    function scan(root) {
      visit(root, el => {
        if (el.matches?.(lineSelector)) handleItem(el);
        if (el.shadowRoot) scan(el.shadowRoot);
      });
    }

    function attach(root) {
      if (!root || observed.has(root)) return;
      observed.add(root);
      try { obs.observe(root, { childList: true, subtree: true }); } catch (e) {}
      visit(root, el => {
        if (el.shadowRoot) attach(el.shadowRoot);
      });
    }

    function messageHost(node) {
      let current = node;
      for (let i = 0; current && i < 8; i++) {
        if (current.nodeType === 1 && current.matches?.(lineSelector)) return current;
        const root = current.getRootNode?.();
        current = root && root.host ? root.host : current.parentElement;
      }
      return null;
    }

    const obs = new MutationObserver(muts => {
      for (const m of muts) {
        for (const n of m.addedNodes) {
          if (n.nodeType !== 1) continue;
          scan(n);
          if (n.shadowRoot) attach(n.shadowRoot);
          const host = messageHost(n);
          if (host) handleItem(host);
        }
      }
    });

    const originalAttach = Element.prototype.attachShadow;
    Element.prototype.attachShadow = function (init) {
      const root = originalAttach.call(this, init);
      attach(root);
      return root;
    };

    let historySent = false;
    let historyCount = 0;
    let lastLine = 0;
    const started = Date.now();
    function noteHistory() {
      if (historySent) return;
      historyCount++;
      lastLine = Date.now();
    }
    function finishHistory() {
      if (historySent) return;
      historySent = true;
      send({ Kind: "web-history", Platform: "youtube", Count: historyCount });
    }
    attach(document.documentElement);
    scan(document);
    let tries = 0;
    const timer = setInterval(() => {
      attach(document.documentElement);
      scan(document);
      tries++;
      const quiet = lastLine > 0 && Date.now() - lastLine > 900;
      const idle = lastLine === 0 && Date.now() - started > 2500;
      if (quiet || idle || historyCount >= 50 || tries >= 18 || Date.now() - started > 9000) {
        finishHistory();
        clearInterval(timer);
      }
    }, 500);
  }

  // The phone keeps reading the page until EventSub takes over; Windows reads it once.
  if (location.hostname.includes("twitch")) watchTwitch(!window.BluberryJamAndroid);
  else if (location.hostname.includes("youtube")) watchYouTube();
})();
