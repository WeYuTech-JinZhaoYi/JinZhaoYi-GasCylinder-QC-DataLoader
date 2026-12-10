// STD 電子看板：只讀 /api/kanban，每 60 秒重新整理；連線失敗時保留上一次資料並在頁首紅字說明。
// 表格超過可用高度時每 15 秒自動翻頁，頁數寫在深藍標題列右側。
const REFRESH_MS = 60_000;
const PAGE_MS = 15_000;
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

function toDate(value) {
  if (!value) {
    return null;
  }
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? null : date;
}

function formatDateTime(value) {
  const date = toDate(value);
  return date
    ? `${pad(date.getMonth() + 1)}/${pad(date.getDate())} ${pad(date.getHours())}:${pad(date.getMinutes())}`
    : "-";
}

function formatTime(value) {
  const date = toDate(value);
  return date ? `${pad(date.getHours())}:${pad(date.getMinutes())}` : "-";
}

function formatClock(date) {
  return `${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(date.getSeconds())}`;
}

function resultText(result) {
  const normalized = (result ?? "").trim().toLowerCase();
  if (normalized === "pass") {
    return '<td class="ok">合格</td>';
  }
  if (normalized === "fail") {
    return '<td class="ng">不合格</td>';
  }
  return `<td class="gr">${escapeHtml(result || "未回寫")}</td>`;
}

function isFail(result) {
  return (result ?? "").trim().toLowerCase() === "fail";
}

function renderTable(bodyId, hintId, hint, rows, columns, renderRow) {
  $(bodyId).innerHTML = rows.length === 0
    ? `<tr><td class="empty" colspan="${columns}">無</td></tr>`
    : rows.map(renderRow).join("");
  paginate(bodyId, hintId, hint);
}

// 依區塊實際高度算一頁放幾列，超過就分頁。
function paginate(bodyId, hintId, hint) {
  const body = $(bodyId);
  const rows = [...body.rows];
  rows.forEach((row) => { row.hidden = false; });
  const container = body.closest(".block-body");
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
  pagers[bodyId] = { hintId, hint, size, pages, page: previous < pages ? previous : 0 };
  showPage(bodyId);
}

function showPage(bodyId) {
  const pager = pagers[bodyId];
  const start = pager.page * pager.size;
  [...$(bodyId).rows].forEach((row, index) => {
    row.hidden = index < start || index >= start + pager.size;
  });
  $(pager.hintId).textContent = pager.pages > 1
    ? `${pager.hint}，第 ${pager.page + 1}／${pager.pages} 頁`
    : pager.hint;
}

function turnPages() {
  for (const [bodyId, pager] of Object.entries(pagers)) {
    if (pager.pages > 1) {
      pager.page = (pager.page + 1) % pager.pages;
      showPage(bodyId);
    }
  }
}

function render(board) {
  const days = `近 ${board.lookbackDays} 天`;
  $("boardDate").textContent = formatDate(board.date);
  $("windowText").textContent = `資料來源：STD 系統資料庫（待計算與待處理統計自 ${formatDate(board.windowStartDate)} 起）`;

  $("stdRows").textContent = board.imports.stdRows;
  $("stdLots").textContent = board.imports.stdLots;
  $("portRows").textContent = board.imports.portRows;
  $("portLots").textContent = board.imports.portLots;
  $("pendingCount").textContent = board.pending.lotCount;
  $("dayPass").textContent = board.qc.day.pass;
  $("dayFail").textContent = board.qc.day.fail;

  const failLots = board.todo.qcFailLots;
  const todoTotal = failLots.length + board.todo.importErrorCount;
  $("todoTotal").textContent = todoTotal;
  $("todoCell").className = todoTotal > 0 ? "ng" : "";

  renderTable("pendingRows", "pendingHint", days, board.pending.lots, 4, (lot) => `
    <tr>
      <td>${escapeHtml(lot.lotNo)}</td>
      <td>${escapeHtml(lot.sampleName || "-")}</td>
      <td>${lot.portRowCount}</td>
      <td>${formatDateTime(lot.lastImportedAt)}</td>
    </tr>`);

  const otherNote = board.qc.day.other > 0 ? `，另 ${board.qc.day.other} 批查無寫回` : "";
  renderTable("qcRows", "qcHint", `正式匯出後寫回${otherNote}`, board.qc.dayLots, 4, (lot) => `
    <tr${isFail(lot.result) ? ' class="alert"' : ""}>
      <td>${escapeHtml(lot.lotNo)}</td>
      <td>${escapeHtml(lot.sampleName || "-")}</td>
      ${resultText(lot.result)}
      <td>${formatTime(lot.lastExportedAt)}</td>
    </tr>`);

  const todoRows = [
    ...failLots.map((lot) => ({
      type: "QC 不合格",
      lotNo: lot.lotNo,
      content: escapeHtml(lot.failDesc || "未記錄不合格原因"),
      time: formatDateTime(lot.lastExportedAt)
    })),
    ...board.todo.importErrors.map((error) => {
      const port = error.port ? `PORT ${escapeHtml(error.port)}：` : "";
      const times = error.occurrenceCount > 1 ? `（${error.occurrenceCount} 次）` : "";
      const advice = error.suggestedAction ? `<br><span class="gr">${escapeHtml(error.suggestedAction)}</span>` : "";
      return {
        type: "匯入錯誤",
        lotNo: error.lotNo,
        content: `${port}${escapeHtml(error.message || error.errorType || "")}${times}${advice}`,
        time: formatDateTime(error.lastOccurredAt)
      };
    })
  ];
  const hiddenErrors = board.todo.importErrorCount - board.todo.importErrors.length;
  const todoHint = hiddenErrors > 0 ? `${days}，共 ${todoTotal} 件（${hiddenErrors} 件未列出）` : `${days}，共 ${todoTotal} 件`;
  renderTable("todoRows", "todoHint", todoHint, todoRows, 4, (item) => `
    <tr class="alert">
      <td class="ng">${item.type}</td>
      <td>${escapeHtml(item.lotNo || "-")}</td>
      <td class="wrap-text">${item.content}</td>
      <td>${item.time}</td>
    </tr>`);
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
    updateText.textContent = "每 60 秒自動更新";
    updateText.classList.remove("is-error");
  } catch (error) {
    updateText.textContent = `${formatClock(new Date())} 連線失敗（${error.message}），顯示上一次資料`;
    updateText.classList.add("is-error");
  }
}

function tickClock() {
  const now = new Date();
  $("clockText").textContent = `${pad(now.getHours())}:${pad(now.getMinutes())}`;
}

tickClock();
setInterval(tickClock, 1000);
refresh();
setInterval(refresh, REFRESH_MS);
setInterval(turnPages, PAGE_MS);
window.addEventListener("resize", () => {
  for (const [bodyId, pager] of Object.entries(pagers)) {
    paginate(bodyId, pager.hintId, pager.hint);
  }
});
