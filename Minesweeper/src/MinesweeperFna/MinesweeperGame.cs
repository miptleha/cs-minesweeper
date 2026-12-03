using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Engine;
using MinesweeperCore.Events;
using MinesweeperCore.Infrastructure;

namespace MinesweeperFna;

public enum Screen
{
    Main,
    Records,
    Controls,
    About,
    NamePrompt
}

public enum MenuKind
{
    None,
    Game,
    Help
}

/// <summary>
/// «Сапёр» на FNA.NET. Эталон поведения — MinesweeperMonoGame:
/// то же меню, TopPanel (LED, смайлик), поле 24×24, экраны-диалоги.
/// </summary>
public class MinesweeperGame : Game
{
    private readonly GraphicsDeviceManager _graphics;
    private GameEngine _engine = null!;
    private IRecordStore _recordStore = null!;
    private readonly Dictionary<string, Texture2D> _tex = new();
    private BitmapFont _font = null!;
    private SpriteBatch _spriteBatch = null!;
    private Texture2D _solidColor = null!;

    private Screen _screen = Screen.Main;
    private MenuKind _openMenu = MenuKind.None;
    private int _menuHover = -1;
    private int _recordsTab = 0;

    // Ввод
    private MouseState _prevMouse;
    private KeyboardState _prevKeyboard;
    private bool _suppressNextMouseUp;

    // Долгое нажатие (~0,5 с) — метка, как по ПКМ (тачпад/тачскрин).
    private CellPoint? _longPressCell;
    private int _longPressStartMs;
    private bool _wasInsideBoard;
    private string _smiley = "smiley";
    private CellPoint? _triggerCell;

    // NamePrompt
    private string _nameBuffer = "Игрок";

    // Кэш значений LED
    private int _lastMines;
    private int _lastSeconds;

    // --- DPI (фиксация при запуске: событие смены DPI в FNA отсутствует) ---
    private float _scaleFactor = 1.0f;

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    private int CellSize => (int)(24 * _scaleFactor);
    private int TopPanelHeight => (int)(48 * _scaleFactor);
    private int MenuHeight => (int)(24 * _scaleFactor);
    private int SmileySize => (int)(32 * _scaleFactor);
    private int LedW => (int)(24 * _scaleFactor);
    private int LedH => (int)(32 * _scaleFactor);
    private int PanelTopMargin => (int)(8 * _scaleFactor);
    private float FontScale => 0.75f * _scaleFactor;

    private readonly string[] _gameMenuItems =
    {
        "Новая игра",
        "-",
        "Новичок",
        "Любитель",
        "Профессионал",
        "-",
        "Выход"
    };
    private readonly string[] _helpMenuItems =
    {
        "Лучшие результаты",
        "-",
        "Управление",
        "-",
        "О программе"
    };

    // Прямоугольники для кликов
    private Rectangle _okButtonRect = Rectangle.Empty;
    private Rectangle _githubLinkRect = Rectangle.Empty;
    private Rectangle _prevLevelRect = Rectangle.Empty;
    private Rectangle _nextLevelRect = Rectangle.Empty;

    private int _menuGameX;
    private int _menuGameW;
    private int _menuHelpX;
    private int _menuHelpW;

    public MinesweeperGame()
    {
        UpdateDpiScale();

        _recordStore = new JsonRecordStore();
        _engine = new GameEngine(new SystemRandomProvider(), _recordStore);

        _engine.CellChanged += (s, e) => UpdateMineCounter();
        _engine.CellsRevealed += (s, e) => { };
        _engine.BoardGenerated += (s, e) => UpdateMineCounter();
        _engine.GameStateChanged += OnGameStateChanged;

        _graphics = new GraphicsDeviceManager(this);
        Window.AllowUserResizing = false;
        IsMouseVisible = true;
    }

    private void UpdateDpiScale()
    {
        // DPI-масштаб отключён: при системном DPI > 100% шрифт и текстуры
        // растягивались (огромные буквы меню/диалогов и «шлейф» у цифр).
        // Все размеры фиксированы в пикселях при 100% масштабе.
        _scaleFactor = 1.0f;
    }

    protected override void Initialize()
    {
        // Текстовый ввод в FNA — через TextInputEXT (Window.TextInput в пакете нет).
        TextInputEXT.StartTextInput();
        TextInputEXT.TextInput += OnTextInputChar;
        Window.Title = "Сапёр";
        ApplyWindowSize();
        StartGame(DifficultyPresets.Beginner);
        base.Initialize();
    }

    private void ApplyWindowSize()
    {
        _graphics.PreferredBackBufferWidth = _engine.Width * CellSize;
        _graphics.PreferredBackBufferHeight = _engine.Height * CellSize + TopPanelHeight + MenuHeight;
        _graphics.ApplyChanges();
    }

    private void StartGame(GameSettings settings)
    {
        _triggerCell = null;
        _longPressCell = null;
        _suppressNextMouseUp = false;
        _wasInsideBoard = false;
        _screen = Screen.Main;
        _openMenu = MenuKind.None;
        _menuHover = -1;

        _engine.StartNewGame(settings);
        ApplyWindowSize();
        SetSmiley("smiley");
        UpdateMineCounter();
        UpdateTimer();
    }

