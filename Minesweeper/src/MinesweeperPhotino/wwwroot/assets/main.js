// Фронтенд Photino-версии «Сапёра».
// Логика — в .NET (GameEngine); здесь только отрисовка и ввод.
"use strict";

const send = (obj) => window.external.sendMessage(JSON.stringify(obj));

// --- Ассеты: data-URL из embedded-ресурсов запрашиваются через .NET по требованию.
// Проще: .NET отдаёт список base64 при старте. Но чтобы не усложнять протокол,
// используем picsum-независимый путь: .NET отдаёт их в сообщении type=assets.
const ASSETS = {};          // имя → data-URL
const IMAGES = [];          // предзагруженные Image для board

// --- Состояние ---
let width = 0, height = 0, state = "NotStarted";
let awaitingName = false;
let leftDownOnBoard = false;
let longPressTimer = null;
let longPressCell = null;
let suppressNextMouseUp = false;
let lastCells = [];

const board = document.getElementById("board");
const mineCounter = document.getElementById("mineCounter");
const timerDisplay = document.getElementById("timerDisplay");
const smileyImg = document.getElementById("smileyImg");
const promptOverlay = document.getElementById("promptOverlay");
const playerNameInput = document.getElementById("playerName");

// --- Меню (панели по клику; закрытие по клику вне) ---
for (const menu of document.querySelectorAll(".menu")) {
    const btn = menu.querySelector("button");
    btn.addEventListener("click", (e) => {
        e.stopPropagation();
        const wasOpen = menu.classList.contains("open");
        closeAllMenus();
        if (!wasOpen) menu.classList.add("open");
    });
}
document.addEventListener("click", closeAllMenus);
function closeAllMenus() {
    document.querySelectorAll(".menu.open").forEach(m => m.classList.remove("open"));
}
for (const item of document.querySelectorAll(".dropdown .item")) {
    item.addEventListener("click", (e) => {
        e.stopPropagation();
        closeAllMenus();
        const cmd = item.dataset.cmd;
        if (cmd === "beginner" || cmd === "intermediate" || cmd === "expert") {
            send({ action: "setLevel", level: cmd });
        } else {
            send({ action: cmd });
        }
    });
}

// --- Смайлик ---
document.getElementById("smiley").addEventListener("click", () => send({ action: "newGame" }));

// --- Ввод на поле ---
board.addEventListener("mousedown", (e) => {
    const cell = cellFromEvent(e);
    if (e.button === 0) {
        leftDownOnBoard = true;
        longPressCell = cell;
        startLongPress();
        // Смайлик «о» — при зажатии ЛКМ над полем (в Won/Lost не показывается).
        if ((state === "InProgress" || state === "NotStarted")) {
            setSmiley("smiley_oh");
        }
    }
});
board.addEventListener("mouseup", (e) => {
    stopLongPress();
    const cell = cellFromEvent(e);
    if (e.button === 0) {
        leftDownOnBoard = false;
        if (suppressNextMouseUp) { suppressNextMouseUp = false; resetSmiley(); return; }
        resetSmiley();
        if (!cell) return;
        if (e.ctrlKey) {
            send({ action: "cycleMark", x: cell.x, y: cell.y });
        } else if (cellState(cell) === "opened") {
            // ЛКМ по открытой цифре — аккорд (также по Empty — ядро игнорирует).
            send({ action: "chord", x: cell.x, y: cell.y });
        } else {
            send({ action: "openCell", x: cell.x, y: cell.y });
        }
    } else if (e.button === 2) {
        if (cell) send({ action: "cycleMark", x: cell.x, y: cell.y });
    }
});
board.addEventListener("contextmenu", (e) => e.preventDefault());
board.addEventListener("mouseleave", () => {
    if (state === "InProgress" || state === "NotStarted") resetSmiley();
});

function cellFromEvent(e) {
    const rect = board.getBoundingClientRect();
    const x = Math.floor((e.clientX - rect.left) / 24);
    const y = Math.floor((e.clientY - rect.top) / 24);
    if (x < 0 || x >= width || y < 0 || y >= height) return null;
    return { x, y };
}
function cellState(cell) {
    // Открытость клетки различаем по текущим кодам ассетов.
    const code = lastCells.find(c => c.x === cell.x && c.y === cell.y)?.s ?? "closed";
    return (code === "empty" || code.startsWith("n") || code === "mine" || code === "exploded") ? "opened" : "closed";
}

