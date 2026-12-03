// MinesweeperScreen.cs
using System.Diagnostics;
using Duxel.Core;
using static Duxel.Core.Ui;
using Duxel.Windows.App;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Engine;
using MinesweeperCore.Events;
using MinesweeperCore.Infrastructure;

namespace MinesweeperDuxel
{
    internal sealed class MinesweeperScreen : UiScreen
    {
        private readonly GameEngine _engine;
        private readonly IRecordStore _recordStore;
        private readonly DuxelAssets _assets = new();

        private CellPoint? _triggerCell;
        private CellPoint? _pressCell;
        private double _pressSeconds;
        private bool _pressHandled;
        private bool _smileyOh;
        private bool _wonPending;

        // Stopwatch для измерения длительности удержания ЛКМ.
        private readonly Stopwatch _pressWatch = new();

        // Размеры окна из Program.cs (фиксированы).
        private const float WindowWidth = 760f;
        private const float WindowHeight = 540f;

        private enum DialogKind
        {
            None,
            Records,
            About,
            Controls,
            NamePrompt
        }

        private DialogKind _dialog = DialogKind.None;
        private bool _dialogOpened;
        private string _nameValue = "Игрок";
        private string _nameResult = "Игрок";
        private bool _nameOk;

        private const string ControlsHelpText =
            "ЛКМ — открыть клетку; повторный ЛКМ по открытой цифре — аккорд (открыть соседей)." + "\n" +
            "ПКМ — метка: флаг → вопрос → пусто." + "\n" +
            "Ctrl+ЛКМ или долгое нажатие (~0,5 с) — то же, что ПКМ.";

        public MinesweeperScreen()
        {
            _recordStore = new JsonRecordStore();
            _engine = new GameEngine(new SystemRandomProvider(), _recordStore);

            _engine.GameStateChanged += OnGameStateChanged;
        }

        private void OnGameStateChanged(object? sender, GameStateChangedEventArgs e)
        {
            if (e.NewState == GameState.Won)
                _wonPending = true;
        }

        // --- Геометрия: клетки 24×24 (×масштаб), поле центрируется в окне ---

        private static float Scale(UiImmediateContext ui) => ui.ContentScale;
        private static int CellSize(UiImmediateContext ui) => (int)Math.Round(24 * Scale(ui));

        private (float X, float Y, float W, float H) BoardRect(UiImmediateContext ui)
        {
            int cell = CellSize(ui);
            float boardW = _engine.Width * cell;
            float boardH = _engine.Height * cell;
            float top = ui.GetMainMenuBarHeight() + 48 * Scale(ui);

            // Используем фиксированные размеры окна вместо IO.DisplaySize.
            float x = (WindowWidth - boardW) / 2f;
            float y = top + Math.Max(0f, (WindowHeight - top - boardH) / 2f);
            return (x, y, boardW, boardH);
        }

        private CellPoint? ToCellPoint(UiImmediateContext ui, UiVector2 mouse)
        {
            var (x, y, _, _) = BoardRect(ui);
            int cell = CellSize(ui);
            float cx = (mouse.X - x) / cell;
            float cy = (mouse.Y - y) / cell;
            if (cx < 0 || cy < 0 || cx >= _engine.Width || cy >= _engine.Height)
                return null;
            return new CellPoint((int)cx, (int)cy);
        }

        // --- Главный проход кадра ---

        public override void Render(UiImmediateContext ui)
        {
            if (_dialog != DialogKind.None && !_dialogOpened)
            {
                ui.OpenPopup(DialogId(_dialog));
                _dialogOpened = true;
            }

            DrawMenu(ui);
            DrawTopPanel(ui);
            DrawBoard(ui);
            HandleInput(ui);
            DrawDialogs(ui);

            if (_wonPending)
            {
                _wonPending = false;
                if (_engine.Difficulty != DifficultyLevel.Custom)
                {
                    bool isNewRecord = _engine.Records.Any(r => Math.Abs(r.TimeSeconds - _engine.Elapsed.TotalSeconds) < 0.1);
                    OpenDialog(isNewRecord ? DialogKind.NamePrompt : DialogKind.Records);
                }
            }
        }

        private static string DialogId(DialogKind dialog) => dialog switch
        {
            DialogKind.Records => "records",
            DialogKind.About => "about",
            DialogKind.Controls => "controls",
            DialogKind.NamePrompt => "name_prompt",
            _ => "none"
        };

