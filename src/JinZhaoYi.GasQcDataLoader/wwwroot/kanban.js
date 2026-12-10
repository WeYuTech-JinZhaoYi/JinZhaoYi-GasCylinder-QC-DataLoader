// STD 電子看板：只讀 /api/kanban，每 60 秒重新整理；連線失敗時保留上一次資料並標紅。
// 清單超過一個畫面時每 15 秒自動翻頁。
const REFRESH_MS = 60_000;
const PAGE_MS = 15_000;
const MAX_TODO_ROWS = 4;
const API_BASE_URL = window.GAS_QC_API_BASE_URL ?? location.pathname.replace(/\/[^/]*$/, "");

const $ = (id) => document.getElementById(id);
const pagers = {};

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
    return '<span class="badge status-ok">合格</span>';
  }
  if (normalized === "fail") {
    return '<span class="badge status-error">不合格</span>';
  }
  return `<span class="badge">${escapeHtml(result || "未回寫")}</span>`;
}

function renderTable(bodyId, pageTextId, rows, columns, renderRow) {
  const body = $(bodyId);
  body.innerHTML = rows.length === 0
    ? `<tr><td class="empty" colspan="${columns}">無</td></tr>`
    : rows.map(renderRow).join("");
  paginate(bodyId, pageTextId);
}

// 依面板實際高度算一頁放幾列，超過就分頁。
function paginate(bodyId, pageTextId) {
  const body = $(bodyId);
  const rows = [...body.rows];
  rows.forEach((row) => { row.hidden = false; });
  const container = body.closest(".kanban-body");
  let used = body.parentElement.tHead.offsetHeight;
  let size = 0;
  for (const row of rows) {
    if (used + row.offsetHeight > container.clientHeight) {
      break;
    }
    used += row.offsetHeight;
    size += 1;
  }
  size = Math.max(size, 1);
  const pages = Math.max(Math.ceil(rows.length / size), 1);
  const previous = pagers[bodyId]?.page ?? 0;
  pagers[bodyId] = { pageTextId, size, pages, page: previous < pages ? previous : 0 };
  showPage(bodyId);
}

function showPage(bodyId) {
  const pager = pagers[bodyId];
  const start = pager.page * pager.size;
  [...$(bodyId).rows].forEach((row, index) => {
    row.hidden = index < start || index >= start + pager.size;
  });
  const pageText = $(pager.pageTextId);
  pageText.hidden = pager.pages <= 1;
  pageText.textContent = `第 ${pager.page + 1}／${pager.pages} 頁，每 15 秒換頁`;
}

function turnPages() {
  for (const [bodyId, pager] of Object.entries(pagers)) {
    if (pager.pages > 1) {
      pager.page = (pager.page + 1) % pager.pages;
      showPage(bodyId);
    }
  }
}

function renderTodo(listId, items, total, renderItem) {
  const shown = items.slice(0, MAX_TODO_ROWS).map(renderItem);
  if (items.length === 0) {
    shown.push('<div class="empty">無</div>');
  } else if (total > MAX_TODO_ROWS) {
    shown.push(`<div class="kanban-page-text">另有 ${total - MAX_TODO_ROWS} 筆未顯示</div>`);
  }
  $(listId).innerHTML = shown.join("");
}

function setCount(id, count) {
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

  renderTable("pendingRows", "pendingPage", board.pending.lots, 4, (lot) => `
    <tr>
      <td>${escapeHtml(lot.lotNo)}</td>
      <td>${escapeHtml(lot.sampleName || "-")}</td>
      <td class="num">${lot.portRowCount}</td>
      <td>${formatDateTime(lot.lastImportedAt)}</td>
    </tr>`);

  renderTable("qcRows", "qcPage", board.qc.dayLots, 4, (lot) => `
    <tr>
      <td>${escapeHtml(lot.lotNo)}</td>
      <td>${escapeHtml(lot.sampleName || "-")}</td>
      <td>${resultBadge(lot.result)}</td>
      <td>${formatDateTime(lot.lastExportedAt)}</td>
    </tr>`);

  const failLots = board.todo.qcFailLots;
  setCount("failCount", failLots.length);
  renderTodo("failList", failLots, failLots.length, (lot) => `
    <div class="row-item missing">
      <div class="title-line"><span>${escapeHtml(lot.lotNo)}　${escapeHtml(lot.sampleName || "")}</span><span class="when">${formatDateTime(lot.lastExportedAt)}</span></div>
      <div class="meta">${escapeHtml(lot.failDesc || "未記錄不合格原因")}</div>
    </div>`);

  setCount("errorCount", board.todo.importErrorCount);
  renderTodo("errorList", board.todo.importErrors, board.todo.importErrorCount, (error) => {
    const where = [
      error.lotNo ? `批號 ${escapeHtml(error.lotNo)}` : "",
      error.port ? `PORT ${escapeHtml(error.port)}` : ""
    ].filter(Boolean).join("，");
    const times = error.occurrenceCount > 1 ? `（${error.occurrenceCount} 次）` : "";
    return `
    <div class="row-item missing">
      <div class="title-line"><span>${escapeHtml(error.errorType || "匯入錯誤")}</span><span class="when">${formatDateTime(error.lastOccurredAt)}${times}</span></div>
      <div class="meta">${where ? `${where}：` : ""}${escapeHtml(error.message || "")}${error.suggestedAction ? `<br>建議：${escapeHtml(error.suggestedAction)}` : ""}</div>
    </div>`;
  });
}

async function refresh() {
  const updateText = $("updateText");
  try {
    const response = await fetch(buildApiUrl(), { cache: "no-store" });
    const payload = await response.json().catch(() => null);
    if (!response.ok || !payload) {
      throw new Error(payload?.message || `HTTP ${response.status}`);
    }
    render(payload);
    updateText.textContent = `${formatClock(new Date())} 更新，每 60 秒自動更新`;
    updateText.classList.remove("error");
  } catch (error) {
    updateText.textContent = `${formatClock(new Date())} 更新失敗：${error.message}，顯示上一次資料`;
    updateText.classList.add("error");
  }
}

function tickClock() {
  $("clockText").textContent = formatClock(new Date());
}

tickClock();
setInterval(tickClock, 1000);
refresh();
setInterval(refresh, REFRESH_MS);
setInterval(turnPages, PAGE_MS);
window.addEventListener("resize", () => {
  for (const [bodyId, pager] of Object.entries(pagers)) {
    paginate(bodyId, pager.pageTextId);
  }
});
