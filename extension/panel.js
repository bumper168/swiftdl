// SwiftDL 嗅探面板：配对、登录态开关、捕获列表与一键发送。
const API_BASE = "http://127.0.0.1:18765";
const KIND_LABELS = {
  hls: "HLS 播放列表",
  dash: "DASH 清单",
  media: "媒体文件",
  file: "文件"
};

const els = {
  apiDot: document.getElementById("apiDot"),
  settingsToggle: document.getElementById("settingsToggle"),
  setup: document.getElementById("setup"),
  token: document.getElementById("token"),
  saveToken: document.getElementById("saveToken"),
  setupStatus: document.getElementById("setupStatus"),
  forwardSession: document.getElementById("forwardSession"),
  list: document.getElementById("captures"),
  count: document.getElementById("count"),
  empty: document.getElementById("empty"),
  clear: document.getElementById("clear")
};

let captures = [];
let token = "";

async function init() {
  const local = await chrome.storage.local.get(["swiftdlToken", "forwardSession"]);
  token = local.swiftdlToken || "";
  els.token.value = token;
  els.forwardSession.checked = local.forwardSession !== false;

  if (!token) {
    els.setup.classList.remove("hidden");
    setStatus(els.setupStatus, "正在自动连接客户端…", "");
    if (await autoPair()) {
      setStatus(els.setupStatus, "已自动配对", "ok");
    } else {
      setStatus(els.setupStatus, "未检测到客户端：请先启动 SwiftDL，或手动粘贴配对码", "error");
    }
  }

  els.setup.classList.toggle("hidden", Boolean(token));

  await refreshCaptures();
  await ping();
}

// 零配置配对：客户端只接受扩展来源，网页调用会被拒绝。
async function autoPair() {
  try {
    const response = await fetch(`${API_BASE}/api/pair`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: "{}",
      signal: AbortSignal.timeout(3000)
    });
    if (!response.ok) return false;

    const data = await response.json();
    if (!data.token) return false;

    token = data.token;
    els.token.value = token;
    await chrome.storage.local.set({ swiftdlToken: token });
    return true;
  } catch {
    return false;
  }
}

async function refreshCaptures() {
  const stored = await chrome.storage.session.get("captures");
  captures = stored.captures || [];
  render();
}

async function ping() {
  if (!token) {
    els.apiDot.classList.remove("online");
    return;
  }

  try {
    const response = await fetch(`${API_BASE}/api/ping`, {
      headers: { "X-SwiftDL-Token": token },
      signal: AbortSignal.timeout(3000)
    });
    els.apiDot.classList.toggle("online", response.ok);
  } catch {
    els.apiDot.classList.remove("online");
  }
}

function render() {
  els.count.textContent = String(captures.length);
  els.empty.classList.toggle("hidden", captures.length > 0);
  els.list.textContent = "";

  for (const capture of captures) {
    els.list.appendChild(renderItem(capture));
  }
}

function renderItem(capture) {
  const item = document.createElement("li");

  const title = document.createElement("div");
  title.className = "item-title";
  title.textContent = fileNameOf(capture.url);

  const meta = document.createElement("div");
  meta.className = "item-meta";
  const kind = document.createElement("span");
  kind.className = "kind";
  kind.textContent = KIND_LABELS[capture.kind] || capture.kind;
  meta.appendChild(kind);
  meta.appendChild(document.createTextNode(`${formatSize(capture.size)} · ${hostOf(capture.url)}`));

  const status = document.createElement("p");
  status.className = "item-status";

  const actions = document.createElement("div");
  actions.className = "item-actions";

  const download = document.createElement("button");
  download.textContent = "下载";
  download.addEventListener("click", () => sendCapture(capture, download, status));

  const copy = document.createElement("button");
  copy.className = "secondary";
  copy.textContent = "复制链接";
  copy.addEventListener("click", async () => {
    try {
      await navigator.clipboard.writeText(capture.url);
      setStatus(status, "链接已复制", "ok");
    } catch {
      setStatus(status, "复制失败，请手动选择链接", "error");
    }
  });

  actions.append(download, copy);
  item.append(title, meta, actions, status);
  return item;
}

