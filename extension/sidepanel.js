const API_BASE = "http://127.0.0.1:8765";

const healthBadge = document.getElementById("healthBadge");
const healthMeta = document.getElementById("healthMeta");
const urlInput = document.getElementById("urlInput");
const grabTabBtn = document.getElementById("grabTabBtn");
const analyzeBtn = document.getElementById("analyzeBtn");
const progressBox = document.getElementById("progressBox");
const progressSteps = document.getElementById("progressSteps");
const statusBox = document.getElementById("statusBox");

const ANALYZE_STAGES = [
  { id: "download", label: "Tải video tạm (yt-dlp)" },
  { id: "extract", label: "Upload & trích xuất kiến thức (Gemini)" },
  { id: "embed", label: "Đồng bộ embedding & so khớp Top 3" },
  { id: "dedup", label: "Đánh giá trùng lặp (CREATE / MERGE / SKIP)" },
  { id: "done", label: "Tạo bản nháp chờ duyệt" },
];

const stepNodes = new Map();

function initProgressStepper() {
  progressSteps.replaceChildren();
  stepNodes.clear();
  for (const stage of ANALYZE_STAGES) {
    const li = document.createElement("li");
    li.className = "step-item";

    const dot = document.createElement("span");
    dot.className = "step-dot";
    dot.textContent = "•";

    const label = document.createElement("span");
    label.textContent = stage.label;

    li.appendChild(dot);
    li.appendChild(label);
    progressSteps.appendChild(li);
    stepNodes.set(stage.id, { li, dot });
  }
  progressBox.classList.remove("hidden");
}

function setProgressStage(activeId, state = "active") {
  const activeIdx = ANALYZE_STAGES.findIndex((s) => s.id === activeId);
  if (activeIdx < 0) return;

  ANALYZE_STAGES.forEach((stage, idx) => {
    const node = stepNodes.get(stage.id);
    if (!node) return;
    if (idx < activeIdx || (state === "done" && idx <= activeIdx)) {
      node.li.className = "step-item step-done";
      node.dot.textContent = "✓";
    } else if (idx === activeIdx && state === "error") {
      node.li.className = "step-item step-error";
      node.dot.textContent = "✕";
    } else if (idx === activeIdx) {
      node.li.className = "step-item step-active";
      node.dot.textContent = "";
    } else {
      node.li.className = "step-item";
      node.dot.textContent = "•";
    }
  });
}
const pendingCount = document.getElementById("pendingCount");
const pendingList = document.getElementById("pendingList");
const refreshBtn = document.getElementById("refreshBtn");

function showStatus(message, type = "info") {
  statusBox.textContent = message;
  statusBox.className = `status-box status-${type}`;
}

function clearStatus() {
  statusBox.textContent = "";
  statusBox.className = "status-box hidden";
}

function actionBadgeClass(action) {
  if (action === "CREATE") return "badge-create";
  if (action === "MERGE") return "badge-merge";
  return "badge-skip";
}