        private void OpenDialog(DialogKind dialog)
        {
            _dialog = dialog;
            _dialogOpened = false;
            if (dialog == DialogKind.NamePrompt)
            {
                _nameValue = "Игрок";
                _nameOk = false;
            }
        }

        // --- Меню ---

        private void DrawMenu(UiImmediateContext ui)
        {
            if (ui.BeginMainMenuBar())
            {
                if (ui.BeginMenu("Игра"))
                {
                    if (ui.MenuItem("Новая игра", false, true)) StartGame(_engine.Settings);
                    ui.Separator();
                    if (ui.MenuItem("Новичок", false, true)) StartGame(DifficultyPresets.Beginner);
                    if (ui.MenuItem("Любитель", false, true)) StartGame(DifficultyPresets.Intermediate);
                    if (ui.MenuItem("Профессионал", false, true)) StartGame(DifficultyPresets.Expert);
                    ui.Separator();
                    if (ui.MenuItem("Выход", false, true)) DuxelWindowsApp.Exit();
                    ui.EndMenu();
                }
                if (ui.BeginMenu("Справка"))
                {
                    if (ui.MenuItem("Лучшие результаты", false, true)) OpenDialog(DialogKind.Records);
                    ui.Separator();
                    if (ui.MenuItem("Управление", false, true)) OpenDialog(DialogKind.Controls);
                    ui.Separator();
                    if (ui.MenuItem("О программе", false, true)) OpenDialog(DialogKind.About);
                    ui.EndMenu();
                }
                ui.EndMainMenuBar();
            }
        }

        private void StartGame(GameSettings settings)
        {
            _triggerCell = null;
            _pressCell = null;
            _pressHandled = false;
            _pressWatch.Reset();
            _engine.StartNewGame(settings);
        }

        // --- TopPanel: LED-счётчики и смайлик ---

        private static readonly UiColor White = new(255, 255, 255, 255);

        private void DrawTopPanel(UiImmediateContext ui)
        {
            float scale = Scale(ui);
            var (boardX, _, boardW, _) = BoardRect(ui);
            float topY = ui.GetMainMenuBarHeight();
            int digitW = (int)Math.Round(24 * scale);
            int digitH = (int)Math.Round(32 * scale);
            var drawList = ui.GetBackgroundDrawList();

            int remaining = _engine.RemainingMines;
            string counter = remaining >= 0
                ? Math.Clamp(remaining, 0, 999).ToString().PadLeft(3, '0')
                : "-" + Math.Min(Math.Abs(remaining), 99).ToString().PadLeft(2, '0');
            DrawLed(ui, drawList, boardX, topY + 8 * scale, counter, digitW, digitH);

            int seconds = Math.Min((int)_engine.Elapsed.TotalSeconds, 999);
            DrawLed(ui, drawList, boardX + boardW - 3 * digitW, topY + 8 * scale,
                seconds.ToString().PadLeft(3, '0'), digitW, digitH);

            string smiley = _engine.State switch
            {
                GameState.Won => "smiley_win",
                GameState.Lost => "smiley_lose",
                _ => _smileyOh ? "smiley_oh" : "smiley"
            };
            int smileySize = (int)Math.Round(28 * scale);
            var smileyTexture = _assets.Get(ui, smiley, smileySize);
            float cx = boardX + boardW / 2f;
            ui.SetCursorScreenPos(new UiVector2(cx - smileySize / 2f, topY + 8 * scale));
            if (ui.ImageButton("smiley", smileyTexture.TextureId, new UiVector2(smileySize, smileySize), null))
                StartGame(_engine.Settings);
        }

        private void DrawLed(UiImmediateContext ui, UiDrawListBuilder drawList, float left, float top, string text, int digitW, int digitH)
        {
            for (int i = 0; i < text.Length && i < 3; i++)
            {
                string name = text[i] == '-' ? "minus" : $"timer_{text[i]}";
                // ФИКС: раньше было Math.Max(digitW, digitH) — ассет 24×32
                // ресайзился в квадрат 32×32 и растягивался по ширине.
                // Теперь текстура создаётся точно под целевой размер.
                var texture = _assets.Get(ui, name, digitW, digitH);
                var pMin = new UiVector2(left + i * digitW, top);
                var pMax = new UiVector2(left + (i + 1) * digitW, top + digitH);
                drawList.AddImage(texture.TextureId, pMin, pMax, new UiVector2(0, 0), new UiVector2(1, 1), White);
            }
        }

