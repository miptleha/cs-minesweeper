using System.Drawing;
using System.Text;
using System.Text.Json;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Engine;
using MinesweeperCore.Events;
using MinesweeperCore.Infrastructure;
using Photino.NET;

namespace MinesweeperPhotino;

/// <summary>
/// Точка входа: Photino-окно (нативный веб-вью) + игровой бэкенд на GameEngine.
/// UI — HTML/JS (единственный способ отрисовки в Photino), игровая логика — в .NET.
/// Обмен: JS шлёт JSON-команды через window.external.sendMessage,
/// .NET отвечает JSON-снимком поля через SendWebMessage.
/// Модальных окон в Photino нет: Records/About — отдельные окна,
/// NamePrompt — HTML-оверлей поверх главного (допустимо по спецификации).
/// </summary>
internal static class Program
{
    private const string RepoUrl = "https://github.com/miptleha/cs-minesweeper";

    private static GameEngine _engine = null!;
    private static IRecordStore _recordStore = null!;
    private static PhotinoWindow? _main;
    private static CellPoint? _triggerCell;

    /// <summary>Победа на фиксированном уровне: ждём ввода имени (JS-оверлей).</summary>
    private static bool _awaitingName;

    [STAThread]
    private static void Main()
    {
        _recordStore = new JsonRecordStore();
        _engine = new GameEngine(new SystemRandomProvider(), _recordStore);
        _engine.CellChanged += (_, _) => PushState();
        _engine.CellsRevealed += (_, _) => PushState();
        _engine.BoardGenerated += (_, _) => PushState();
        _engine.GameStateChanged += OnGameStateChanged;
        _engine.StartNewGame(DifficultyPresets.Beginner);

        var window = new PhotinoWindow()
            .SetTitle("Сапёр")
            .SetUseOsDefaultSize(false)
            .SetResizable(false)
            .Center()
            .SetIconFile("Resources/icon.ico")
            .RegisterWebMessageReceivedHandler(OnWebMessage)
            .Load("wwwroot/index.html");

        _main = window;
        window.WaitForClose();
        _engine.Dispose();
    }

    /// <summary>
    /// Подгоняет размер окна под поле: Board 24×N + меню + TopPanel.
    /// Размер задаётся в физических пикселях окна (клиентская область меньше
    /// на рамку/заголовок; CSS использует всю клиентскую область с полосой прокрутки при нехватке).
    /// </summary>
    private static void ResizeWindow()
    {
        if (_main is null) return;
        int width = _engine.Width * 24 + 16;      // 8px паддинг body по бокам
        int height = _engine.Height * 24 + 34 + 52 + 24; // меню 34 + TopPanel 52 + отступы
        _main.SetSize(width, height);
        _main.Center();
    }

    // ------------------------------------------------------------------
    // Входящие сообщения от JS
    // ------------------------------------------------------------------

    private static void OnWebMessage(object? sender, string message)
    {
        var window = (PhotinoWindow)sender!;
        try
        {
            using var doc = JsonDocument.Parse(message);
            var root = doc.RootElement;
            var action = root.GetProperty("action").GetString();

            switch (action)
            {
                case "hello":
                    // Страница загрузилась — отдаём ассеты (data-URL) до первого снимка.
                    SendAssets(window);
                    break;

                case "ready":
                    ResizeWindow();
                    PushState();
                    break;

                case "tick":
                    // JS-таймер (200 мс) запрашивает обновление таймера LED.
                    PushState();
                    break;

                case "newGame":
                    _engine.StartNewGame(_engine.Settings);
                    break;

                case "setLevel":
                    var settings = root.GetProperty("level").GetString() switch
                    {
                        "intermediate" => DifficultyPresets.Intermediate,
                        "expert" => DifficultyPresets.Expert,
                        _ => DifficultyPresets.Beginner
                    };
                    _engine.StartNewGame(settings);
                    ResizeWindow();
                    break;

                case "openCell":
                    _engine.OpenCell(ReadPoint(root));
                    break;

                case "chord":
                    _engine.Chord(ReadPoint(root));
                    break;

                case "cycleMark":
                    _engine.CycleMark(ReadPoint(root));
                    break;

                case "exit":
                    window.Close();
                    break;

                case "records":
                    ShowRecords();
                    break;

                case "about":
                    ShowAbout();
                    break;

                case "controls":
                    window.ShowMessage("Управление",
                        "ЛКМ — открыть клетку; повторный ЛКМ по открытой цифре — аккорд (открыть соседей).\n" +
                        "ПКМ — метка: флаг → вопрос → пусто.\n" +
                        "Ctrl+ЛКМ или долгое нажатие (~0,5 с) — то же, что ПКМ.",
                        PhotinoDialogButtons.Ok, PhotinoDialogIcon.Info);
                    break;

                case "openRepo":
                    OpenUrl(RepoUrl);
                    break;

                case "closeChild":
                    // Esc/OK в дочерних окнах (Records/About) — закрыть их.
                    window.Close();
                    break;

                case "setName":
                    var name = root.GetProperty("name").GetString();
                    if (_awaitingName)
                    {
                        _awaitingName = false;
                        var finalName = string.IsNullOrWhiteSpace(name) ? "Аноним" : name.Trim();
                        if (_recordStore is JsonRecordStore jsonStore)
                            jsonStore.RenameRecord(_engine.Difficulty, _engine.Elapsed.TotalSeconds, finalName);
                        ShowRecords();
                    }
                    break;
            }
        }
        catch (JsonException)
        {
            // Некорректный JSON от страницы — игнорируем.
        }
        catch (KeyNotFoundException)
        {
            // В сообщении нет обязательного поля — игнорируем.
        }
    }

