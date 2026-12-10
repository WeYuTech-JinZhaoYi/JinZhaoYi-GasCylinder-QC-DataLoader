// A 電子看板：只讀 /api/kanban，每 60 秒重新整理；連線失敗時保留上一份資料並標紅。
const REFRESH_MS = 60_000;
const MAX_TABLE_ROWS = 12;
const MAX_TODO_ROWS = 6;
const API_BASE_URL = window.GAS_QC_API_BASE_URL ?? location.pathname.replace(/\/[^/]*$/, "");

const $ = (id) => document.getElementById(id);

function buildApiUrl() {
  const page = new URLSearchParams(location.search);
  const query = new URLSearchParams();
  for (const key of ["date", "days"]) {
    const value = page.get(key);
    if (value) {
      query.set(key, value);
    }
  }
  const text = query.toString();
  return `${API_BASE_URL}/api/kanban${text ? `?${text}` : ""}`;
}

function escapeHtml(value) {
  return String(value ?? "")
    .replaceAll("&", "&amp;")
    .replaceAll("<", "&lt;")
    .replaceAll(">", "&gt;")
    .replaceAll('"', "&quot;")
    .replaceAll("'", "&#39;");
}

function pad(value) {
  return String(value).padStart(2, "0");
}

function formatDate(yyyymmdd) {
  return /^\d{8}$/.test(yyyymmdd ?? "")
    ? `${yyyymmdd.slice(0, 4)}/${yyyymmdd.slice(4, 6)}/${yyyymmdd.slice(6, 8)}`
    : "----/--/--";
}

function formatDateTime(value) {
  if (!value) {
    return "-";
  }
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) {
    return "-";
  }
  return `${pad(date.getMonth() + 1)}/${pad(date.getDate())} ${pad(date.getHours())}:${pad(date.getMinutes())}`;
}

function formatClock(date) {
  return `${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(date.getSeconds())}`;
}

function resultBadge(result) {
  const normalized = (result ?? "").trim().toLowerCase();
  if (normalized === "pass") {
    return '<span class="result result-pass">■ 合格</span>';
  }
  if (normalized === "fail") {
    return '<span class="result result-fail">■ 不合格</span>';
  }
  return `<span class="result result-other">■ ${escapeHtml(result || "未回寫")}</span>`;
}

function renderTable(bodyId, moreId, rows, columns, renderRow) {
  const body = $(bodyId);
  const more = $(moreId);
  if (rows.length === 0) {
    body.innerHTML = `<tr><td class="empty" colspan="${columns}">無</td></tr>`;
    more.hidden = true;
    return;
  }
  body.innerHTML = rows.slice(0, MAX_TABLE_ROWS).map(renderRow).join("");
  more.hidden = rows.length <= MAX_TABLE_ROWS;
  more.textContent = `另有 ${rows.length - MAX_TABLE_ROWS} 筆未顯示`;
}

function renderList(listId, items, total, renderItem, emptyText) {
  const list = $(listId);
  if (items.length === 0) {
    list.innerHTML = `<li class="empty">${emptyText}</li>`;
    return;
  }
  const shown = items.slice(0, MAX_TODO_ROWS).map(renderItem);
  if (total > MAX_TODO_ROWS) {
    shown.push(`<li class="empty">另有 ${total - MAX_TODO_ROWS} 筆未顯示</li>`);
  }
  list.innerHTML = shown.join("");
}

function setBadge(id, count) {
  const badge = $(id);
  badge.textContent = count;
  badge.classList.toggle("is-alert", count > 0);
}