        // --- Поле ---

        private void DrawBoard(UiImmediateContext ui)
        {
            int cell = CellSize(ui);
            var (x, y, _, _) = BoardRect(ui);
            var drawList = ui.GetBackgroundDrawList();

            for (int bx = 0; bx < _engine.Width; bx++)
                for (int by = 0; by < _engine.Height; by++)
                {
                    var info = _engine.GetCell(new CellPoint(bx, by));
                    float px = x + bx * cell;
                    float py = y + by * cell;
                    var pMin = new UiVector2(px, py);
                    var pMax = new UiVector2(px + cell, py + cell);

                    void Draw(string name)
                    {
                        var texture = _assets.Get(ui, name, cell);
                        drawList.AddImage(texture.TextureId, pMin, pMax, new UiVector2(0, 0), new UiVector2(1, 1), White);
                    }

                    switch (info.State)
                    {
                        case CellState.Closed:
                            Draw("cell_closed");
                            break;
                        case CellState.Flagged:
                            Draw("cell_closed");
                            Draw("cell_flag");
                            break;
                        case CellState.Question:
                            Draw("cell_closed");
                            Draw("cell_question");
                            break;
                        case CellState.WrongFlag:
                            Draw("cell_wrong_flag");
                            break;
                        case CellState.Opened:
                            if (info.Position == _triggerCell)
                            {
                                Draw("cell_exploded");
                            }
                            else
                            {
                                Draw("cell_empty");
                                if (info.Content == CellContent.Number && info.AdjacentMines is >= 1 and <= 8)
                                    Draw($"digit_{info.AdjacentMines}");
                                else if (info.Content == CellContent.Mine)
                                    Draw("bomb");
                            }
                            break;
                    }

                    if (_engine.State == GameState.Won
                        && info.State is CellState.Closed or CellState.Flagged or CellState.Question)
                    {
                        Draw("cell_flag");
                    }
                }
        }

        // --- Ввод: действия по отпусканию кнопки мыши, долгое нажатие ~0,5 с ---

        private void HandleInput(UiImmediateContext ui)
        {
            var mouse = ui.GetMousePos();
            var cell = ToCellPoint(ui, mouse);
            bool leftDown = ui.IsMouseDown(0);

            _smileyOh = leftDown && cell != null
                && _engine.State is GameState.InProgress or GameState.NotStarted;

            // Долгое нажатие: измеряем через Stopwatch, а не через IO.DeltaTime.
            if (leftDown && _pressCell is CellPoint pressed && !_pressHandled)
            {
                // Если нажатие только что началось, запускаем таймер.
                if (!_pressWatch.IsRunning)
                    _pressWatch.Restart();

                _pressSeconds = _pressWatch.Elapsed.TotalSeconds;

                if (_pressSeconds >= 0.5
                    && cell == pressed
                    && _engine.State is GameState.InProgress or GameState.NotStarted)
                {
                    _pressHandled = true;
                    _engine.CycleMark(pressed);
                }
            }
            else if (!leftDown)
            {
                // ЛКМ отпущена — сбрасываем таймер.
                _pressWatch.Reset();
                _pressSeconds = 0;
            }

            if (ui.IsMouseReleased(0))
            {
                bool wasHandled = _pressHandled;
                _pressHandled = false;
                _pressCell = null;
                _pressWatch.Reset();
                _pressSeconds = 0;

                if (!wasHandled && cell is CellPoint target)
                {
                    bool ctrl = (ui.GetKeyModifiers() & KeyModifiers.Ctrl) != 0;
                    if (ctrl)
                    {
                        _engine.CycleMark(target);
                    }
                    else if (_engine.GetCell(target).State == CellState.Opened)
                    {
                        _engine.Chord(target);
                    }
                    else
                    {
                        _engine.OpenCell(target);
                    }
                }
            }
            else if (ui.IsMouseReleased(1))
            {
                if (cell is CellPoint target)
                    _engine.CycleMark(target);
            }
            else if (ui.IsMouseClicked(0, false) && cell != null)
            {
                _pressCell = cell;
                _pressWatch.Restart(); // Запускаем таймер при новом нажатии.
                _pressSeconds = 0;
                _pressHandled = false;
            }
        }