    protected override void LoadContent()
    {
        _spriteBatch = new SpriteBatch(GraphicsDevice);

        // Префеимпорт: ассеты уменьшены до целевых размеров офлайн (Lanczos),
        // загружаются 1:1 без ресемплинга на видеокарте. Кэш — сама таблица _tex.
        foreach (var name in new[]
                 {
                     "cell_closed", "cell_empty", "cell_flag", "cell_question", "cell_wrong_flag",
                     "cell_exploded", "bomb"
                 })
        {
            _tex[name] = LoadTex(name + "_24x24");
        }
        for (int i = 1; i <= 8; i++) _tex[$"digit_{i}"] = LoadTex($"digit_{i}_24x24");
        for (int i = 0; i <= 9; i++) _tex[$"timer_{i}"] = LoadTex($"timer_{i}_24x32");
        _tex["minus"] = LoadTex("minus_24x32");
        foreach (var name in new[] { "smiley", "smiley_oh", "smiley_win", "smiley_lose" })
            _tex[name] = LoadTex(name + "_28x28");
        // bomb 64×64 — для экрана About (исходный размер, без ресемплинга)
        _tex["bomb64"] = LoadTex("bomb");

        _font = BitmapFont.Load(GraphicsDevice);

        _menuGameX = (int)(8 * _scaleFactor);
        _menuGameW = (int)_font.MeasureString("Игра").X + (int)(16 * _scaleFactor);
        _menuHelpX = _menuGameX + _menuGameW + (int)(4 * _scaleFactor);
        _menuHelpW = (int)_font.MeasureString("Справка").X + (int)(16 * _scaleFactor);

        _solidColor = new Texture2D(GraphicsDevice, 1, 1);
        _solidColor.SetData(new[] { Color.White });
    }

    private Texture2D LoadTex(string name)
    {
        using var png = new MemoryStream(Assets.GetPng(name));
        return Texture2D.FromStream(GraphicsDevice, png);
    }

    private void OnGameStateChanged(object? sender, GameStateChangedEventArgs e)
    {
        switch (e.NewState)
        {
            case GameState.Won:
                SetSmiley("smiley_win");
                if (_engine.Difficulty != DifficultyLevel.Custom)
                {
                    bool isNewRecord = _engine.Records.Any(r => Math.Abs(r.TimeSeconds - _engine.Elapsed.TotalSeconds) < 0.1);
                    if (isNewRecord)
                    {
                        _nameBuffer = "Игрок";
                        _screen = Screen.NamePrompt;
                    }
                    else
                    {
                        _screen = Screen.Records;
                        _recordsTab = 0;
                    }
                }
                break;
            case GameState.Lost:
                SetSmiley("smiley_lose");
                _triggerCell = e.TriggerCell?.Position;
                break;
        }
        UpdateMineCounter();
        UpdateTimer();
    }

    private void UpdateMineCounter() => _lastMines = _engine.RemainingMines;
    private void UpdateTimer() => _lastSeconds = Math.Min((int)_engine.Elapsed.TotalSeconds, 999);
    private void SetSmiley(string name) => _smiley = name;

    protected override void Update(GameTime gameTime)
    {
        UpdateInput();
        UpdateTimer();

        // Курсор-«рука» в FNA не управляется (Mouse.SetCursor нет) — обычный курсор.

        base.Update(gameTime);
    }

    private void UpdateInput()
    {
        var m = Mouse.GetState();
        var pos = new Point(m.X, m.Y);

        bool leftJustDown = m.LeftButton == ButtonState.Pressed && _prevMouse.LeftButton == ButtonState.Released;
        if (leftJustDown)
        {
            _longPressCell = ToCellPoint(pos);
            _longPressStartMs = Environment.TickCount;
        }

        if (m.LeftButton == ButtonState.Pressed
            && _longPressCell is CellPoint lp
            && Environment.TickCount - _longPressStartMs >= 500
            && _screen == Screen.Main && _openMenu == MenuKind.None
            && (_engine.State == GameState.InProgress || _engine.State == GameState.NotStarted))
        {
            _longPressCell = null;
            _suppressNextMouseUp = true;
            ResetSmileyForCurrentState();
            _engine.CycleMark(lp);
            UpdateMineCounter();
        }
        else if (leftJustDown && BoardRect.Contains(pos)
            && (_engine.State == GameState.InProgress || _engine.State == GameState.NotStarted)
            && _screen == Screen.Main && _openMenu == MenuKind.None)
        {
            var p = ToCellPoint(pos);
            if (p.HasValue && _engine.GetCell(p.Value).State != CellState.Opened)
                SetSmiley("smiley_oh");
        }

        bool insideBoard = BoardRect.Contains(pos);
        if (insideBoard && !_wasInsideBoard)
        {
            if (m.LeftButton == ButtonState.Released && m.RightButton == ButtonState.Released)
                _longPressCell = null;
            if (m.LeftButton == ButtonState.Pressed
                && (_engine.State == GameState.InProgress || _engine.State == GameState.NotStarted)
                && _screen == Screen.Main && _openMenu == MenuKind.None)
                SetSmiley("smiley_oh");
        }
        if (!insideBoard && _wasInsideBoard)
        {
            if ((_engine.State == GameState.InProgress || _engine.State == GameState.NotStarted)
                && _screen == Screen.Main && _openMenu == MenuKind.None)
                SetSmiley("smiley");
        }
        _wasInsideBoard = insideBoard;

        if (m.LeftButton == ButtonState.Released && _prevMouse.LeftButton == ButtonState.Pressed)
            OnLeftUp(pos);

        if (m.RightButton == ButtonState.Released && _prevMouse.RightButton == ButtonState.Pressed)
            OnRightUp(pos);

        if (EscJustPressed())
        {
            if (_openMenu != MenuKind.None)
                _openMenu = MenuKind.None;
            else if (_screen == Screen.NamePrompt)
                _screen = Screen.Records;
            else if (_screen != Screen.Main)
                _screen = Screen.Main;
        }

        UpdateMenuHover(pos);
        UpdateNamePromptKeyboard();

        _prevMouse = m;
        _prevKeyboard = Keyboard.GetState();
    }