// --- Долгое нажатие (~0,5 с) — метка, как по ПКМ ---
function startLongPress() {
    stopLongPress();
    longPressTimer = setTimeout(() => {
        if (leftDownOnBoard && longPressCell
            && (state === "InProgress" || state === "NotStarted")) {
            suppressNextMouseUp = true;
            resetSmiley();
            send({ action: "cycleMark", x: longPressCell.x, y: longPressCell.y });
        }
    }, 500);
}
function stopLongPress() {
    if (longPressTimer) { clearTimeout(longPressTimer); longPressTimer = null; }
}

// --- Смайлик по состоянию ---
function setSmiley(name) {
    if (ASSETS[name]) smileyImg.src = ASSETS[name];
}
function resetSmiley() {
    if (state === "Won") setSmiley("smiley_win");
    else if (state === "Lost") setSmiley("smiley_lose");
    else setSmiley("smiley");
}

// --- Код ассета → список картинок клетки ---
function cellImages(code) {
    switch (code) {
        case "closed": return ["cell_closed"];
        case "flag": return ["cell_closed", "cell_flag"];
        case "flag_won": return ["cell_closed", "cell_flag"];
        case "question": return ["cell_closed", "cell_question"];
        case "wrong_flag": return ["cell_wrong_flag"];
        case "exploded": return ["cell_exploded"];
        case "mine": return ["cell_empty", "bomb"];
        case "empty": return ["cell_empty"];
        default:
            if (code.startsWith("n")) return ["cell_empty", "digit_" + code.slice(1)];
            return ["cell_closed"];
    }
}

// --- Отрисовка ---
function render(cells) {
    lastCells = cells;
    board.style.gridTemplateColumns = `repeat(${width}, 24px)`;
    board.innerHTML = "";
    for (let y = 0; y < height; y++) {
        for (let x = 0; x < width; x++) {
            const code = cells[y * width + x].s;
            const wrap = document.createElement("div");
            wrap.style.position = "relative";
            wrap.style.width = "24px";
            wrap.style.height = "24px";
            for (const asset of cellImages(code)) {
                const img = document.createElement("img");
                img.className = "cell";
                img.style.position = "absolute";
                img.style.left = "0";
                img.style.top = "0";
                img.src = ASSETS[asset] ?? "";
                wrap.appendChild(img);
            }
            board.appendChild(wrap);
        }
    }
}

function renderLed(el, value, allowMinus) {
    el.innerHTML = "";
    let names;
    if (allowMinus && value < 0) {
        names = ["minus", ...String(Math.min(Math.abs(value), 99)).padStart(2, "0").split("").map(c => "timer_" + c)];
    } else {
        names = String(Math.max(0, Math.min(value, 999))).padStart(3, "0").split("").map(c => "timer_" + c);
    }
    for (const n of names) {
        const img = document.createElement("img");
        img.src = ASSETS[n] ?? "";
        el.appendChild(img);
    }
}

// --- NamePrompt (оверлей) ---
document.getElementById("promptOk").addEventListener("click", () => {
    promptOverlay.classList.remove("visible");
    send({ action: "setName", name: playerNameInput.value });
});
document.getElementById("promptCancel").addEventListener("click", () => {
    promptOverlay.classList.remove("visible");
    send({ action: "setName", name: null });
});
playerNameInput.addEventListener("keydown", (e) => {
    if (e.key === "Enter") document.getElementById("promptOk").click();
    if (e.key === "Escape") document.getElementById("promptCancel").click();
});

// --- Сообщения от .NET ---
window.external.receiveMessage((raw) => {
    const msg = JSON.parse(raw);
    if (msg.type === "assets") {
        for (const [name, url] of Object.entries(msg.assets)) ASSETS[name] = url;
        send({ action: "ready" });
        return;
    }
    if (msg.type === "state") {
        width = msg.width; height = msg.height; state = msg.state;
        awaitingName = !!msg.awaitingName;
        render(msg.cells);
        renderLed(mineCounter, msg.mines, true);
        renderLed(timerDisplay, msg.timer, false);
        resetSmiley();
        if (awaitingName) {
            playerNameInput.value = "Игрок";
            promptOverlay.classList.add("visible");
            playerNameInput.focus();
            playerNameInput.select();
        } else if (!promptOverlay.classList.contains("visible")) {
            promptOverlay.classList.remove("visible");
        }
        if (!awaitingName) promptOverlay.classList.remove("visible");
    }
});

// Таймер LED обновляется тиками .NET-событий; дополнительно опрашиваем раз в 200 мс,
// пока идёт игра (Elapsed тикает без клеточных событий).
setInterval(() => {
    if (state === "InProgress") send({ action: "tick" });
}, 200);

// Рукопожатие: сообщаем .NET, что страница готова принимать ассеты.
send({ action: "hello" });