        // --- Диалоги: модальные попапы пакета ---

        private void DrawDialogs(UiImmediateContext ui)
        {
            if (_dialog == DialogKind.None)
                return;

            bool open = true;
            if (ui.BeginPopupModal(DialogId(_dialog), ref open))
            {
                switch (_dialog)
                {
                    case DialogKind.Controls:
                        DrawControls(ui);
                        break;
                    case DialogKind.About:
                        DrawAbout(ui);
                        break;
                    case DialogKind.Records:
                        DrawRecords(ui);
                        break;
                    case DialogKind.NamePrompt:
                        DrawNamePrompt(ui);
                        break;
                }
                ui.EndPopup();
            }

            if (!open)
            {
                if (_dialog == DialogKind.NamePrompt && _nameOk)
                {
                    _engine.PlayerName = _nameResult;
                    if (_recordStore is JsonRecordStore jsonStore)
                        jsonStore.RenameRecord(_engine.Difficulty, _engine.Elapsed.TotalSeconds, _nameResult);
                    OpenDialog(DialogKind.Records);
                    return;
                }
                _dialog = DialogKind.None;
                _dialogOpened = false;
            }
        }

        private void DrawControls(UiImmediateContext ui)
        {
            ui.Text(ControlsHelpText);
            if (ui.Button("OK", new UiVector2(80, 28)))
                ui.CloseCurrentPopup();
        }

        private void DrawAbout(UiImmediateContext ui)
        {
            var bomb = _assets.Get(ui, "bomb", 64);
            ui.Image(bomb.TextureId, new UiVector2(64, 64), null);
            ui.SameLine(12, UiItemVerticalAlign.Top);

            ui.Text("Сапёр");
            ui.Text("Классическая игра «Сапёр».");
            ui.Text("Автор: miptleha.");
            ui.Separator();
            if (ui.Button("Скачать последнюю версию с GitHub", new UiVector2(260, 24)))
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "https://github.com/miptleha/cs-minesweeper",
                    UseShellExecute = true
                });
            ui.Separator();
            if (ui.Button("OK", new UiVector2(80, 28)))
                ui.CloseCurrentPopup();
        }

        private void DrawRecords(UiImmediateContext ui)
        {
            var tabs = new (string Title, DifficultyLevel Level)[]
            {
                ("Новичок", DifficultyLevel.Beginner),
                ("Любитель", DifficultyLevel.Intermediate),
                ("Профессионал", DifficultyLevel.Expert)
            };

            if (ui.BeginTabBar("records_tabs"))
            {
                foreach (var (title, level) in tabs)
                {
                    if (!ui.BeginTabItem(title))
                        continue;

                    if (ui.BeginTable("records_" + title, 3))
                    {
                        ui.TableSetupColumn("#");
                        ui.TableSetupColumn("Имя");
                        ui.TableSetupColumn("Время");
                        int index = 0;
                        foreach (var record in _recordStore.LoadRecords(level))
                        {
                            ui.TableNextRow();
                            ui.TableSetColumnIndex(0);
                            ui.Text((index + 1).ToString());
                            ui.TableSetColumnIndex(1);
                            ui.Text(string.IsNullOrWhiteSpace(record.PlayerName) ? "Аноним" : record.PlayerName);
                            ui.TableSetColumnIndex(2);
                            ui.Text($"{record.TimeSeconds:F1} сек");
                            index++;
                        }
                        ui.EndTable();
                    }
                    ui.EndTabItem();
                }
                ui.EndTabBar();
            }

            ui.Separator();
            if (ui.Button("OK", new UiVector2(80, 28)))
                ui.CloseCurrentPopup();
        }

        private void DrawNamePrompt(UiImmediateContext ui)
        {
            ui.Text("Введите ваше имя:");
            var value = _nameValue;
            if (ui.InputText("name", ref value, 32))
                _nameValue = value;
            ui.Separator();

            if (ui.Button("OK", new UiVector2(80, 28)))
            {
                _nameResult = string.IsNullOrWhiteSpace(_nameValue) ? "Игрок" : _nameValue.Trim();
                _nameOk = true;
                ui.CloseCurrentPopup();
            }
            ui.SameLine(8, UiItemVerticalAlign.Top);
            if (ui.Button("Отмена", new UiVector2(80, 28)))
                ui.CloseCurrentPopup();
        }
    }
}