async function fetchJson(path, options = {}) {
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

async function checkHealth() {
  try {
    const data = await fetchJson("/health");
    healthBadge.textContent = data.gemini_configured ? "Online" : "Thiếu API key";
    healthBadge.className = `badge ${data.gemini_configured ? "badge-ok" : "badge-warn"}`;

    const flags = [
      `Vault: ${data.vault_exists ? "OK" : "Thiếu"}`,
      `yt-dlp: ${data.yt_dlp_available ? "OK" : "Thiếu"}`,
      `Cookies: ${data.cookies_exists ? "OK" : "Thiếu"}`,
      `Indexed: ${data.indexed_notes}`,
    ];
    healthMeta.textContent = flags.join(" • ");
    healthMeta.className = "meta-bar";
  } catch {
    healthBadge.textContent = "Offline";
    healthBadge.className = "badge badge-err";
    healthMeta.textContent = "Chưa kết nối được backend tại 127.0.0.1:8765";
    healthMeta.className = "meta-bar";
  }
}

async function loadCurrentTabUrl() {
  try {
    const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
    if (tab && tab.url && /^https?:\/\//i.test(tab.url)) {
      urlInput.value = tab.url;
      clearStatus();
    } else {
      showStatus("Tab hiện tại không có URL http/https hợp lệ.", "warn");
    }
  } catch (err) {
    showStatus(`Không thể đọc tab hiện tại: ${err.message}`, "error");
  }
}

function buildPendingCard(job) {
  const card = document.createElement("article");
  card.className = "card pending-card";

  // Header row
  const header = document.createElement("div");
  header.className = "card-header";

  const titleEl = document.createElement("h3");
  titleEl.className = "card-title";
  titleEl.textContent = job.title || job.candidate_title || "Ghi chú kiến thức";

  const suggestedBadge = document.createElement("span");
  suggestedBadge.className = `badge ${actionBadgeClass(job.suggested_action)}`;
  suggestedBadge.textContent = `Đề xuất: ${job.suggested_action}`;

  header.appendChild(titleEl);
  header.appendChild(suggestedBadge);
  card.appendChild(header);

  // Reason
  if (job.reason) {
    const reason = document.createElement("p");
    reason.className = "reason";
    reason.textContent = job.reason;
    card.appendChild(reason);
  }

  // Matches
  if (Array.isArray(job.matches) && job.matches.length > 0) {
    const matchesBox = document.createElement("div");
    matchesBox.className = "matches";

    const matchesLabel = document.createElement("div");
    matchesLabel.className = "small-label";
    matchesLabel.textContent = "Note tương đồng (Top 3):";
    matchesBox.appendChild(matchesLabel);

    for (const match of job.matches) {
      const item = document.createElement("div");
      item.className = "match-item";
      const pct = Math.round((match.score || 0) * 100);
      item.textContent = `${match.note_name} (${pct}%)`;
      matchesBox.appendChild(item);
    }
    card.appendChild(matchesBox);
  }

  // Override action select
  const actionLabel = document.createElement("label");
  actionLabel.className = "label";
  actionLabel.textContent = "Hành động";
  card.appendChild(actionLabel);

  const actionSelect = document.createElement("select");
  actionSelect.className = "input";
  for (const [val, text] of [
    ["CREATE", "CREATE — Tạo ghi chú mới"],
    ["MERGE", "MERGE — Backup & hợp nhất vào note có sẵn"],
    ["SKIP", "SKIP — Bỏ qua không lưu"],
  ]) {
    const opt = document.createElement("option");
    opt.value = val;
    opt.textContent = text;
    if (job.suggested_action === val) opt.selected = true;
    actionSelect.appendChild(opt);
  }
  card.appendChild(actionSelect);

  // Target note selector (for MERGE)
  const targetWrap = document.createElement("div");
  targetWrap.className = "field-group";
  const targetLabel = document.createElement("label");
  targetLabel.className = "label";
  targetLabel.textContent = "Ghi chú đích (khi MERGE)";
  const targetSelect = document.createElement("select");
  targetSelect.className = "input";
  const targetOptions = Array.isArray(job.matches) ? job.matches : [];
  if (targetOptions.length === 0) {
    const emptyOpt = document.createElement("option");
    emptyOpt.value = "";
    emptyOpt.textContent = "(Chưa có note tương đồng để merge)";
    targetSelect.appendChild(emptyOpt);
  } else {
    for (const match of targetOptions) {
      const opt = document.createElement("option");
      opt.value = match.note_name;
      opt.textContent = match.note_name;
      if (job.target_note === match.note_name) opt.selected = true;
      targetSelect.appendChild(opt);
    }
  }
  targetWrap.appendChild(targetLabel);
  targetWrap.appendChild(targetSelect);
  card.appendChild(targetWrap);

  // Title input (for CREATE)
  const titleWrap = document.createElement("div");
  titleWrap.className = "field-group";
  const titleInputLabel = document.createElement("label");
  titleInputLabel.className = "label";
  titleInputLabel.textContent = "Tiêu đề file (khi CREATE)";
  const titleInput = document.createElement("input");
  titleInput.type = "text";
  titleInput.className = "input";
  titleInput.value = job.candidate_title || job.title || "";
  titleWrap.appendChild(titleInputLabel);
  titleWrap.appendChild(titleInput);
  card.appendChild(titleWrap);

  // Content textarea
  const contentWrap = document.createElement("div");
  contentWrap.className = "field-group";
  const contentHeader = document.createElement("div");
  contentHeader.className = "row space-between";

  const contentLabel = document.createElement("label");
  contentLabel.className = "label no-margin";
  contentLabel.textContent = "Nội dung Markdown (có thể chỉnh sửa)";

  const swapWrap = document.createElement("div");
  swapWrap.className = "inline-actions";
  const copyBtn = document.createElement("button");
  copyBtn.type = "button";
  copyBtn.className = "btn-link";
  copyBtn.textContent = "Copy MD";
  copyBtn.addEventListener("click", async () => {
    try {
      await navigator.clipboard.writeText(textarea.value);
      copyBtn.textContent = "Đã copy!";
      setTimeout(() => {
        copyBtn.textContent = "Copy MD";
      }, 1500);
    } catch {
      showStatus("Không thể copy vào clipboard.", "warn");
    }
  });
  swapWrap.appendChild(copyBtn);
  if (job.candidate_content && job.candidate_content !== job.content) {
    const useNewBtn = document.createElement("button");
    useNewBtn.type = "button";
    useNewBtn.className = "btn-link";
    useNewBtn.textContent = "Bản mới";
    useNewBtn.addEventListener("click", () => {
      textarea.value = job.candidate_content;
    });
    const useSuggestedBtn = document.createElement("button");
    useSuggestedBtn.type = "button";
    useSuggestedBtn.className = "btn-link";
    useSuggestedBtn.textContent = "Bản gộp";
    useSuggestedBtn.addEventListener("click", () => {
      textarea.value = job.content;
    });
    swapWrap.appendChild(useNewBtn);
    swapWrap.appendChild(useSuggestedBtn);
  }
  contentHeader.appendChild(contentLabel);
  contentHeader.appendChild(swapWrap);

  const textarea = document.createElement("textarea");
  textarea.className = "textarea";
  textarea.value = job.content || job.candidate_content || "";
  contentWrap.appendChild(contentHeader);
  contentWrap.appendChild(textarea);
  card.appendChild(contentWrap);

  function syncVisibility() {
    const act = actionSelect.value;
    targetWrap.classList.toggle("hidden", act !== "MERGE");
    titleWrap.classList.toggle("hidden", act !== "CREATE");
    contentWrap.classList.toggle("hidden", act === "SKIP");
  }
  actionSelect.addEventListener("change", syncVisibility);
  syncVisibility();

  // Confirm button
  const confirmBtn = document.createElement("button");
  confirmBtn.type = "button";
  confirmBtn.className = "btn btn-primary full-width";
  confirmBtn.textContent = "Xác nhận";
  confirmBtn.addEventListener("click", async () => {
    const act = actionSelect.value;
    const payload = {
      job_id: job.job_id,
      action: act,
    };
    if (act === "CREATE") {
      payload.title = titleInput.value.trim();
      payload.content = textarea.value;
    } else if (act === "MERGE") {
      payload.target_note = targetSelect.value;
      payload.content = textarea.value;
    }

    confirmBtn.disabled = true;
    confirmBtn.textContent = "Đang xử lý...";
    try {
      const res = await fetchJson("/confirm", {
        method: "POST",
        body: JSON.stringify(payload),
      });
      const backupSuffix = res.backup_file ? ` (Backup: ${res.backup_file})` : "";
      showStatus(`${res.message || "Hoàn tất."}${backupSuffix}`, "success");
      await Promise.all([loadPending(), checkHealth()]);
    } catch (err) {
      showStatus(`Xác nhận thất bại: ${err.message}`, "error");
      confirmBtn.disabled = false;
      confirmBtn.textContent = "Xác nhận";
    }
  });
  card.appendChild(confirmBtn);

  return card;
}

async function loadPending() {
  try {
    const data = await fetchJson("/pending");
    const items = Array.isArray(data.items) ? data.items : [];
    pendingCount.textContent = String(items.length);
    pendingList.replaceChildren();

    if (items.length === 0) {
      const empty = document.createElement("p");
      empty.className = "empty-state";
      empty.textContent = "Chưa có bản nháp nào đang chờ duyệt.";
      pendingList.appendChild(empty);
      return;
    }

    for (const job of items) {
      pendingList.appendChild(buildPendingCard(job));
    }
  } catch (err) {
    pendingCount.textContent = "0";
    pendingList.replaceChildren();
    const empty = document.createElement("p");
    empty.className = "empty-state";
    empty.textContent = `Không tải được danh sách chờ duyệt: ${err.message}`;
    pendingList.appendChild(empty);
  }
}

async function analyzeUrl() {
  const url = urlInput.value.trim();
  if (!url) {
    showStatus("Vui lòng nhập URL video trước khi phân tích.", "warn");
    return;
  }

  analyzeBtn.disabled = true;
  analyzeBtn.textContent = "Đang phân tích...";
  clearStatus();
  initProgressStepper();
  setProgressStage("download", "active");

  let lastStage = "download";
  try {
    const res = await fetch(`${API_BASE}/analyze/stream`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ url }),
    });

    if (!res.ok) {
      let errData = {};
      try {
        errData = await res.json();
      } catch {
        errData = {};
      }
      throw new Error(errData.detail || `Lỗi HTTP ${res.status}`);
    }

    if (!res.body) {
      throw new Error("Trình duyệt không hỗ trợ đọc luồng tiến trình.");
    }

    const reader = res.body.getReader();
    const decoder = new TextDecoder("utf-8");
    let buffer = "";
    let finalResult = null;
    let streamError = null;

    while (true) {
      const { value, done } = await reader.read();
      if (done) break;
      buffer += decoder.decode(value, { stream: true }).replace(/\r\n/g, "\n");

      const frames = buffer.split("\n\n");
      buffer = frames.pop() || "";

      for (const frame of frames) {
        if (!frame.trim()) continue;
        let eventName = "message";
        const dataLines = [];
        for (const line of frame.split("\n")) {
          if (line.startsWith("event:")) {
            eventName = line.slice(6).trim();
          } else if (line.startsWith("data:")) {
            dataLines.push(line.slice(5).trim());
          }
        }
        if (dataLines.length === 0) continue;

        let parsed = {};
        try {
          parsed = JSON.parse(dataLines.join("\n"));
        } catch {
          continue;
        }

        if (eventName === "stage" && parsed.stage) {
          lastStage = parsed.stage;
          setProgressStage(parsed.stage, "active");
        } else if (eventName === "done") {
          finalResult = parsed;
          setProgressStage("done", "done");
        } else if (eventName === "error") {
          lastStage = parsed.stage || lastStage;
          streamError = parsed.detail || "Phân tích video thất bại.";
        }
      }
    }

    if (streamError) {
      setProgressStage(lastStage, "error");
      throw new Error(streamError);
    }

    if (!finalResult) {
      throw new Error("Luồng phân tích kết thúc nhưng không nhận được kết quả.");
    }

    showStatus(
      `Đã tạo bản nháp chờ duyệt (${finalResult.suggested_action}). Hãy xem lại bên dưới.`,
      "success"
    );
    urlInput.value = "";
    await Promise.all([loadPending(), checkHealth()]);
  } catch (err) {
    setProgressStage(lastStage, "error");
    showStatus(`Phân tích thất bại: ${err.message}`, "error");
  } finally {
    analyzeBtn.disabled = false;
    analyzeBtn.textContent = "Phân tích video";
  }
}

grabTabBtn.addEventListener("click", loadCurrentTabUrl);
analyzeBtn.addEventListener("click", analyzeUrl);
refreshBtn.addEventListener("click", async () => {
  await Promise.all([checkHealth(), loadPending()]);
});

// Initialize on panel open
checkHealth();
loadPending();