async function sendCapture(capture, button, statusEl) {
  const original = button.textContent;
  button.disabled = true;
  button.textContent = "发送中…";
  setStatus(statusEl, "", "");

  try {
    const result = await chrome.runtime.sendMessage({ type: "sniff.send", id: capture.id });
    if (result?.ok) {
      setStatus(statusEl, `已交给 SwiftDL：${result.fileName || "下载中"}`, "ok");
      watchTask(result.id, statusEl);
    } else {
      const expired = [401, 403, 410].includes(result?.status);
      setStatus(
        statusEl,
        expired
          ? "链接可能已过期，请在页面重新播放后再试"
          : `发送失败：${result?.error || "未知错误"}`,
        "error"
      );
    }
  } catch (error) {
    setStatus(statusEl, `发送失败：${error.message}`, "error");
  } finally {
    button.disabled = false;
    button.textContent = original;
  }
}

function setStatus(element, text, kind) {
  element.textContent = text;
  element.className = kind ? `item-status ${kind}` : "item-status";
}

// 短暂轮询任务状态，及时发现签名过期或服务器拒绝。
async function watchTask(taskId, statusEl) {
  if (!taskId || !token) return;

  for (let attempt = 0; attempt < 5; attempt++) {
    await new Promise((resolve) => setTimeout(resolve, 1500));
    try {
      const response = await fetch(`${API_BASE}/api/tasks/${taskId}`, {
        headers: { "X-SwiftDL-Token": token },
        signal: AbortSignal.timeout(2000)
      });
      if (!response.ok) return;

      const task = await response.json();
      if (task.status === "Failed") {
        setStatus(statusEl, `下载失败：${task.error || "链接可能已过期，请在页面重新播放"}`, "error");
        return;
      }
      if (task.status === "Completed") {
        setStatus(statusEl, "下载完成", "ok");
        return;
      }
    } catch {
      return;
    }
  }
}

function fileNameOf(url) {
  try {
    const name = decodeURIComponent(new URL(url).pathname.split("/").pop() || "");
    return name || url;
  } catch {
    return url;
  }
}

function hostOf(url) {
  try {
    return new URL(url).host;
  } catch {
    return "";
  }
}

function formatSize(bytes) {
  if (!bytes) return "大小未知";
  const units = ["B", "KB", "MB", "GB"];
  let value = bytes;
  let unit = 0;
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024;
    unit++;
  }
  return `${value.toFixed(1)} ${units[unit]}`;
}

els.saveToken.addEventListener("click", async () => {
  const candidate = els.token.value.trim();
  if (!candidate) {
    setStatus(els.setupStatus, "请先粘贴配对码", "error");
    return;
  }

  els.saveToken.disabled = true;
  setStatus(els.setupStatus, "正在连接…", "");

  try {
    const response = await fetch(`${API_BASE}/api/ping`, {
      headers: { "X-SwiftDL-Token": candidate },
      signal: AbortSignal.timeout(3000)
    });
    if (!response.ok) {
      throw new Error(response.status === 401 ? "配对码不正确" : `HTTP ${response.status}`);
    }

    token = candidate;
    await chrome.storage.local.set({ swiftdlToken: token });
    els.setup.classList.add("hidden");
    setStatus(els.setupStatus, "已连接", "ok");
    await ping();
  } catch (error) {
    setStatus(els.setupStatus, `连接失败：${error.message}。请确认主程序已启动。`, "error");
  } finally {
    els.saveToken.disabled = false;
  }
});

els.token.addEventListener("keydown", (event) => {
  if (event.key === "Enter") {
    els.saveToken.click();
  }
});

els.settingsToggle.addEventListener("click", () => {
  els.setup.classList.toggle("hidden");
  els.token.focus();
});

els.forwardSession.addEventListener("change", () => {
  chrome.storage.local.set({ forwardSession: els.forwardSession.checked });
});

els.clear.addEventListener("click", async () => {
  await chrome.runtime.sendMessage({ type: "sniff.clear" });
  captures = [];
  render();
});

chrome.storage.onChanged.addListener((changes, area) => {
  if (area === "session" && changes.captures) {
    captures = changes.captures.newValue || [];
    render();
  }
});

init().catch((error) => console.warn("SwiftDL 面板初始化失败:", error));