    private static CellPoint ReadPoint(JsonElement root) =>
        new(root.GetProperty("x").GetInt32(), root.GetProperty("y").GetInt32());

    private static void OpenUrl(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch
        {
            // Открыть браузер не удалось — не критично.
        }
    }

    // ------------------------------------------------------------------
    // События ядра
    // ------------------------------------------------------------------

    private static void OnGameStateChanged(object? sender, GameStateChangedEventArgs e)
    {
        _triggerCell = e.NewState == GameState.Lost ? e.TriggerCell?.Position : null;

        // Победа на фиксированном уровне: NamePrompt при попадании в топ-5, затем Records.
        if (e.NewState == GameState.Won && _engine.Difficulty != DifficultyLevel.Custom)
        {
            bool isNewRecord = _engine.Records.Any(r => Math.Abs(r.TimeSeconds - _engine.Elapsed.TotalSeconds) < 0.1);
            _awaitingName = isNewRecord;
        }
        else
        {
            _awaitingName = false;
        }

        PushState();
    }

    // ------------------------------------------------------------------
    // Records / About — отдельные Photino-окна
    // ------------------------------------------------------------------

    private static void ShowRecords()
    {
        var html = BuildRecordsHtml();
        var records = new PhotinoWindow()
            .SetTitle("Лучшие результаты")
            .SetUseOsDefaultSize(false)
            .SetResizable(false)
            .SetSize(420, 360)
            .LoadRawString(html);
        records.Center();
    }

    private static void ShowAbout()
    {
        var bomb = Convert.ToBase64String(Assets.GetPng("bomb"));
        var html = BuildAboutHtml(bomb);
        var about = new PhotinoWindow()
            .SetTitle("О программе")
            .SetUseOsDefaultSize(false)
            .SetResizable(false)
            .SetSize(400, 250)
            .LoadRawString(html);
        about.Center();
    }

    private static string BuildRecordsHtml()
    {
        var sb = new StringBuilder();
        sb.Append("""
            <!DOCTYPE html><html lang="ru"><head><meta charset="UTF-8">
            <title>Лучшие результаты</title>
            <style>
              body { font-family: 'Segoe UI', sans-serif; background: #F0F0F0; margin: 10px; }
              h3 { margin: 10px 0 4px; font-size: 15px; }
              table { border-collapse: collapse; width: 100%; background: white; }
              th, td { border: 1px solid #A0A0A0; padding: 3px 8px; font-size: 13px; text-align: left; }
              th { background: #E4E4E4; }
            </style></head><body>
            """);
        sb.Append(BuildTab("Новичок", DifficultyLevel.Beginner));
        sb.Append(BuildTab("Любитель", DifficultyLevel.Intermediate));
        sb.Append(BuildTab("Профессионал", DifficultyLevel.Expert));
        sb.Append("""
            <script>
              document.addEventListener('keydown', e => { if (e.key === 'Escape') window.external.sendMessage('{"action":"closeChild"}'); });
            </script>
            </body></html>
            """);
        return sb.ToString();
    }

    private static string BuildTab(string title, DifficultyLevel level)
    {
        var sb = new StringBuilder();
        sb.Append($"<h3>{title}</h3><table><tr><th>#</th><th>Имя</th><th>Время</th></tr>");
        var records = _recordStore.LoadRecords(level).ToList();
        for (int i = 0; i < records.Count; i++)
        {
            string name = string.IsNullOrWhiteSpace(records[i].PlayerName) ? "Аноним" : records[i].PlayerName;
            sb.Append($"<tr><td>{i + 1}</td><td>{Escape(name)}</td><td>{records[i].TimeSeconds:F1} сек</td></tr>");
        }
        sb.Append("</table>");
        return sb.ToString();
    }