function render(board) {
  const windowLabel = `近 ${board.lookbackDays} 天（${formatDate(board.windowStartDate)} 起）`;
  $("boardDate").textContent = formatDate(board.date);
  $("windowText").textContent = `待計算與待處理統計：${windowLabel}`;

  $("stdRows").textContent = board.imports.stdRows;
  $("stdLots").textContent = board.imports.stdLots;
  $("portRows").textContent = board.imports.portRows;
  $("portLots").textContent = board.imports.portLots;
  $("pendingCount").textContent = board.pending.lotCount;
  $("dayPass").textContent = board.qc.day.pass;
  $("dayFail").textContent = board.qc.day.fail;
  $("windowPass").textContent = `近 ${board.lookbackDays} 天 ${board.qc.window.pass} 批`;
  $("dayOther").textContent = board.qc.day.other > 0
    ? `另有 ${board.qc.day.other} 批查無寫回結果`
    : `近 ${board.lookbackDays} 天 ${board.qc.window.fail} 批`;
  $("pendingHint").textContent = windowLabel;
  $("todoHint").textContent = windowLabel;

  const todoTotal = board.todo.qcFailLots.length + board.todo.importErrorCount;
  $("todoTotal").textContent = todoTotal;
  $("todoBox").classList.toggle("is-alert", todoTotal > 0);

  renderTable("pendingRows", "pendingMore", board.pending.lots, 4, (lot) => `
    <tr>
      <td>${escapeHtml(lot.lotNo)}</td>
      <td>${escapeHtml(lot.sampleName || "-")}</td>
      <td class="num">${lot.portRowCount}</td>
      <td>${formatDateTime(lot.lastImportedAt)}</td>
    </tr>`);

  renderTable("qcRows", "qcMore", board.qc.dayLots, 4, (lot) => `
    <tr>
      <td>${escapeHtml(lot.lotNo)}</td>
      <td>${escapeHtml(lot.sampleName || "-")}</td>
      <td>${resultBadge(lot.result)}</td>
      <td>${formatDateTime(lot.lastExportedAt)}</td>
    </tr>`);

  const failLots = board.todo.qcFailLots;
  setBadge("failCount", failLots.length);
  renderList("failList", failLots, failLots.length, (lot) => `
    <li>
      <div class="todo-main"><span><span class="num-font">${escapeHtml(lot.lotNo)}</span>${lot.sampleName ? `<span class="todo-tag">${escapeHtml(lot.sampleName)}</span>` : ""}</span><span>${formatDateTime(lot.lastExportedAt)}</span></div>
      <div class="todo-detail">${escapeHtml(lot.failDesc || "未記錄不合格原因")}</div>
    </li>`, "無");

  setBadge("errorCount", board.todo.importErrorCount);
  renderList("errorList", board.todo.importErrors, board.todo.importErrorCount, (error) => `
    <li>
      <div class="todo-main"><span>${escapeHtml(error.errorType || "匯入錯誤")}${error.lotNo ? `<span class="todo-tag">批號 ${escapeHtml(error.lotNo)}</span>` : ""}${error.port ? `<span class="todo-tag">PORT ${escapeHtml(error.port)}</span>` : ""}</span><span>${formatDateTime(error.lastOccurredAt)}${error.occurrenceCount > 1 ? `（${error.occurrenceCount} 次）` : ""}</span></div>
      <div class="todo-detail">${escapeHtml(error.message || "")}${error.suggestedAction ? `<br>建議：${escapeHtml(error.suggestedAction)}` : ""}</div>
    </li>`, "無");
}

async function refresh() {
  const updateText = $("updateText");
  const updateLine = updateText.parentElement;
  try {
    const response = await fetch(buildApiUrl(), { cache: "no-store" });
    const payload = await response.json().catch(() => null);
    if (!response.ok || !payload) {
      throw new Error(payload?.message || `HTTP ${response.status}`);
    }
    render(payload);
    updateText.textContent = `${formatClock(new Date())} 更新，每 60 秒自動更新`;
    updateLine.classList.remove("is-error");
  } catch (error) {
    updateText.textContent = `${formatClock(new Date())} 更新失敗：${error.message}，顯示上一次資料`;
    updateLine.classList.add("is-error");
  }
}

refresh();
setInterval(refresh, REFRESH_MS);