    private void UpdateNamePromptKeyboard()
    {
        if (_screen != Screen.NamePrompt) return;

        var kb = Keyboard.GetState();

        if (kb.IsKeyDown(Keys.Enter) && !_prevKeyboard.IsKeyDown(Keys.Enter))
            SubmitName();

        if (kb.IsKeyDown(Keys.Back) && !_prevKeyboard.IsKeyDown(Keys.Back))
        {
            if (_nameBuffer.Length > 0)
                _nameBuffer = _nameBuffer.Substring(0, _nameBuffer.Length - 1);
        }
    }

    private void UpdateMenuHover(Point pos)
    {
        if (_screen != Screen.Main || !IsActive)
        {
            _menuHover = -1;
            return;
        }

        _menuHover = -1;

        if (_openMenu != MenuKind.None)
        {
            string[] items = _openMenu == MenuKind.Game ? _gameMenuItems : _helpMenuItems;
            int x = _openMenu == MenuKind.Game ? _menuGameX : _menuHelpX;
            int y = MenuHeight;
            int width = 0;
            foreach (var item in items) width = Math.Max(width, (int)_font.MeasureString(item).X);
            width += (int)(24 * _scaleFactor);

            if (x + width > GraphicsDevice.Viewport.Width) x = GraphicsDevice.Viewport.Width - width;
            if (x < 0) x = 0;

            for (int i = 0; i < items.Length; i++)
            {
                int itemY = y + (int)(2 * _scaleFactor) + i * (int)(24 * _scaleFactor);
                if (pos.Y >= itemY && pos.Y < itemY + (int)(24 * _scaleFactor) && pos.X >= x && pos.X < x + width)
                {
                    _menuHover = 2 + i;
                    return;
                }
            }

            Rectangle gameRect = new(_menuGameX, 0, _menuGameW, MenuHeight);
            Rectangle helpRect = new(_menuHelpX, 0, _menuHelpW, MenuHeight);

            if (gameRect.Contains(pos)) _menuHover = 0;
            else if (helpRect.Contains(pos)) _menuHover = 1;
        }
        else
        {
            Rectangle gameRect = new(_menuGameX, 0, _menuGameW, MenuHeight);
            Rectangle helpRect = new(_menuHelpX, 0, _menuHelpW, MenuHeight);

            if (gameRect.Contains(pos)) _menuHover = 0;
            else if (helpRect.Contains(pos)) _menuHover = 1;
        }
    }

    private void OnLeftUp(Point pos)
    {
        if (_screen != Screen.Main)
        {
            HandleScreenClick(pos);
            return;
        }

        if (_openMenu != MenuKind.None)
        {
            HandleDropdownClick(pos);
            return;
        }

        Rectangle gameRect = new(_menuGameX, 0, _menuGameW, MenuHeight);
        Rectangle helpRect = new(_menuHelpX, 0, _menuHelpW, MenuHeight);

        if (gameRect.Contains(pos))
        {
            _openMenu = MenuKind.Game;
            return;
        }
        if (helpRect.Contains(pos))
        {
            _openMenu = MenuKind.Help;
            return;
        }

        if (_suppressNextMouseUp && _longPressCell is null)
        {
            _suppressNextMouseUp = false;
            ResetSmileyForCurrentState();
            return;
        }

        if (SmileyRect.Contains(pos))
        {
            StartGame(_engine.Settings);
            return;
        }

        ResetSmileyForCurrentState();
        _longPressCell = null;

        var point = ToCellPoint(pos);
        if (!point.HasValue) return;

        if (IsControlDown())
        {
            // Ctrl+ЛКМ — то же, что ПКМ (метка).
            _engine.CycleMark(point.Value);
        }
        else if (_engine.GetCell(point.Value).State == CellState.Opened)
        {
            // ЛКМ по открытой цифре — аккорд.
            _engine.Chord(point.Value);
        }
        else
        {
            _engine.OpenCell(point.Value);
        }
        UpdateMineCounter();
    }

