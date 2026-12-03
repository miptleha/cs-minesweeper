using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using MinesweeperCore.Domain;
using MinesweeperCore.Engine;

namespace MinesweeperAtomUi;

/// <summary>
/// Поле сапёра: клетки 24×24 (×масштаб) вплотную, отрисовка ассетами,
/// ввод маппится в вызовы ядра по отпусканию кнопки мыши.
/// </summary>
internal sealed class BoardControl : Control
{
    private readonly GameEngine _engine;
    private readonly MainWindow _owner;

    // Клетка долгого нажатия: (x, y) или null.
    private CellPoint? _longPressCell;
    private bool _isLeftDown;
    private bool _suppressNextRelease;

    private readonly Avalonia.Threading.DispatcherTimer _longPressTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(500)
    };

    public BoardControl(GameEngine engine, MainWindow owner)
    {
        _engine = engine;
        _owner = owner;
        ClipToBounds = true;
        Focusable = true;

        _longPressTimer.Tick += (_, _) => OnLongPressTick();
        PointerPressed += OnPointerPressed;
        PointerReleased += OnPointerReleased;
        PointerEntered += OnPointerEntered;
        PointerExited += OnPointerExited;
    }

    public void CancelLongPress()
    {
        _longPressTimer.Stop();
        _longPressCell = null;
        _isLeftDown = false;
        _suppressNextRelease = false;
    }

    private double Scaling => _owner.RenderScaling;
    private int CellSize => (int)Math.Round(24 * Scaling);

    /// <summary>Размер поля в пикселях под текущий уровень.</summary>
    public void ResizeToBoard()
    {
        int cell = CellSize;
        Width = _engine.Width * cell;
        Height = _engine.Height * cell;
        InvalidateVisual();
    }

    private CellPoint? ToCellPoint(Point p)
    {
        int cell = CellSize;
        int cx = (int)(p.X / cell);
        int cy = (int)(p.Y / cell);
        if (cx < 0 || cx >= _engine.Width || cy < 0 || cy >= _engine.Height)
            return null;
        return new CellPoint(cx, cy);
    }

    // --- Ввод: все действия по отпусканию кнопки мыши ---

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        var pos = point.Position;

        if (point.Properties.IsLeftButtonPressed)
        {
            _isLeftDown = true;
            _suppressNextRelease = false;
            _longPressCell = ToCellPoint(pos);
            _longPressTimer.Start();

            // Смайлик «о» — при зажатии ЛКМ над полем (кроме Won/Lost).
            if (_engine.State == GameState.InProgress || _engine.State == GameState.NotStarted)
                _owner.SetSmileyOh();
        }

        e.Handled = true;
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        _longPressTimer.Stop();

        var kind = e.GetCurrentPoint(this).Properties.PointerUpdateKind;
        bool isLeft = kind is PointerUpdateKind.LeftButtonReleased or PointerUpdateKind.Other;
        bool isRight = kind == PointerUpdateKind.RightButtonReleased;

        // Если сработало долгое нажатие — метка уже поставлена, действие подавляем.
        if (_suppressNextRelease && isLeft)
        {
            _suppressNextRelease = false;
            _isLeftDown = false;
            _owner.ResetSmiley();
            return;
        }

        _isLeftDown = false;

        var pos = e.GetPosition(this);
        var cell = ToCellPoint(pos);
        if (cell is null)
        {
            _owner.ResetSmiley();
            return;
        }

        if (isLeft)
        {
            _owner.ResetSmiley();

            if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                // Ctrl+ЛКМ = то же, что ПКМ (метка).
                _engine.CycleMark(cell.Value);
            }
            else if (_engine.GetCell(cell.Value).State == CellState.Opened)
            {
                // ЛКМ по открытой цифре — аккорд.
                _engine.Chord(cell.Value);
            }
            else
            {
                _engine.OpenCell(cell.Value);
            }

            _owner.UpdateMineCounter();
        }
        else if (isRight)
        {
            // ПКМ: метка (флаг → вопрос → пусто).
            _engine.CycleMark(cell.Value);
            _owner.UpdateMineCounter();
        }

        e.Handled = true;
    }

    private void OnPointerEntered(object? sender, PointerEventArgs e)
    {
        // Зажатая ЛКМ при входе на поле — смайлик «о».
        if (_isLeftDown && (_engine.State == GameState.InProgress || _engine.State == GameState.NotStarted))
            _owner.SetSmileyOh();
    }

    private void OnPointerExited(object? sender, PointerEventArgs e)
    {
        // Уход курсора за пределы поля — сброс смайлика (и долгого нажатия).
        CancelLongPress();
        if (_engine.State == GameState.InProgress || _engine.State == GameState.NotStarted)
            _owner.ResetSmiley();
    }

    private void OnLongPressTick()
    {
        _longPressTimer.Stop();

        if (!_isLeftDown)
            return;
        if (_longPressCell is not CellPoint cell)
            return;
        if (_engine.State == GameState.Won || _engine.State == GameState.Lost)
            return;

        // Долгое нажатие сработало — подавляем последующий отпуск, чтобы клетка не открылась.
        _suppressNextRelease = true;
        _owner.ResetSmiley();
        _engine.CycleMark(cell);
        _owner.UpdateMineCounter();
    }

    // --- Отрисовка ---

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(Brushes.White, new Rect(0, 0, Bounds.Width, Bounds.Height));

        int cell = CellSize;
        for (int x = 0; x < _engine.Width; x++)
            for (int y = 0; y < _engine.Height; y++)
            {
                var info = _engine.GetCell(new CellPoint(x, y));
                DrawCell(context, new Rect(x * cell, y * cell, cell, cell), info);
            }
    }

    private void DrawCell(DrawingContext context, Rect rect, CellInfo info)
    {
        var images = _owner.Images;
        int s = (int)rect.Width;

        void Draw(string name) => context.DrawImage(images.Get(name, s, s), rect);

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
                if (info.Position == _owner.TriggerCell)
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

        // При победе ядро клетки не меняет: все Closed/Flagged/Question — гарантированно мины,
        // дорисовываем флаг поверх.
        if (_engine.State == GameState.Won
            && info.State is CellState.Closed or CellState.Flagged or CellState.Question)
        {
            Draw("cell_flag");
        }
    }
}
