// SwiftDL 下载助手：媒体嗅探（P2.1）+ 会话请求头透传（P2.2）+ HLS/DASH 合并下载（P2.3）。
// 只处理用户浏览器实际请求过的内容，不做付费墙或 DRM 绕过。
const API_BASE = "http://127.0.0.1:18765";
const MAX_CAPTURES = 100;
const MAX_HEADER_CACHE = 300;
const SEGMENT_PATTERN = /\.(ts|m4s)(\?|#|$)/i;
const MEDIA_PATTERN = /\.(m3u8|mpd|mp4|m4v|webm|mkv|mov|flv|mp3|m4a|aac|ogg|wav)(\?|#|$)/i;
const FORWARD_HEADER_NAMES = [
  "cookie",
  "referer",
  "origin",
  "user-agent",
  "authorization",
  "accept",
  "accept-language"
];
const SNIFF_TYPES = new Set(["media", "xmlhttprequest", "other", "main_frame"]);

// URL -> 浏览器真实发出的请求头，用于会话透传（service worker 休眠后会丢失，降级为 UA + Referer）。
const headerCache = new Map();
// 接管失败回退浏览器下载时，避免 onCreated 死循环。
const fallbackGuard = new Set();
// 串行化存储写入，避免并发事件互相覆盖。
let storageChain = Promise.resolve();

// 点击扩展图标直接打开侧边栏（旧版 Chromium 无此 API 时忽略）。
if (chrome.sidePanel?.setPanelBehavior) {
  chrome.sidePanel.setPanelBehavior({ openPanelOnActionClick: true }).catch(() => {});
}

function isLocalUrl(url) {
  return /^https?:\/\/(127\.0\.0\.1|localhost)(:|\/)/i.test(url);
}

function isHttpUrl(url) {
  return /^https?:\/\//i.test(url || "");
}

// ---------- 请求头捕获（P2.2） ----------

chrome.webRequest.onBeforeSendHeaders.addListener(
  (details) => {
    if (!isHttpUrl(details.url) || isLocalUrl(details.url)) return;

    const picked = {};
    for (const header of details.requestHeaders || []) {
      const name = header.name.toLowerCase();
      if (header.value && FORWARD_HEADER_NAMES.includes(name)) {
        picked[name] = header.value;
      }
    }

    if (Object.keys(picked).length === 0) return;

    headerCache.set(details.url, picked);
    if (headerCache.size > MAX_HEADER_CACHE) {
      headerCache.delete(headerCache.keys().next().value);
    }
  },
  { urls: ["<all_urls>"] },
  ["requestHeaders", "extraHeaders"]
);

// ---------- 媒体嗅探（P2.1） ----------

chrome.webRequest.onHeadersReceived.addListener(
  (details) => {
    if (!isHttpUrl(details.url) || isLocalUrl(details.url)) return;
    if (!SNIFF_TYPES.has(details.type) || SEGMENT_PATTERN.test(details.url)) return;

    let contentType = "";
    let disposition = "";
    let size = 0;
    for (const header of details.responseHeaders || []) {
      const name = header.name.toLowerCase();
      if (name === "content-type") {
        contentType = header.value || "";
      } else if (name === "content-disposition") {
        disposition = header.value || "";
      } else if (name === "content-length") {
        size = Number(header.value) || 0;
      }
    }

    let kind = null;
    if (/mpegurl/i.test(contentType) || /\.m3u8(\?|#|$)/i.test(details.url)) {
      kind = "hls";
    } else if (/dash\+xml/i.test(contentType) || /\.mpd(\?|#|$)/i.test(details.url)) {
      kind = "dash";
    } else if (/^(video|audio)\//i.test(contentType)) {
      kind = "media";
    } else if (MEDIA_PATTERN.test(details.url)) {
      kind = "media";
    } else if (/octet-stream/i.test(contentType) && (size >= 5 * 1024 * 1024 || /attachment/i.test(disposition))) {
      kind = "file";
    }

    if (!kind) return;
    // 过滤广告小文件与统计请求。
    if (size > 0 && size < 1024 * 1024 && kind !== "hls" && kind !== "dash") return;

    queueCapture({
      url: details.url,
      kind,
      contentType: contentType.split(";")[0].trim(),
      size: size || null,
      pageUrl: details.documentUrl || null,
      tabId: details.tabId
    });
  },
  { urls: ["<all_urls>"] },
  ["responseHeaders"]
);

function queueCapture(info) {
  storageChain = storageChain
    .then(() => addCapture(info))
    .catch((error) => console.warn("SwiftDL 记录嗅探结果失败:", error));
}

async function addCapture(info) {
  const { captures = [] } = await chrome.storage.session.get("captures");
  if (captures.some((item) => item.url === info.url)) return;

  captures.unshift({
    id: crypto.randomUUID(),
    url: info.url,
    kind: info.kind,
    contentType: info.contentType,
    size: info.size,
    pageUrl: info.pageUrl,
    capturedAt: Date.now()
  });

  await chrome.storage.session.set({ captures: captures.slice(0, MAX_CAPTURES) });
}

chrome.storage.onChanged.addListener((changes, area) => {
  if (area === "session" && changes.captures) {
    const count = (changes.captures.newValue || []).length;
    chrome.action.setBadgeText({ text: count > 0 ? String(count) : "" });
    chrome.action.setBadgeBackgroundColor({ color: "#5B5BD6" });
  }
});

// ---------- 发送到本地客户端 ----------

async function resolveHeaders(capture) {
  const { forwardSession = true } = await chrome.storage.local.get("forwardSession");
  const cached = headerCache.get(capture.url) || {};

  const headers = {
    "user-agent": cached["user-agent"] || navigator.userAgent
  };

  const referer = cached["referer"] || capture.pageUrl;
  if (isHttpUrl(referer)) {
    headers["referer"] = referer;
  }

  if (forwardSession) {
    for (const name of ["cookie", "authorization", "origin", "accept", "accept-language"]) {
      if (cached[name]) {
        headers[name] = cached[name];
      }
    }
  }

  return headers;
}

// ---------- 扩展零配置配对 ----------

// 首次使用免粘贴配对码：仅扩展来源可调用 /api/pair，网页调用会被客户端拒绝。
async function ensureToken() {
  const { swiftdlToken } = await chrome.storage.local.get("swiftdlToken");
  if (swiftdlToken) return swiftdlToken;

  try {
    const response = await fetch(`${API_BASE}/api/pair`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: "{}",
      signal: AbortSignal.timeout(3000)
    });
    if (!response.ok) return null;

    const data = await response.json();
    if (!data.token) return null;

    await chrome.storage.local.set({ swiftdlToken: data.token });
    return data.token;
  } catch {
    return null;
  }
}

async function postDownload(url, fileName, headers) {
  const swiftdlToken = await ensureToken();
  if (!swiftdlToken) {
    const error = new Error("尚未连接客户端，请先启动 SwiftDL");
    error.status = 0;
    throw error;
  }

  const response = await fetch(`${API_BASE}/api/download`, {
    method: "POST",
    headers: {
      "Content-Type": "application/json",
      "X-SwiftDL-Token": swiftdlToken
    },
    body: JSON.stringify({ url, fileName: fileName || null, headers })
  });

  const text = await response.text();
  let data = {};
  try {
    data = text ? JSON.parse(text) : {};
  } catch {
    // 非 JSON 响应按文本处理。
  }

  if (!response.ok) {
    const error = new Error(data.error || text || `HTTP ${response.status}`);
    error.status = response.status;
    throw error;
  }

  return data;
}

// ---------- 右键菜单 ----------

const MENU_DOWNLOAD_LINK = "swiftdl.download.link";

async function setupContextMenus() {
  await chrome.contextMenus.removeAll();
  chrome.contextMenus.create({
    id: MENU_DOWNLOAD_LINK,
    title: "使用 SwiftDL 下载",
    contexts: ["link"]
  });
}

setupContextMenus().catch((error) => console.warn("SwiftDL 创建右键菜单失败:", error));
chrome.runtime.onInstalled.addListener(() => {
  setupContextMenus().catch(() => {});
});

chrome.contextMenus.onClicked.addListener((info, tab) => {
  if (info.menuItemId !== MENU_DOWNLOAD_LINK || !info.linkUrl) return;

  const url = info.linkUrl;
  const pageUrl = info.pageUrl || tab?.url || null;

  sendFromContextMenu(url, pageUrl).catch((error) =>
    console.warn("SwiftDL 右键下载失败:", error)
  );
});

async function sendFromContextMenu(url, pageUrl) {
  try {
    const headers = await resolveHeaders({ url, pageUrl });
    await postDownload(url, suggestName(url), headers);
  } catch (error) {
    // 客户端未运行（status 为 0）时用 swiftdl:// 协议唤起应用，由应用弹出确认窗口。
    if (!error.status) {
      openProtocol(url, pageUrl);
      return;
    }

    throw error;
  }
}

// 客户端未运行时通过自定义协议启动应用；浏览器首次会询问是否允许打开。
function openProtocol(url, pageUrl) {
  const params = new URLSearchParams({ url });
  if (isHttpUrl(pageUrl)) {
    params.set("referer", pageUrl);
  }

  chrome.tabs.create({ url: `swiftdl://download?${params.toString()}` });
}

async function sendCapture(id) {
  const { captures = [] } = await chrome.storage.session.get("captures");
  const capture = captures.find((item) => item.id === id);
  if (!capture) throw new Error("链接已不在列表中");

  const headers = await resolveHeaders(capture);
  return postDownload(capture.url, suggestName(capture.url), headers);
}

function suggestName(url) {
  try {
    const name = decodeURIComponent(new URL(url).pathname.split("/").pop() || "");
    return name.includes(".") ? name : null;
  } catch {
    return null;
  }
}

// ---------- 下载接管（沿用 P0 能力，并附带透传头） ----------

function suggestedFileName(item) {
  if (!item.filename) return null;
  const parts = item.filename.split(/[\\/]/);
  return parts[parts.length - 1] || null;
}

async function handoff(item) {
  if (!item || item.state === "complete") return;
  if (!isHttpUrl(item.url)) return;
  if (fallbackGuard.has(item.url)) {
    fallbackGuard.delete(item.url);
    return;
  }

  const swiftdlToken = await ensureToken();
  if (!swiftdlToken) return; // 客户端未启动，保持浏览器原生下载

  try {
    await chrome.downloads.cancel(item.id);
    await chrome.downloads.erase({ id: item.id });

    const headers = await resolveHeaders({ url: item.url, pageUrl: item.referrer || null });
    await postDownload(item.url, suggestedFileName(item), headers);
  } catch (error) {
    console.warn("SwiftDL 接管失败，回退浏览器下载:", error);
    fallbackGuard.add(item.url);
    setTimeout(() => fallbackGuard.delete(item.url), 10000);
    chrome.downloads.download({ url: item.url, filename: item.filename || undefined });
  }
}

chrome.downloads.onCreated.addListener((item) => {
  handoff(item).catch((error) => console.warn("SwiftDL 处理异常:", error));
});

// ---------- 面板消息 ----------

chrome.runtime.onMessage.addListener((message, _sender, sendResponse) => {
  if (message?.type === "sniff.send") {
    sendCapture(message.id)
      .then((data) => sendResponse({ ok: true, id: data.id || null, fileName: data.fileName || null }))
      .catch((error) => sendResponse({ ok: false, status: error.status || 0, error: error.message }));
    return true;
  }

  if (message?.type === "sniff.clear") {
    storageChain = storageChain.then(() => chrome.storage.session.set({ captures: [] }));
    sendResponse({ ok: true });
    return false;
  }

  return false;
});
