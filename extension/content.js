(() => {
  if (window.__RTO_OVERLAY_LOADED__) {
    return;
  }
  window.__RTO_OVERLAY_LOADED__ = true;

  const ANALYZE_STAGES = [
    { id: "download", label: "Tải nội dung nguồn" },
    { id: "extract", label: "Trích xuất kiến thức (Gemini)" },
    { id: "embed", label: "Đồng bộ embedding & so khớp Top 3" },
    { id: "dedup", label: "Đánh giá trùng lặp (CREATE / MERGE / SKIP)" },
    { id: "done", label: "Sẵn sàng duyệt" },
  ];

  const STYLES = `
    :host {
      all: initial;
      position: fixed;
      right: 18px;
      bottom: 18px;
      z-index: 2147483647;
      font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif;
      font-size: 13px;
      color: #1c2430;
    }
    * { box-sizing: border-box; }
    .panel {
      width: 380px;
      max-width: calc(100vw - 24px);
      max-height: calc(100vh - 36px);
      background: #f6f7f9;
      border: 1px solid #d5dbe4;
      border-radius: 12px;
      box-shadow: 0 14px 36px rgba(15, 23, 42, 0.24);
      display: flex;
      flex-direction: column;
      overflow: hidden;
    }
    .panel.minimized {
      width: auto;
      min-width: 240px;
    }
    .panel.minimized .body {
      display: none;
    }
    .header {
      background: #ffffff;
      border-bottom: 1px solid #e2e8f0;
      padding: 10px 12px;
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 8px;
      cursor: grab;
      user-select: none;
    }
    .header:active { cursor: grabbing; }
    .brand {
      display: flex;
      flex-direction: column;
      gap: 1px;
      min-width: 0;
    }
    .title {
      margin: 0;
      font-size: 14px;
      font-weight: 700;
      color: #1c2430;
    }
    .subtitle {
      margin: 0;
      font-size: 11px;
      color: #606d80;
    }
    .header-actions {
      display: flex;
      align-items: center;
      gap: 5px;
      flex-shrink: 0;
    }
    .icon-btn {
      border: 1px solid #dfe3ea;
      background: #f8fafc;
      color: #334155;
      width: 24px;
      height: 24px;
      border-radius: 6px;
      font-size: 12px;
      font-weight: 700;
      cursor: pointer;
      display: inline-flex;
      align-items: center;
      justify-content: center;
      padding: 0;
    }
    .icon-btn:hover { background: #e2e8f0; }
    .body {
      padding: 10px;
      overflow-y: auto;
      display: flex;
      flex-direction: column;
      gap: 9px;
    }
    .meta-bar {
      font-size: 11px;
      color: #475569;
      background: #eceff4;
      border-radius: 6px;
      padding: 6px 8px;
    }
    .card {
      background: #ffffff;
      border: 1px solid #dfe3ea;
      border-radius: 8px;
      padding: 10px;
      display: flex;
      flex-direction: column;
      gap: 7px;
    }
    .row {
      display: flex;
      gap: 6px;
      align-items: center;
    }
    .space-between { justify-content: space-between; }
    .label {
      font-size: 11px;
      font-weight: 600;
      color: #606d80;
    }
    .input, .textarea {
      width: 100%;
      border: 1px solid #dfe3ea;
      border-radius: 6px;
      padding: 7px 8px;
      font-size: 12px;
      font-family: inherit;
      color: #1c2430;
      background: #ffffff;
    }
    .input:focus, .textarea:focus {
      outline: 2px solid rgba(99, 91, 255, 0.25);
      border-color: #635bff;
    }
    .textarea {
      min-height: 140px;
      resize: vertical;
      font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace;
      font-size: 11.5px;
      line-height: 1.45;
    }
    .btn {
      border: 1px solid transparent;
      border-radius: 6px;
      padding: 7px 10px;
      font-size: 12px;
      font-weight: 600;
      cursor: pointer;
    }
    .btn:disabled { opacity: 0.6; cursor: not-allowed; }
    .btn-primary { background: #635bff; color: #ffffff; }
    .btn-primary:hover:not(:disabled) { background: #5147e5; }
    .btn-secondary {
      background: #eef0f4;
      color: #1c2430;
      border-color: #dfe3ea;
      white-space: nowrap;
    }
    .btn-ghost {
      background: transparent;
      color: #635bff;
      padding: 3px 6px;
    }
    .btn-link {
      border: none;
      background: transparent;
      color: #635bff;
      font-size: 11px;
      font-weight: 600;
      padding: 0 3px;
      cursor: pointer;
    }
    .full-width { width: 100%; }
    .badge {
      font-size: 10px;
      font-weight: 700;
      padding: 3px 7px;
      border-radius: 999px;
      white-space: nowrap;
    }
    .badge-muted { background: #e5e7eb; color: #374151; }
    .badge-ok, .badge-create { background: #e7f7ee; color: #166534; }
    .badge-warn, .badge-merge { background: #fef3c7; color: #92400e; }
    .badge-err, .badge-skip { background: #fee2e2; color: #991b1b; }
    .status-box {
      border-radius: 6px;
      padding: 7px 9px;
      font-size: 12px;
      line-height: 1.35;
    }
    .status-info { background: #e0e7ff; color: #3730a3; }
    .status-success { background: #e7f7ee; color: #166534; }
    .status-warn { background: #fef3c7; color: #92400e; }
    .status-error { background: #fee2e2; color: #991b1b; }
    .progress-steps {
      list-style: none;
      margin: 0;
      padding: 0;
      display: flex;
      flex-direction: column;
      gap: 5px;
    }
    .step-item {
      display: flex;
      align-items: center;
      gap: 8px;
      font-size: 12px;
      color: #606d80;
    }
    .step-dot {
      width: 16px;
      height: 16px;
      border-radius: 999px;
      display: inline-flex;
      align-items: center;
      justify-content: center;
      font-size: 10px;
      font-weight: 700;
      flex-shrink: 0;
      background: #e5e7eb;
      color: #6b7280;
    }
    .step-item.step-active { color: #1c2430; font-weight: 600; }
    .step-item.step-active .step-dot {
      background: #e0e7ff;
      color: #635bff;
      border: 2px solid #635bff;
      border-top-color: transparent;
      animation: rto-spin 0.8s linear infinite;
    }
    .step-item.step-done { color: #166534; }
    .step-item.step-done .step-dot { background: #e7f7ee; color: #166534; }
    .step-item.step-error { color: #991b1b; font-weight: 600; }
    .step-item.step-error .step-dot { background: #fee2e2; color: #991b1b; }
    @keyframes rto-spin { to { transform: rotate(360deg); } }
    .section-header {
      display: flex;
      align-items: center;
      justify-content: space-between;
    }
    .section-title {
      margin: 0;
      font-size: 13px;
      font-weight: 600;
    }
    .card-header {
      display: flex;
      align-items: flex-start;
      justify-content: space-between;
      gap: 6px;
    }
    .card-title {
      margin: 0;
      font-size: 13px;
      font-weight: 600;
      line-height: 1.3;
    }
    .reason {
      margin: 0;
      font-size: 12px;
      color: #606d80;
      line-height: 1.35;
    }
    .matches {
      background: #f8fafc;
      border: 1px solid #e6ebf2;
      border-radius: 6px;
      padding: 6px 8px;
    }
    .match-item { font-size: 11px; color: #1c2430; padding: 1px 0; }
    .field-group { display: flex; flex-direction: column; gap: 4px; }
    .inline-actions { display: flex; gap: 6px; flex-wrap: wrap; }
    .empty-state {
      margin: 0;
      font-size: 12px;
      color: #606d80;
      text-align: center;
      padding: 10px 6px;
    }
    .diff-box {
      border: 1px solid #dfe3ea;
      border-radius: 6px;
      background: #f8fafc;
      max-height: 180px;
      overflow-y: auto;
      font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace;
      font-size: 11px;
      line-height: 1.4;
      padding: 4px 0;
    }
    .diff-line {
      padding: 1px 8px;
      white-space: pre-wrap;
      word-break: break-word;
    }
    .diff-add { background: #dcfce7; color: #166534; }
    .diff-del { background: #fee2e2; color: #991b1b; }
    .diff-ctx { color: #475569; }
    .hidden { display: none !important; }
  `;

  let hostEl = null;
  let shadow = null;
  let panelEl = null;
  let healthBadge = null;
  let healthMeta = null;
  let urlInput = null;
  let submitBtn = null;
  let statusBox = null;
  let progressBox = null;
  let progressHeader = null;
  let progressSteps = null;
  let pendingCountEl = null;
  let pendingListEl = null;

  const stepNodes = new Map();
  let userEditedUrl = false;
  let lastObservedHref = window.location.href;
  let queuePollTimer = null;
  let urlWatchTimer = null;
  const seenFinishedQueueIds = new Set();

  function sendBg(message) {
    return new Promise((resolve, reject) => {
      chrome.runtime.sendMessage(message, (response) => {
        if (chrome.runtime.lastError) {
          reject(new Error(chrome.runtime.lastError.message));
          return;
        }
        if (!response || !response.ok) {
          reject(new Error((response && response.error) || "Lỗi kết nối backend."));
          return;
        }
        resolve(response.data);
      });
    });
  }

  function inferButtonLabel(url) {
    try {
      const parsed = new URL(url);
      const h = parsed.hostname.toLowerCase();
      if (h === "instagram.com" || h.endsWith(".instagram.com")) {
        return parsed.pathname.startsWith("/p/")
          ? "Ghi chú bài viết IG vào Obsidian"
          : "Ghi chú video vào Obsidian";
      }
      if (h.includes("youtube.com") || h === "youtu.be" || h.includes("tiktok.com")) {
        return "Ghi chú video vào Obsidian";
      }
      return "Ghi chú bài viết vào Obsidian";
    } catch {
      return "Ghi chú video vào Obsidian";
    }
  }

  function showStatus(msg, type = "info") {
    statusBox.textContent = msg;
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

  function initStepperDom() {
    progressSteps.replaceChildren();
    stepNodes.clear();
    for (const st of ANALYZE_STAGES) {
      const li = document.createElement("li");
      li.className = "step-item";
      const dot = document.createElement("span");
      dot.className = "step-dot";
      dot.textContent = "•";
      const lbl = document.createElement("span");
      lbl.textContent = st.label;
      li.appendChild(dot);
      li.appendChild(lbl);
      progressSteps.appendChild(li);
      stepNodes.set(st.id, { li, dot });
    }
  }

  function updateStepper(stageId, state = "active") {
    const mappedId = stageId === "queued" ? "download" : stageId;
    const activeIdx = ANALYZE_STAGES.findIndex((s) => s.id === mappedId);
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

  function computeLineDiff(beforeText, afterText) {
    const a = (beforeText || "").replace(/\r\n/g, "\n").split("\n");
    const b = (afterText || "").replace(/\r\n/g, "\n").split("\n");
    const n = a.length;
    const m = b.length;

    // Lightweight LCS for notes (typically < 300 lines)
    if (n * m > 120000) {
      return [
        ...a.map((line) => ({ type: "del", text: line })),
        ...b.map((line) => ({ type: "add", text: line })),
      ];
    }

    const dp = Array.from({ length: n + 1 }, () => new Int32Array(m + 1));
    for (let i = n - 1; i >= 0; i--) {
      for (let j = m - 1; j >= 0; j--) {
        dp[i][j] = a[i] === b[j] ? dp[i + 1][j + 1] + 1 : Math.max(dp[i + 1][j], dp[i][j + 1]);
      }
    }

    const out = [];
    let i = 0;
    let j = 0;
    while (i < n && j < m) {
      if (a[i] === b[j]) {
        out.push({ type: "ctx", text: a[i] });
        i++;
        j++;
      } else if (dp[i + 1][j] >= dp[i][j + 1]) {
        out.push({ type: "del", text: a[i] });
        i++;
      } else {
        out.push({ type: "add", text: b[j] });
        j++;
      }
    }
    while (i < n) out.push({ type: "del", text: a[i++] });
    while (j < m) out.push({ type: "add", text: b[j++] });
    return out;
  }

  function renderDiff(container, beforeText, afterText) {
    container.replaceChildren();
    const lines = computeLineDiff(beforeText, afterText);
    for (const item of lines) {
      const div = document.createElement("div");
      if (item.type === "add") {
        div.className = "diff-line diff-add";
        div.textContent = `+ ${item.text}`;
      } else if (item.type === "del") {
        div.className = "diff-line diff-del";
        div.textContent = `- ${item.text}`;
      } else {
        div.className = "diff-line diff-ctx";
        div.textContent = `  ${item.text}`;
      }
      container.appendChild(div);
    }
  }

  async function refreshHealth() {
    try {
      const data = await sendBg({ type: "API_HEALTH" });
      healthBadge.textContent = data.gemini_configured ? "Online" : "Thiếu key";
      healthBadge.className = `badge ${data.gemini_configured ? "badge-ok" : "badge-warn"}`;
      healthMeta.textContent = [
        `Vault: ${data.vault_exists ? "OK" : "Thiếu"}`,
        `yt-dlp: ${data.yt_dlp_available ? "OK" : "Thiếu"}`,
        `Cookies: ${data.cookies_exists ? "OK" : "Thiếu"}`,
        `Indexed: ${data.indexed_notes}`,
      ].join(" • ");
      healthMeta.className = "meta-bar";
    } catch {
      healthBadge.textContent = "Offline";
      healthBadge.className = "badge badge-err";
      healthMeta.textContent = "Chưa kết nối được backend tại 127.0.0.1:8765 (chạy dotnet run)";
      healthMeta.className = "meta-bar";
    }
  }

  function buildPendingCard(job) {
    const card = document.createElement("article");
    card.className = "card";

    const header = document.createElement("div");
    header.className = "card-header";
    const titleEl = document.createElement("h3");
    titleEl.className = "card-title";
    titleEl.textContent = job.title || job.candidate_title || "Ghi chú kiến thức";
    const badge = document.createElement("span");
    badge.className = `badge ${actionBadgeClass(job.suggested_action)}`;
    badge.textContent = `Đề xuất: ${job.suggested_action}`;
    header.appendChild(titleEl);
    header.appendChild(badge);
    card.appendChild(header);

    if (job.reason) {
      const reason = document.createElement("p");
      reason.className = "reason";
      reason.textContent = job.reason;
      card.appendChild(reason);
    }

    if (Array.isArray(job.matches) && job.matches.length > 0) {
      const box = document.createElement("div");
      box.className = "matches";
      const lbl = document.createElement("div");
      lbl.className = "label";
      lbl.textContent = "Note tương đồng (Top 3):";
      box.appendChild(lbl);
      for (const m of job.matches) {
        const row = document.createElement("div");
        row.className = "match-item";
        row.textContent = `${m.note_name} (${Math.round((m.score || 0) * 100)}%)`;
        box.appendChild(row);
      }
      card.appendChild(box);
    }

    const actionWrap = document.createElement("div");
    actionWrap.className = "field-group";
    const actionLabel = document.createElement("label");
    actionLabel.className = "label";
    actionLabel.textContent = "Hành động";
    const actionSelect = document.createElement("select");
    actionSelect.className = "input";
    for (const [val, txt] of [
      ["CREATE", "CREATE — Tạo ghi chú mới"],
      ["MERGE", "MERGE — Backup & hợp nhất vào note có sẵn"],
      ["SKIP", "SKIP — Bỏ qua không lưu"],
    ]) {
      const opt = document.createElement("option");
      opt.value = val;
      opt.textContent = txt;
      if (job.suggested_action === val) opt.selected = true;
      actionSelect.appendChild(opt);
    }
    actionWrap.appendChild(actionLabel);
    actionWrap.appendChild(actionSelect);
    card.appendChild(actionWrap);

    const targetWrap = document.createElement("div");
    targetWrap.className = "field-group";
    const targetLabel = document.createElement("label");
    targetLabel.className = "label";
    targetLabel.textContent = "Ghi chú đích (khi MERGE)";
    const targetSelect = document.createElement("select");
    targetSelect.className = "input";
    const matches = Array.isArray(job.matches) ? job.matches : [];
    if (matches.length === 0) {
      const opt = document.createElement("option");
      opt.value = "";
      opt.textContent = "(Chưa có note tương đồng)";
      targetSelect.appendChild(opt);
    } else {
      for (const m of matches) {
        const opt = document.createElement("option");
        opt.value = m.note_name;
        opt.textContent = m.note_name;
        if (job.target_note === m.note_name) opt.selected = true;
        targetSelect.appendChild(opt);
      }
    }
    targetWrap.appendChild(targetLabel);
    targetWrap.appendChild(targetSelect);
    card.appendChild(targetWrap);

    const titleWrap = document.createElement("div");
    titleWrap.className = "field-group";
    const titleLbl = document.createElement("label");
    titleLbl.className = "label";
    titleLbl.textContent = "Tiêu đề file (khi CREATE)";
    const titleInput = document.createElement("input");
    titleInput.type = "text";
    titleInput.className = "input";
    titleInput.value = job.candidate_title || job.title || "";
    titleWrap.appendChild(titleLbl);
    titleWrap.appendChild(titleInput);
    card.appendChild(titleWrap);

    const folderWrap = document.createElement("div");
    folderWrap.className = "field-group";
    const folderLbl = document.createElement("label");
    folderLbl.className = "label";
    folderLbl.textContent = "Thư mục phân loại (Category)";
    const folderListId = `rto-folders-${job.job_id}`;
    const folderInput = document.createElement("input");
    folderInput.type = "text";
    folderInput.className = "input";
    folderInput.setAttribute("list", folderListId);
    folderInput.placeholder = "Tech-AI, Design-UI, Cooking...";
    folderInput.value = job.folder || "General";
    const folderDatalist = document.createElement("datalist");
    folderDatalist.id = folderListId;
    const defaultCategories = [
      "Tech-AI",
      "Design-UI",
      "Cooking",
      "Productivity",
      "Finance",
      "Health",
      "Career",
      "Lifestyle",
      "General",
    ];
    const folderChoices = Array.from(
      new Set([...(Array.isArray(job.existing_folders) ? job.existing_folders : []), ...defaultCategories])
    );
    for (const f of folderChoices) {
      const opt = document.createElement("option");
      opt.value = f;
      folderDatalist.appendChild(opt);
    }
    folderWrap.appendChild(folderLbl);
    folderWrap.appendChild(folderInput);
    folderWrap.appendChild(folderDatalist);
    card.appendChild(folderWrap);

    const contentWrap = document.createElement("div");
    contentWrap.className = "field-group";
    const contentHeader = document.createElement("div");
    contentHeader.className = "row space-between";
    const contentLbl = document.createElement("label");
    contentLbl.className = "label";
    contentLbl.textContent = "Nội dung Markdown";

    const tools = document.createElement("div");
    tools.className = "inline-actions";

    const copyBtn = document.createElement("button");
    copyBtn.type = "button";
    copyBtn.className = "btn-link";
    copyBtn.textContent = "Copy MD";
    copyBtn.addEventListener("click", async () => {
      try {
        await navigator.clipboard.writeText(textarea.value);
        copyBtn.textContent = "Đã copy!";
        setTimeout(() => { copyBtn.textContent = "Copy MD"; }, 1400);
      } catch {
        showStatus("Không thể copy vào clipboard.", "warn");
      }
    });
    tools.appendChild(copyBtn);

    const diffBox = document.createElement("div");
    diffBox.className = "diff-box hidden";

    let diffBtn = null;
    if (job.original_content) {
      diffBtn = document.createElement("button");
      diffBtn.type = "button";
      diffBtn.className = "btn-link";
      diffBtn.textContent = "Xem Diff";
      diffBtn.addEventListener("click", () => {
        const isHidden = diffBox.classList.contains("hidden");
        if (isHidden) {
          renderDiff(diffBox, job.original_content, textarea.value);
          diffBox.classList.remove("hidden");
          diffBtn.textContent = "Ẩn Diff";
        } else {
          diffBox.classList.add("hidden");
          diffBtn.textContent = "Xem Diff";
        }
      });
      tools.appendChild(diffBtn);
    }

    if (job.candidate_content && job.candidate_content !== job.content) {
      const newBtn = document.createElement("button");
      newBtn.type = "button";
      newBtn.className = "btn-link";
      newBtn.textContent = "Bản mới";
      newBtn.addEventListener("click", () => { textarea.value = job.candidate_content; });

      const mergeBtn = document.createElement("button");
      mergeBtn.type = "button";
      mergeBtn.className = "btn-link";
      mergeBtn.textContent = "Bản gộp";
      mergeBtn.addEventListener("click", () => { textarea.value = job.content; });

      tools.appendChild(newBtn);
      tools.appendChild(mergeBtn);
    }

    contentHeader.appendChild(contentLbl);
    contentHeader.appendChild(tools);

    const textarea = document.createElement("textarea");
    textarea.className = "textarea";
    textarea.value = job.content || job.candidate_content || "";

    contentWrap.appendChild(contentHeader);
    contentWrap.appendChild(diffBox);
    contentWrap.appendChild(textarea);
    card.appendChild(contentWrap);

    function syncVisibility() {
      const act = actionSelect.value;
      targetWrap.classList.toggle("hidden", act !== "MERGE");
      titleWrap.classList.toggle("hidden", act !== "CREATE");
      folderWrap.classList.toggle("hidden", act !== "CREATE");
      contentWrap.classList.toggle("hidden", act === "SKIP");
      if (diffBtn) {
        diffBtn.classList.toggle("hidden", act !== "MERGE");
        if (act !== "MERGE") diffBox.classList.add("hidden");
      }
    }
    actionSelect.addEventListener("change", syncVisibility);
    syncVisibility();

    const confirmBtn = document.createElement("button");
    confirmBtn.type = "button";
    confirmBtn.className = "btn btn-primary full-width";
    confirmBtn.textContent = "Xác nhận lưu vào Obsidian";
    confirmBtn.addEventListener("click", async () => {
      const act = actionSelect.value;
      const payload = { job_id: job.job_id, action: act };
      if (act === "CREATE") {
        payload.title = titleInput.value.trim();
        payload.folder = folderInput.value.trim();
        payload.content = textarea.value;
      } else if (act === "MERGE") {
        payload.target_note = targetSelect.value;
        payload.content = textarea.value;
      }

      confirmBtn.disabled = true;
      confirmBtn.textContent = "Đang lưu...";
      try {
        const res = await sendBg({ type: "API_CONFIRM", payload });
        const backupSuffix = res.backup_file ? ` (Backup: ${res.backup_file})` : "";
        showStatus(`${res.message || "Hoàn tất."}${backupSuffix}`, "success");
        await Promise.all([refreshPending(), refreshHealth()]);
      } catch (err) {
        showStatus(`Xác nhận thất bại: ${err.message}`, "error");
        confirmBtn.disabled = false;
        confirmBtn.textContent = "Xác nhận lưu vào Obsidian";
      }
    });
    card.appendChild(confirmBtn);

    return card;
  }

  async function refreshPending() {
    try {
      const data = await sendBg({ type: "API_PENDING" });
      const items = Array.isArray(data.items) ? data.items : [];
      pendingCountEl.textContent = String(items.length);
      pendingListEl.replaceChildren();

      if (items.length === 0) {
        const empty = document.createElement("p");
        empty.className = "empty-state";
        empty.textContent = "Chưa có bản nháp nào đang chờ duyệt.";
        pendingListEl.appendChild(empty);
        return;
      }

      for (const job of items) {
        pendingListEl.appendChild(buildPendingCard(job));
      }
    } catch (err) {
      pendingCountEl.textContent = "0";
      pendingListEl.replaceChildren();
      const empty = document.createElement("p");
      empty.className = "empty-state";
      empty.textContent = `Không tải được danh sách chờ duyệt: ${err.message}`;
      pendingListEl.appendChild(empty);
    }
  }

  async function pollQueueOnce() {
    try {
      const data = await sendBg({ type: "API_QUEUE_LIST" });
      const items = Array.isArray(data.items) ? data.items : [];
      const activeOrQueued = items.filter((it) => !["done", "error"].includes(it.stage));
      const latest = items[0] || null;

      let newlyDone = false;
      for (const it of items) {
        if ((it.stage === "done" || it.stage === "error") && !seenFinishedQueueIds.has(it.queue_id)) {
          seenFinishedQueueIds.add(it.queue_id);
          if (it.stage === "done") {
            newlyDone = true;
            showStatus(it.message || "Đã tạo bản nháp mới chờ duyệt.", "success");
          } else {
            showStatus(`Phân tích thất bại: ${it.error_detail || "Lỗi không xác định"}`, "error");
          }
        }
      }

      if (newlyDone) {
        await Promise.all([refreshPending(), refreshHealth()]);
      }

      if (activeOrQueued.length > 0) {
        const current = activeOrQueued.find((it) => it.stage !== "queued") || activeOrQueued[0];
        progressBox.classList.remove("hidden");
        const waitingText = data.queued_count > 0 ? ` • Đang chờ: ${data.queued_count}` : "";
        progressHeader.textContent = `Đang xử lý (${current.stage})${waitingText}`;
        updateStepper(current.stage, "active");
        scheduleQueuePoll();
      } else if (latest && latest.stage === "done") {
        progressHeader.textContent = "Hoàn tất hàng đợi";
        updateStepper("done", "done");
        stopQueuePoll();
      } else if (latest && latest.stage === "error") {
        progressHeader.textContent = "Xử lý gặp lỗi";
        updateStepper("extract", "error");
        stopQueuePoll();
      } else {
        stopQueuePoll();
      }
    } catch {
      stopQueuePoll();
    }
  }

  function scheduleQueuePoll() {
    if (queuePollTimer) return;
    queuePollTimer = setInterval(pollQueueOnce, 1200);
  }

  function stopQueuePoll() {
    if (queuePollTimer) {
      clearInterval(queuePollTimer);
      queuePollTimer = null;
    }
  }

  async function enqueueCurrentUrl() {
    const url = urlInput.value.trim();
    if (!url) {
      showStatus("Vui lòng nhập URL cần ghi chú.", "warn");
      return;
    }

    submitBtn.disabled = true;
    clearStatus();
    try {
      const res = await sendBg({ type: "API_QUEUE_ADD", url });
      progressBox.classList.remove("hidden");
      progressHeader.textContent = "Đã đưa vào hàng đợi xử lý nền...";
      updateStepper("download", "active");
      showStatus("Đã thêm vào hàng đợi! Cậu có thể cuộn xem tiếp video khác ngay.", "info");
      userEditedUrl = false;
      scheduleQueuePoll();
      await pollQueueOnce();
    } catch (err) {
      showStatus(`Không thể gửi phân tích: ${err.message}`, "error");
    } finally {
      submitBtn.disabled = false;
    }
  }

  function syncUrlFromPage(force = false) {
    const href = window.location.href;
    if (force || (!userEditedUrl && href !== lastObservedHref)) {
      lastObservedHref = href;
      urlInput.value = href;
      submitBtn.textContent = inferButtonLabel(href);
    }
  }

  function makeDraggable(handle, target) {
    let dragging = false;
    let startX = 0;
    let startY = 0;
    let origRight = 18;
    let origBottom = 18;

    handle.addEventListener("pointerdown", (e) => {
      if (e.target.closest("button")) return;
      dragging = true;
      startX = e.clientX;
      startY = e.clientY;
      const rect = target.getBoundingClientRect();
      origRight = Math.max(8, window.innerWidth - rect.right);
      origBottom = Math.max(8, window.innerHeight - rect.bottom);
      handle.setPointerCapture(e.pointerId);
    });

    handle.addEventListener("pointermove", (e) => {
      if (!dragging) return;
      const dx = e.clientX - startX;
      const dy = e.clientY - startY;
      const nextRight = Math.min(Math.max(8, origRight - dx), window.innerWidth - 120);
      const nextBottom = Math.min(Math.max(8, origBottom - dy), window.innerHeight - 60);
      target.style.right = `${nextRight}px`;
      target.style.bottom = `${nextBottom}px`;
    });

    handle.addEventListener("pointerup", (e) => {
      dragging = false;
      try { handle.releasePointerCapture(e.pointerId); } catch { /* ignore */ }
    });
  }

  function buildOverlay() {
    hostEl = document.createElement("div");
    hostEl.id = "rto-floating-host";
    shadow = hostEl.attachShadow({ mode: "open" });

    const styleEl = document.createElement("style");
    styleEl.textContent = STYLES;
    shadow.appendChild(styleEl);

    panelEl = document.createElement("section");
    panelEl.className = "panel";

    // Header
    const header = document.createElement("header");
    header.className = "header";
    const brand = document.createElement("div");
    brand.className = "brand";
    const title = document.createElement("h1");
    title.className = "title";
    title.textContent = "Reel to Obsidian";
    const sub = document.createElement("p");
    sub.className = "subtitle";
    sub.textContent = "Alt+S • Kiến thức thuần túy → KnowledgeVault";
    brand.appendChild(title);
    brand.appendChild(sub);

    const actions = document.createElement("div");
    actions.className = "header-actions";
    healthBadge = document.createElement("span");
    healthBadge.className = "badge badge-muted";
    healthBadge.textContent = "...";

    const minBtn = document.createElement("button");
    minBtn.type = "button";
    minBtn.className = "icon-btn";
    minBtn.title = "Thu gọn / Mở rộng";
    minBtn.textContent = "—";
    minBtn.addEventListener("click", () => {
      const minimized = panelEl.classList.toggle("minimized");
      minBtn.textContent = minimized ? "+" : "—";
    });

    const closeBtn = document.createElement("button");
    closeBtn.type = "button";
    closeBtn.className = "icon-btn";
    closeBtn.title = "Đóng hộp nổi";
    closeBtn.textContent = "✕";
    closeBtn.addEventListener("click", () => {
      hostEl.style.display = "none";
      stopQueuePoll();
    });

    actions.appendChild(healthBadge);
    actions.appendChild(minBtn);
    actions.appendChild(closeBtn);
    header.appendChild(brand);
    header.appendChild(actions);
    panelEl.appendChild(header);

    // Body
    const body = document.createElement("div");
    body.className = "body";

    healthMeta = document.createElement("div");
    healthMeta.className = "meta-bar hidden";
    body.appendChild(healthMeta);

    // Input Card
    const inputCard = document.createElement("div");
    inputCard.className = "card";
    const inputLabel = document.createElement("label");
    inputLabel.className = "label";
    inputLabel.textContent = "URL đang xem (tự động điền)";
    const urlRow = document.createElement("div");
    urlRow.className = "row";
    urlInput = document.createElement("input");
    urlInput.type = "url";
    urlInput.className = "input";
    urlInput.placeholder = "https://www.instagram.com/reel/...";
    urlInput.addEventListener("input", () => {
      userEditedUrl = true;
      submitBtn.textContent = inferButtonLabel(urlInput.value);
    });

    const syncBtn = document.createElement("button");
    syncBtn.type = "button";
    syncBtn.className = "btn btn-secondary";
    syncBtn.textContent = "URL hiện tại";
    syncBtn.addEventListener("click", () => {
      userEditedUrl = false;
      syncUrlFromPage(true);
    });

    urlRow.appendChild(urlInput);
    urlRow.appendChild(syncBtn);

    submitBtn = document.createElement("button");
    submitBtn.type = "button";
    submitBtn.className = "btn btn-primary full-width";
    submitBtn.textContent = "Ghi chú video vào Obsidian";
    submitBtn.addEventListener("click", enqueueCurrentUrl);

    inputCard.appendChild(inputLabel);
    inputCard.appendChild(urlRow);
    inputCard.appendChild(submitBtn);
    body.appendChild(inputCard);

    // Progress Card
    progressBox = document.createElement("div");
    progressBox.className = "card hidden";
    progressHeader = document.createElement("div");
    progressHeader.className = "label";
    progressHeader.textContent = "Tiến trình phân tích";
    progressSteps = document.createElement("ol");
    progressSteps.className = "progress-steps";
    progressBox.appendChild(progressHeader);
    progressBox.appendChild(progressSteps);
    initStepperDom();
    body.appendChild(progressBox);

    // Status Banner
    statusBox = document.createElement("div");
    statusBox.className = "status-box hidden";
    body.appendChild(statusBox);

    // Pending Section
    const pendingHeader = document.createElement("div");
    pendingHeader.className = "section-header";
    const pendingTitle = document.createElement("h2");
    pendingTitle.className = "section-title";
    pendingTitle.append("Chờ duyệt (");
    pendingCountEl = document.createElement("span");
    pendingCountEl.textContent = "0";
    pendingTitle.appendChild(pendingCountEl);
    pendingTitle.append(")");

    const refreshBtn = document.createElement("button");
    refreshBtn.type = "button";
    refreshBtn.className = "btn btn-ghost";
    refreshBtn.textContent = "Làm mới";
    refreshBtn.addEventListener("click", async () => {
      await Promise.all([refreshHealth(), refreshPending(), pollQueueOnce()]);
    });

    pendingHeader.appendChild(pendingTitle);
    pendingHeader.appendChild(refreshBtn);
    body.appendChild(pendingHeader);

    pendingListEl = document.createElement("div");
    pendingListEl.className = "field-group";
    body.appendChild(pendingListEl);

    panelEl.appendChild(body);
    shadow.appendChild(panelEl);
    document.documentElement.appendChild(hostEl);

    makeDraggable(header, hostEl);

    // Watch SPA URL changes (e.g. scrolling between Instagram Reels)
    urlWatchTimer = setInterval(() => {
      if (hostEl && hostEl.style.display !== "none") {
        syncUrlFromPage(false);
      }
    }, 600);
    window.addEventListener("popstate", () => syncUrlFromPage(false));
  }

  function openOverlay(initialUrl) {
    if (!hostEl) {
      buildOverlay();
    }
    hostEl.style.display = "block";
    panelEl.classList.remove("minimized");
    userEditedUrl = false;
    const url = initialUrl || window.location.href;
    lastObservedHref = url;
    urlInput.value = url;
    submitBtn.textContent = inferButtonLabel(url);
    refreshHealth();
    refreshPending();
    pollQueueOnce();
  }

  chrome.runtime.onMessage.addListener((message) => {
    if (!message || message.type !== "TOGGLE_OVERLAY") {
      return;
    }
    if (hostEl && hostEl.style.display !== "none") {
      hostEl.style.display = "none";
      stopQueuePoll();
    } else {
      openOverlay(message.url);
    }
  });
})();