    private static string BuildAboutHtml(string bombBase64)
    {
        var sb = new StringBuilder(2048);
        sb.Append("<!DOCTYPE html><html lang=\"ru\"><head><meta charset=\"UTF-8\">");
        sb.Append("<title>О программе</title>");
        sb.Append("""
            <style>
              body { font-family: 'Segoe UI', sans-serif; background: #F0F0F0; margin: 20px; }
              .row { display: flex; align-items: flex-start; gap: 15px; }
              h1 { font-size: 20px; margin: 0 0 6px; }
              p { margin: 2px 0; font-size: 14px; }
              a { color: #0066CC; font-size: 14px; }
              .bottom { display: flex; justify-content: space-between; align-items: center; }
              button { width: 80px; height: 30px; }
            </style></head><body>
            """);
        sb.Append("<div class=\"row\">");
        sb.Append($"<img src=\"data:image/png;base64,{bombBase64}\" width=\"64\" height=\"64\" alt=\"Мина\">");
        sb.Append("<div><h1>Сапёр</h1><p>Классическая игра «Сапёр».</p><p>Автор: miptleha.</p></div>");
        sb.Append("</div>");
        sb.Append("<div class=\"bottom\">");
        sb.Append("<a href=\"#\" onclick=\"window.external.sendMessage('{&quot;action&quot;:&quot;openRepo&quot;}'); return false;\">Скачать последнюю версию с GitHub</a>");
        sb.Append("<button onclick=\"window.external.sendMessage('{&quot;action&quot;:&quot;closeChild&quot;}')\">OK</button>");
        sb.Append("</div>");
        sb.Append("""
            <script>
              document.addEventListener('keydown', e => { if (e.key === 'Escape') window.external.sendMessage('{"action":"closeChild"}'); });
            </script>
            </body></html>
            """);
        return sb.ToString();
    }

    private static string Escape(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    // ------------------------------------------------------------------
    // Снимок состояния для JS
    // ------------------------------------------------------------------

    /// <summary>Все имена ассетов, нужные фронтенду.</summary>
    private static readonly string[] AssetNames =
    [
        "cell_closed", "cell_empty", "cell_flag", "cell_question", "cell_wrong_flag",
        "cell_exploded", "bomb", "minus",
        "digit_1", "digit_2", "digit_3", "digit_4", "digit_5", "digit_6", "digit_7", "digit_8",
        "timer_0", "timer_1", "timer_2", "timer_3", "timer_4",
        "timer_5", "timer_6", "timer_7", "timer_8", "timer_9",
        "smiley", "smiley_oh", "smiley_win", "smiley_lose"
    ];

    private static void SendAssets(PhotinoWindow window)
    {
        var sb = new StringBuilder(64 * 1024);
        sb.Append("{\"type\":\"assets\",\"assets\":{");
        bool first = true;
        foreach (var name in AssetNames)
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append($"\"{name}\":\"data:image/png;base64,{Convert.ToBase64String(Assets.GetPng(name))}\"");
        }
        sb.Append("}}");
        window.SendWebMessage(sb.ToString());
    }

    private static void PushState()
    {
        if (_main is null) return;

        var sb = new StringBuilder(4096);
        sb.Append("{\"type\":\"state\",")
          .Append($"\"width\":{_engine.Width},\"height\":{_engine.Height},")
          .Append($"\"state\":\"{_engine.State}\",")
          .Append($"\"mines\":{_engine.RemainingMines},")
          .Append($"\"timer\":{Math.Min((int)_engine.Elapsed.TotalSeconds, 999)},")
          .Append($"\"awaitingName\":{(_awaitingName ? "true" : "false")},")
          .Append("\"cells\":[");
        for (int y = 0; y < _engine.Height; y++)
            for (int x = 0; x < _engine.Width; x++)
            {
                var info = _engine.GetCell(new CellPoint(x, y));
                if (y > 0 || x > 0) sb.Append(',');
                sb.Append($"{{\"x\":{x},\"y\":{y},\"s\":\"{AssetFor(info)}\"}}");
            }
        sb.Append("]}");
        _main.SendWebMessage(sb.ToString());
    }

    /// <summary>
    /// Код ассета для клетки — по таблице §18 docs/02-GAME-RULES.md.
    /// </summary>
    private static string AssetFor(CellInfo info)
    {
        // Победа: все закрытые клетки гарантированно мины — рисуем флаг (§17.1)
        if (_engine.State == GameState.Won
            && info.State is CellState.Closed or CellState.Flagged or CellState.Question)
            return "flag_won";

        return info.State switch
        {
            CellState.WrongFlag => "wrong_flag",
            CellState.Opened when info.Position == _triggerCell => "exploded",
            CellState.Opened when info.Content == CellContent.Mine => "mine",
            CellState.Opened when info.Content == CellContent.Number => $"n{info.AdjacentMines}",
            CellState.Opened => "empty",
            CellState.Flagged => "flag",
            CellState.Question => "question",
            _ => "closed"
        };
    }
}