    private void HandleDropdownClick(Point pos)
    {
        string[] items = _openMenu == MenuKind.Game ? _gameMenuItems : _helpMenuItems;
        int x = _openMenu == MenuKind.Game ? _menuGameX : _menuHelpX;
        int y = MenuHeight;
        int width = 0;
        foreach (var item in items) width = Math.Max(width, (int)_font.MeasureString(item).X);
        width += (int)(24 * _scaleFactor);

        if (x + width > GraphicsDevice.Viewport.Width) x = GraphicsDevice.Viewport.Width - width;
        if (x < 0) x = 0;

        for (int i = 0; i < items.Length; i++)
        {
            int itemY = y + (int)(2 * _scaleFactor) + i * (int)(24 * _scaleFactor);
            if (pos.Y >= itemY && pos.Y < itemY + (int)(24 * _scaleFactor) && pos.X >= x && pos.X < x + width)
            {
                if (items[i] != "-") ExecuteMenuItem(i, _openMenu);
                _openMenu = MenuKind.None;
                _menuHover = -1;
                return;
            }
        }
        _openMenu = MenuKind.None;
        _menuHover = -1;
    }

    private void ExecuteMenuItem(int index, MenuKind menuKind)
    {
        switch (menuKind)
        {
            case MenuKind.Game:
                switch (index)
                {
                    case 0: StartGame(_engine.Settings); break;
                    case 2: StartGame(DifficultyPresets.Beginner); break;
                    case 3: StartGame(DifficultyPresets.Intermediate); break;
                    case 4: StartGame(DifficultyPresets.Expert); break;
                    case 6: Exit(); break;
                }
                break;

            case MenuKind.Help:
                switch (index)
                {
                    case 0: _screen = Screen.Records; _recordsTab = 0; break;
                    case 2: _screen = Screen.Controls; break;
                    case 4: _screen = Screen.About; break;
                }
                break;
        }
    }

    private void HandleScreenClick(Point pos)
    {
        if (_screen == Screen.Records)
        {
            if (_prevLevelRect.Contains(pos)) { _recordsTab = (_recordsTab + 2) % 3; return; }
            if (_nextLevelRect.Contains(pos)) { _recordsTab = (_recordsTab + 1) % 3; return; }
        }
        else if (_screen == Screen.About)
        {
            if (_githubLinkRect.Contains(pos))
            {
                try
                {
                    Process.Start(new ProcessStartInfo { FileName = "https://github.com/miptleha/cs-minesweeper", UseShellExecute = true });
                }
                catch { }
                return;
            }
        }

        if (_okButtonRect.Contains(pos))
        {
            if (_screen == Screen.NamePrompt) SubmitName();
            else _screen = Screen.Main;
        }
    }

    private void SubmitName()
    {
        string finalName = string.IsNullOrWhiteSpace(_nameBuffer) ? "Аноним" : _nameBuffer;

        _engine.PlayerName = finalName;
        if (_recordStore is JsonRecordStore json)
            json.RenameRecord(_engine.Difficulty, _engine.Elapsed.TotalSeconds, finalName);

        _screen = Screen.Records;
        _recordsTab = 0;
    }

    private void OnTextInputChar(char c)
    {
        if (_screen != Screen.NamePrompt) return;

        if (!char.IsControl(c) && _nameBuffer.Length < 30)
        {
            _nameBuffer += c;
        }
    }

    private void OnRightUp(Point pos)
    {
        if (_openMenu != MenuKind.None || _screen != Screen.Main) return;

        if (_suppressNextMouseUp)
        {
            _suppressNextMouseUp = false;
            return;
        }

        var point = ToCellPoint(pos);
        if (!point.HasValue) return;

        // ПКМ — метка (флаг → вопрос → пусто). По открытой клетке ядро игнорирует.
        _engine.CycleMark(point.Value);
        UpdateMineCounter();
    }

    private CellPoint? ToCellPoint(Point pos)
    {
        int x = pos.X / CellSize;
        int y = (pos.Y - MenuHeight - TopPanelHeight) / CellSize;
        if (x < 0 || y < 0) return null;
        if (x >= _engine.Width || y >= _engine.Height) return null;
        return new CellPoint(x, y);
    }

    private bool IsControlDown()
    {
        var kb = Keyboard.GetState();
        return kb.IsKeyDown(Keys.LeftControl) || kb.IsKeyDown(Keys.RightControl);
    }

    private bool EscJustPressed()
    {
        var kb = Keyboard.GetState();
        return kb.IsKeyDown(Keys.Escape) && !_prevKeyboard.IsKeyDown(Keys.Escape);
    }

    private Rectangle BoardRect => new(0, MenuHeight + TopPanelHeight, _engine.Width * CellSize, _engine.Height * CellSize);
    private Rectangle SmileyRect => new((GraphicsDevice.Viewport.Width - SmileySize) / 2, MenuHeight + PanelTopMargin, SmileySize, SmileySize);

    private void ResetSmileyForCurrentState()
    {
        SetSmiley(_engine.State switch
        {
            GameState.Won => "smiley_win",
            GameState.Lost => "smiley_lose",
            _ => "smiley",
        });
    }

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(new Color(240, 240, 240));

        _spriteBatch.Begin();

        DrawMenuBar();
        DrawTopPanel();
        DrawBoard();
        if (_openMenu != MenuKind.None && _screen == Screen.Main) DrawDropdown();
        DrawActiveScreen(gameTime);

        _spriteBatch.End();

