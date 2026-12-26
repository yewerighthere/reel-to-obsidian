const API_BASE = "http://127.0.0.1:8765";

async function setPendingBadge(count) {
  try {
    const text = count > 0 ? String(count) : "";
    await chrome.action.setBadgeText({ text });
    if (count > 0) {
      await chrome.action.setBadgeBackgroundColor({ color: "#635bff" });
    }
  } catch {
    // Ignore badge errors on restricted browser states
  }
}

async function flashErrorBadge() {
  try {
    await chrome.action.setBadgeText({ text: "!" });
    await chrome.action.setBadgeBackgroundColor({ color: "#dc2626" });
    setTimeout(() => {
      refreshBadgeFromHealth();
    }, 2200);
  } catch {
    // Ignore
  }
}

async function apiRequest(path, options = {}) {
  const res = await fetch(`${API_BASE}${path}`, {
    headers: { "Content-Type": "application/json" },
    ...options,
  });
  let data = {};
  try {
    data = await res.json();
  } catch {
    data = {};
  }
  if (!res.ok) {
    throw new Error(data.detail || `Lỗi HTTP ${res.status}`);
  }
  return data;
}

async function refreshBadgeFromHealth() {
  try {
    const health = await apiRequest("/health");
    await setPendingBadge(Number(health.pending_count || 0));
  } catch {
    await setPendingBadge(0);
  }
}

chrome.runtime.onInstalled.addListener(() => {
  refreshBadgeFromHealth();
});

chrome.runtime.onStartup.addListener(() => {
  refreshBadgeFromHealth();
});

chrome.action.onClicked.addListener(async (tab) => {
  if (!tab || !tab.id || !tab.url || !/^https?:\/\//i.test(tab.url)) {
    await flashErrorBadge();
    return;
  }

  try {
    await chrome.scripting.executeScript({
      target: { tabId: tab.id },
      files: ["content.js"],
    });
    await chrome.tabs.sendMessage(tab.id, {
      type: "TOGGLE_OVERLAY",
      url: tab.url,
    });
  } catch (err) {
    console.error("Không thể mở hộp nổi trên tab này:", err);
    await flashErrorBadge();
  }
});

chrome.runtime.onMessage.addListener((message, _sender, sendResponse) => {
  if (!message || typeof message.type !== "string") {
    return false;
  }

  (async () => {
    try {
      if (message.type === "API_HEALTH") {
        const data = await apiRequest("/health");
        await setPendingBadge(Number(data.pending_count || 0));
        sendResponse({ ok: true, data });
        return;
      }

      if (message.type === "API_PENDING") {
        const data = await apiRequest("/pending");
        await setPendingBadge(Number(data.count || 0));
        sendResponse({ ok: true, data });
        return;
      }

      if (message.type === "API_QUEUE_LIST") {
        const data = await apiRequest("/queue");
        sendResponse({ ok: true, data });
        return;
      }

      if (message.type === "API_QUEUE_ADD") {
        const data = await apiRequest("/queue", {
          method: "POST",
          body: JSON.stringify({ url: message.url }),
        });
        sendResponse({ ok: true, data });
        return;
      }

      if (message.type === "API_CONFIRM") {
        const data = await apiRequest("/confirm", {
          method: "POST",
          body: JSON.stringify(message.payload),
        });
        await refreshBadgeFromHealth();
        sendResponse({ ok: true, data });
        return;
      }

      sendResponse({ ok: false, error: "Loại yêu cầu không được hỗ trợ." });
    } catch (err) {
      sendResponse({
        ok: false,
        error: err instanceof Error ? err.message : "Không thể kết nối backend tại 127.0.0.1:8765",
      });
    }
  })();

  return true;
});