        base.Draw(gameTime);
    }

    private void DrawRect(Color color, Rectangle rect)
    {
        if (rect.Width <= 0 || rect.Height <= 0) return;
        _spriteBatch.Draw(_solidColor, rect, color);
    }

    private void DrawMenuBar()
    {
        DrawRect(new Color(240, 240, 240), new Rectangle(0, 0, GraphicsDevice.Viewport.Width, MenuHeight));
        DrawMenuHeader("Игра", 0, _menuGameX, _menuGameW);
        DrawMenuHeader("Справка", 1, _menuHelpX, _menuHelpW);
    }

    private void DrawMenuHeader(string text, int menuIndex, int x, int w)
    {
        int y = (int)(4 * _scaleFactor);
        bool isOpen = (menuIndex == 0 && _openMenu == MenuKind.Game) || (menuIndex == 1 && _openMenu == MenuKind.Help);
        bool isHover = _menuHover == menuIndex;

        if (isOpen || isHover)
            DrawRect(new Color(0, 120, 215), new Rectangle(x, y, w, MenuHeight - (int)(4 * _scaleFactor)));

        Color textColor = (isOpen || isHover) ? Color.White : Color.Black;
        _font.Draw(_spriteBatch, text, new Vector2(x + (int)(8 * _scaleFactor), y + (int)(1 * _scaleFactor)), textColor, FontScale);
    }

    private void DrawDropdown()
    {
        string[] items = _openMenu == MenuKind.Game ? _gameMenuItems : _helpMenuItems;
        int x = _openMenu == MenuKind.Game ? _menuGameX : _menuHelpX;
        int y = MenuHeight;

        int width = 0;
        foreach (var item in items) width = Math.Max(width, (int)_font.MeasureString(item).X);
        width += (int)(24 * _scaleFactor);
        int height = items.Length * (int)(24 * _scaleFactor) + (int)(4 * _scaleFactor);

        if (x + width > GraphicsDevice.Viewport.Width) x = GraphicsDevice.Viewport.Width - width;
        if (x < 0) x = 0;

        DrawRect(new Color(0, 0, 0, 50), new Rectangle(x + 2, y + 2, width, height));
        DrawRect(Color.White, new Rectangle(x, y, width, height));
        DrawRect(new Color(160, 160, 160), new Rectangle(x, y, width, 1));
        DrawRect(new Color(160, 160, 160), new Rectangle(x, y, 1, height));
        DrawRect(new Color(160, 160, 160), new Rectangle(x, y + height - 1, width, 1));
        DrawRect(new Color(160, 160, 160), new Rectangle(x + width - 1, y, 1, height));

        for (int i = 0; i < items.Length; i++)
        {
            int itemY = y + (int)(2 * _scaleFactor) + i * (int)(24 * _scaleFactor);
            if (items[i] == "-")
            {
                DrawRect(new Color(200, 200, 200), new Rectangle(x + (int)(4 * _scaleFactor), itemY + (int)(11 * _scaleFactor), width - (int)(8 * _scaleFactor), 1));
            }
            else
            {
                bool isHover = _menuHover == 2 + i;
                if (isHover)
                    DrawRect(new Color(0, 120, 215), new Rectangle(x + 1, itemY, width - 2, (int)(24 * _scaleFactor)));

                Color textColor = isHover ? Color.White : Color.Black;
                _font.Draw(_spriteBatch, items[i], new Vector2(x + (int)(12 * _scaleFactor), itemY + (int)(3 * _scaleFactor)), textColor, FontScale);
            }
        }
    }

    private void DrawTopPanel()
    {
        int mineCounterX = (int)(10 * _scaleFactor);
        int mineCounterY = MenuHeight + PanelTopMargin;
        int timerX = GraphicsDevice.Viewport.Width - (int)(10 * _scaleFactor) - 3 * LedW;
        int timerY = MenuHeight + PanelTopMargin;

        DrawRect(Color.Black, new Rectangle(mineCounterX - (int)(2 * _scaleFactor), mineCounterY - (int)(2 * _scaleFactor), 3 * LedW + (int)(4 * _scaleFactor), LedH + (int)(4 * _scaleFactor)));
        DrawRect(Color.Black, new Rectangle(timerX - (int)(2 * _scaleFactor), timerY - (int)(2 * _scaleFactor), 3 * LedW + (int)(4 * _scaleFactor), LedH + (int)(4 * _scaleFactor)));

        int smileX = (GraphicsDevice.Viewport.Width - SmileySize) / 2;
        int smileY = MenuHeight + PanelTopMargin;
        var msHover = Mouse.GetState();
        bool isHover = SmileyRect.Contains(new Point(msHover.X, msHover.Y)) && _screen == Screen.Main && _openMenu == MenuKind.None;
        Color smileBg = isHover ? new Color(229, 241, 251) : new Color(240, 240, 240);
        Color smileBorder = isHover ? new Color(0, 120, 215) : new Color(160, 160, 160);

        DrawRect(smileBorder, new Rectangle(smileX - (int)(1 * _scaleFactor), smileY - (int)(1 * _scaleFactor), SmileySize + (int)(2 * _scaleFactor), SmileySize + (int)(2 * _scaleFactor)));
        DrawRect(smileBg, new Rectangle(smileX, smileY, SmileySize, SmileySize));

        DrawLed(_lastMines, mineCounterX, mineCounterY, true);

        int smileDrawX = smileX + (SmileySize - (int)(28 * _scaleFactor)) / 2;
        int smileDrawY = smileY + (SmileySize - (int)(28 * _scaleFactor)) / 2;
        if (_tex.TryGetValue(_smiley, out Texture2D? smileTex))
            _spriteBatch.Draw(smileTex, new Rectangle(smileDrawX, smileDrawY, (int)(28 * _scaleFactor), (int)(28 * _scaleFactor)), Color.White);

        DrawLed(_lastSeconds, timerX, timerY, false);
    }

    private void DrawBoard()
    {
        for (int x = 0; x < _engine.Width; x++)
            for (int y = 0; y < _engine.Height; y++)
                DrawCell(_engine.GetCell(new CellPoint(x, y)));

        if (_engine.State == GameState.Won)
        {
            for (int x = 0; x < _engine.Width; x++)
                for (int y = 0; y < _engine.Height; y++)
                {
                    var cell = _engine.GetCell(new CellPoint(x, y));
                    if (cell.State == CellState.Closed || cell.State == CellState.Flagged || cell.State == CellState.Question)
                    {
                        var rect = new Rectangle(x * CellSize, MenuHeight + TopPanelHeight + y * CellSize, CellSize, CellSize);
                        _spriteBatch.Draw(_tex["cell_flag"], rect, Color.White);
                    }
                }
        }
    }

    private void DrawCell(CellInfo info)
    {
        var rect = new Rectangle(info.Position.X * CellSize, MenuHeight + TopPanelHeight + info.Position.Y * CellSize, CellSize, CellSize);

        switch (info.State)
        {
            case CellState.Closed: _spriteBatch.Draw(_tex["cell_closed"], rect, Color.White); break;
            case CellState.Flagged:
                _spriteBatch.Draw(_tex["cell_closed"], rect, Color.White);
                _spriteBatch.Draw(_tex["cell_flag"], rect, Color.White); break;
            case CellState.Question:
                _spriteBatch.Draw(_tex["cell_closed"], rect, Color.White);
                _spriteBatch.Draw(_tex["cell_question"], rect, Color.White); break;
            case CellState.WrongFlag: _spriteBatch.Draw(_tex["cell_wrong_flag"], rect, Color.White); break;
            case CellState.Opened:
                if (info.Position == _triggerCell) _spriteBatch.Draw(_tex["cell_exploded"], rect, Color.White);
                else
                {
                    _spriteBatch.Draw(_tex["cell_empty"], rect, Color.White);
                    if (info.Content == CellContent.Number && info.AdjacentMines >= 1 && info.AdjacentMines <= 8)
                        _spriteBatch.Draw(_tex[$"digit_{info.AdjacentMines}"], rect, Color.White);
                    else if (info.Content == CellContent.Mine)
                        _spriteBatch.Draw(_tex["bomb"], rect, Color.White);
                }
                break;
        }
    }

    private void DrawLed(int value, int x, int y, bool isMineCounter)
    {
        if (isMineCounter && value < 0)
        {
            _spriteBatch.Draw(_tex["minus"], new Rectangle(x, y, LedW, LedH), Color.White);
            var s = Math.Abs(value).ToString().PadLeft(2, '0');
            s = s.Substring(0, Math.Min(2, s.Length));
            for (int i = 0; i < 2; i++) _spriteBatch.Draw(_tex[$"timer_{s[i]}"], new Rectangle(x + LedW + i * LedW, y, LedW, LedH), Color.White);
            return;
        }

        var str = value.ToString().PadLeft(3, '0');
        if (str.Length > 3) str = str.Substring(str.Length - 3);
        for (int i = 0; i < 3; i++) _spriteBatch.Draw(_tex[$"timer_{str[i]}"], new Rectangle(x + i * LedW, y, LedW, LedH), Color.White);
    }

    private void DrawActiveScreen(GameTime gameTime)
    {
        if (_screen == Screen.Main) return;

        _spriteBatch.Draw(_solidColor, new Rectangle(0, 0, GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height), new Color(0, 0, 0, 100));

        switch (_screen)
        {
            case Screen.Records: DrawRecordsScreen(); break;
            case Screen.Controls: DrawControlsScreen(); break;
            case Screen.About: DrawAboutScreen(); break;
            case Screen.NamePrompt: DrawNamePromptScreen(gameTime); break;
        }
    }

    private void DrawWindow(Rectangle rect)
    {
        int shadowOffset = (int)(5 * _scaleFactor);
        DrawRect(new Color(0, 0, 0, 50), new Rectangle(rect.X + shadowOffset, rect.Y + shadowOffset, rect.Width, rect.Height));
        DrawRect(Color.White, rect);
        DrawRect(new Color(160, 160, 160), new Rectangle(rect.X, rect.Y, rect.Width, 1));
        DrawRect(new Color(160, 160, 160), new Rectangle(rect.X, rect.Y, 1, rect.Height));
        DrawRect(new Color(160, 160, 160), new Rectangle(rect.X, rect.Y + rect.Height - 1, rect.Width, 1));
        DrawRect(new Color(160, 160, 160), new Rectangle(rect.X + rect.Width - 1, rect.Y, 1, rect.Height));
    }

    private void DrawRecordsScreen()
    {
        int centerX = GraphicsDevice.Viewport.Width / 2;
        int w = Math.Min((int)(320 * _scaleFactor), GraphicsDevice.Viewport.Width - (int)(20 * _scaleFactor));
        int h = Math.Min((int)(240 * _scaleFactor), GraphicsDevice.Viewport.Height - (int)(20 * _scaleFactor));
        Rectangle window = new(centerX - w / 2, (int)(40 * _scaleFactor), w, h);
        DrawWindow(window);

        _font.Draw(_spriteBatch, "Лучшие результаты", new Vector2(window.X + (int)(20 * _scaleFactor), window.Y + (int)(15 * _scaleFactor)), Color.Black, FontScale);

        string[] levelNames = { "Новичок", "Любитель", "Профессионал" };
        string levelText = levelNames[_recordsTab];
        Vector2 levelSize = _font.MeasureString(levelText);

        int selectorY = window.Y + (int)(40 * _scaleFactor);
        _prevLevelRect = new Rectangle(centerX - (int)levelSize.X / 2 - (int)(30 * _scaleFactor), selectorY, (int)(24 * _scaleFactor), (int)(24 * _scaleFactor));
        _nextLevelRect = new Rectangle(centerX + (int)levelSize.X / 2 + (int)(6 * _scaleFactor), selectorY, (int)(24 * _scaleFactor), (int)(24 * _scaleFactor));

        DrawRect(new Color(220, 220, 220), _prevLevelRect);
        _font.Draw(_spriteBatch, "<", new Vector2(_prevLevelRect.X + (int)(7 * _scaleFactor), _prevLevelRect.Y + (int)(2 * _scaleFactor)), Color.Black, FontScale);

        _font.Draw(_spriteBatch, levelText, new Vector2(centerX - (int)levelSize.X / 2, selectorY + (int)(3 * _scaleFactor)), Color.DarkBlue, FontScale);

        DrawRect(new Color(220, 220, 220), _nextLevelRect);
        _font.Draw(_spriteBatch, ">", new Vector2(_nextLevelRect.X + (int)(7 * _scaleFactor), _nextLevelRect.Y + (int)(2 * _scaleFactor)), Color.Black, FontScale);

        DifficultyLevel activeLevel = (DifficultyLevel)_recordsTab;
        var records = _recordStore.LoadRecords(activeLevel).ToList();
        float maxTextWidth = window.Width - (int)(60 * _scaleFactor);

        for (int i = 0; i < 5; i++)
        {
            string prefix = (i + 1) + ". ";
            string timeSuffix = "";
            string name = "---";

            if (i < records.Count)
            {
                timeSuffix = " (" + records[i].TimeSeconds.ToString("F1") + " с)";
                name = string.IsNullOrWhiteSpace(records[i].PlayerName) ? "Аноним" : records[i].PlayerName;
            }

            string finalName = name;

            if (i < records.Count)
            {
                while (_font.MeasureString(prefix + finalName + "..." + timeSuffix).X > maxTextWidth && finalName.Length > 0)
                {
                    finalName = finalName.Substring(0, finalName.Length - 1);
                }
                if (finalName != name) finalName += "...";
            }

            string fullText = prefix + finalName + timeSuffix;

            _font.Draw(_spriteBatch, fullText, new Vector2(window.X + (int)(40 * _scaleFactor), window.Y + (int)(80 * _scaleFactor) + i * (int)(24 * _scaleFactor)), Color.Black, FontScale);
        }

        DrawDialogButton(window.X + window.Width / 2 - (int)(40 * _scaleFactor), window.Y + window.Height - (int)(40 * _scaleFactor), "OK");
    }

    private void DrawAboutScreen()
    {
        int centerX = GraphicsDevice.Viewport.Width / 2;
        int w = Math.Min((int)(360 * _scaleFactor), GraphicsDevice.Viewport.Width - (int)(20 * _scaleFactor));
        int h = Math.Min((int)(230 * _scaleFactor), GraphicsDevice.Viewport.Height - (int)(20 * _scaleFactor));
        Rectangle window = new(centerX - w / 2, (int)(50 * _scaleFactor), w, h);
        DrawWindow(window);

        // Бомба в исходном размере 64×64, без ресемплинга (docs/04, About).
        int iconSize = (int)(64 * _scaleFactor);
        _spriteBatch.Draw(_tex["bomb64"], new Rectangle(window.X + (int)(20 * _scaleFactor), window.Y + (int)(20 * _scaleFactor), iconSize, iconSize), Color.White);

        _font.Draw(_spriteBatch, "Сапёр", new Vector2(window.X + (int)(100 * _scaleFactor), window.Y + (int)(20 * _scaleFactor)), Color.Black, FontScale * 1.3f);
        _font.Draw(_spriteBatch, "Классическая игра «Сапёр».", new Vector2(window.X + (int)(100 * _scaleFactor), window.Y + (int)(52 * _scaleFactor)), Color.Black, FontScale);
        _font.Draw(_spriteBatch, "Автор: miptleha.", new Vector2(window.X + (int)(100 * _scaleFactor), window.Y + (int)(76 * _scaleFactor)), Color.Black, FontScale);

        string linkText = "Скачать последнюю версию с GitHub";
        Vector2 linkSize = _font.MeasureString(linkText);
        _githubLinkRect = new Rectangle(window.X + (int)(20 * _scaleFactor), window.Y + (int)(130 * _scaleFactor), (int)linkSize.X, (int)linkSize.Y);
        _font.Draw(_spriteBatch, linkText, new Vector2(_githubLinkRect.X, _githubLinkRect.Y), Color.Blue, FontScale);
        DrawRect(Color.Blue, new Rectangle(_githubLinkRect.X, _githubLinkRect.Bottom - 1, _githubLinkRect.Width, 1));

        DrawDialogButton(window.X + window.Width / 2 - (int)(40 * _scaleFactor), window.Y + window.Height - (int)(40 * _scaleFactor), "OK");
    }

    private void DrawControlsScreen()
    {
        int centerX = GraphicsDevice.Viewport.Width / 2;
        int w = Math.Min((int)(480 * _scaleFactor), GraphicsDevice.Viewport.Width - (int)(20 * _scaleFactor));
        int h = Math.Min((int)(180 * _scaleFactor), GraphicsDevice.Viewport.Height - (int)(20 * _scaleFactor));
        Rectangle window = new(centerX - w / 2, (int)(50 * _scaleFactor), w, h);
        DrawWindow(window);

        string[] lines =
        {
            "ЛКМ - открыть клетку; повторный ЛКМ",
            "по открытой цифре - аккорд (открыть соседей).",
            "ПКМ - метка: флаг -> вопрос -> пусто.",
            "Ctrl+ЛКМ или долгое нажатие (~0,5 с) -",
            "то же, что ПКМ.",
        };
        for (int i = 0; i < lines.Length; i++)
        {
            _font.Draw(_spriteBatch, lines[i], new Vector2(window.X + (int)(20 * _scaleFactor), window.Y + (int)(20 * _scaleFactor) + i * (int)(20 * _scaleFactor)), Color.Black, FontScale);
        }

        DrawDialogButton(window.X + window.Width / 2 - (int)(40 * _scaleFactor), window.Y + window.Height - (int)(40 * _scaleFactor), "OK");
    }

    private void DrawNamePromptScreen(GameTime gameTime)
    {
        int centerX = GraphicsDevice.Viewport.Width / 2;
        int centerY = GraphicsDevice.Viewport.Height / 2;
        int w = Math.Min((int)(300 * _scaleFactor), GraphicsDevice.Viewport.Width - (int)(20 * _scaleFactor));
        int h = Math.Min((int)(140 * _scaleFactor), GraphicsDevice.Viewport.Height - (int)(20 * _scaleFactor));
        Rectangle window = new(centerX - w / 2, centerY - h / 2, w, h);
        DrawWindow(window);

        _font.Draw(_spriteBatch, "Введите ваше имя:", new Vector2(window.X + (int)(20 * _scaleFactor), window.Y + (int)(20 * _scaleFactor)), Color.Black, FontScale);

        int tbX = window.X + (int)(20 * _scaleFactor);
        int tbY = window.Y + (int)(50 * _scaleFactor);
        int tbW = window.Width - (int)(40 * _scaleFactor);
        int tbH = (int)(24 * _scaleFactor);

        DrawRect(Color.White, new Rectangle(tbX, tbY, tbW, tbH));
        DrawRect(new Color(160, 160, 160), new Rectangle(tbX, tbY, tbW, 1));
        DrawRect(new Color(160, 160, 160), new Rectangle(tbX, tbY, 1, tbH));
        DrawRect(new Color(160, 160, 160), new Rectangle(tbX, tbY + tbH - 1, tbW, 1));
        DrawRect(new Color(160, 160, 160), new Rectangle(tbX + tbW - 1, tbY, 1, tbH));

        Vector2 textSize = _font.MeasureString(_nameBuffer);
        int textX = tbX + (int)(4 * _scaleFactor);
        int textY = tbY + (int)(3 * _scaleFactor);

        _font.Draw(_spriteBatch, _nameBuffer, new Vector2(textX, textY), Color.Black, FontScale);

        if ((int)(gameTime.TotalGameTime.TotalMilliseconds / 500) % 2 == 0)
        {
            DrawRect(Color.Black, new Rectangle(textX + (int)textSize.X + 1, textY + (int)(2 * _scaleFactor), (int)(1 * _scaleFactor), (int)(14 * _scaleFactor)));
        }

        DrawDialogButton(window.X + window.Width / 2 - (int)(40 * _scaleFactor), window.Y + window.Height - (int)(40 * _scaleFactor), "OK");
    }

    private void DrawDialogButton(int x, int y, string text)
    {
        int textWidth = (int)_font.MeasureString(text).X;
        int w = textWidth + (int)(32 * _scaleFactor);
        int h = (int)(28 * _scaleFactor);
        Rectangle rect = new(x, y, w, h);
        _okButtonRect = rect;

        var ms = Mouse.GetState();
        bool isHover = ms.X >= x && ms.X < x + w && ms.Y >= y && ms.Y < y + h;

        Color bgColor = isHover ? new Color(0, 120, 215) : new Color(225, 225, 225);
        Color borderColor = isHover ? new Color(0, 84, 153) : new Color(173, 173, 173);
        Color textColor = isHover ? Color.White : Color.Black;

        DrawRect(borderColor, rect);
        DrawRect(bgColor, new Rectangle(x + 1, y + 1, w - 2, h - 2));
        _font.Draw(_spriteBatch, text, new Vector2(x + (w - textWidth) / 2, y + (int)(6 * _scaleFactor)), textColor, FontScale);
    }
}
