using Eto.Drawing;
using Eto.Forms;
using MinesweeperCore.Domain;
using MinesweeperCore.Engine;

namespace MinesweeperEto
{
    /// <summary>
    /// Поле сапёра на Eto.Drawable: клетки 24×24 (×масштаб) вплотную.
    /// Ввод маппится в вызовы ядра по отпусканию кнопки мыши;
    /// долгое нажатие (~0,5 с) — метка, как по ПКМ.
    /// </summary>
    internal sealed class BoardControl : Drawable
    {
        private readonly GameEngine _engine;
        private readonly MainForm _owner;

        private CellPoint? _longPressCell;
        private bool _isLeftDown;
        private bool _suppressNextMouseUp;
        private readonly UITimer _longPressTimer;

        /// <summary>Действие ввода (по отпусканию кнопки мыши).</summary>
        public event Action<BoardInput>? Input;

        /// <summary>Смена состояния смайлика «о» (зажатие/отпускание ЛКМ над полем).</summary>
        public event Action<bool>? SmileyOhChanged;

        public BoardControl(GameEngine engine, MainForm owner)
        {
            _engine = engine;
            _owner = owner;
            CanFocus = false;

            _longPressTimer = new UITimer { Interval = 0.5 };
            _longPressTimer.Elapsed += (s, e) => OnLongPressTick();
        }

        private int CellSize => _owner.Assets.CellSize(_owner.Scale);

        private CellPoint? ToCellPoint(PointF position)
        {
            int cell = CellSize;
            int cx = (int)(position.X / cell);
            int cy = (int)(position.Y / cell);
            if (cx < 0 || cx >= _engine.Width || cy < 0 || cy >= _engine.Height)
                return null;
            return new CellPoint(cx, cy);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);

            if (e.Buttons != MouseButtons.Primary)
                return;

            _isLeftDown = true;
            _suppressNextMouseUp = false;
            _longPressCell = ToCellPoint(e.Location);

            // Смайлик «о» — при зажатии ЛКМ над полем (кроме Won/Lost).
            if (_engine.State is GameState.InProgress or GameState.NotStarted)
            {
                SmileyOhChanged?.Invoke(true);
                _longPressTimer.Start();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _longPressTimer.Stop();

            if (e.Buttons == MouseButtons.Primary)
            {
                _isLeftDown = false;
                SmileyOhChanged?.Invoke(false);

                // Долгое нажатие уже поставило метку — подавляем открытие.
                if (_suppressNextMouseUp)
                {
                    _suppressNextMouseUp = false;
                    return;
                }

                var cell = ToCellPoint(e.Location);
                if (cell is null)
                    return;

                // Ctrl+ЛКМ = то же, что ПКМ (метка).
                if (e.Modifiers.HasFlag(Keys.Control))
                {
                    Input?.Invoke(new BoardCtrlLeftClick(cell.Value));
                }
                else
                {
                    Input?.Invoke(new BoardLeftClick(cell.Value));
                }
            }
            else if (e.Buttons == MouseButtons.Alternate)
            {
                // ПКМ: метка (флаг → вопрос → пусто).
                var cell = ToCellPoint(e.Location);
                if (cell is null)
                    return;
                Input?.Invoke(new BoardRightClick(cell.Value));
            }
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            _longPressTimer.Stop();
            _isLeftDown = false;

            // Уход курсора за пределы поля — сброс смайлика.
            if (_engine.State is GameState.InProgress or GameState.NotStarted)
                SmileyOhChanged?.Invoke(false);
        }

        private void OnLongPressTick()
        {
            _longPressTimer.Stop();

            if (!_isLeftDown || _longPressCell is not CellPoint cell)
                return;
            if (_engine.State is GameState.Won or GameState.Lost)
                return;

            // Долгое нажатие сработало — подавляем последующий MouseUp.
            _suppressNextMouseUp = true;
            SmileyOhChanged?.Invoke(false);
            Input?.Invoke(new BoardRightClick(cell));
        }

        // --- Отрисовка ---

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            int cell = CellSize;

            for (int x = 0; x < _engine.Width; x++)
                for (int y = 0; y < _engine.Height; y++)
                {
                    var info = _engine.GetCell(new CellPoint(x, y));
                    DrawCell(g, x * cell, y * cell, cell, info);
                }
        }

        private void DrawCell(Graphics g, int x, int y, int cell, CellInfo info)
        {
            var assets = _owner.Assets;

            void Draw(string name) => g.DrawImage(assets.Get(name, cell, cell), x, y, cell, cell);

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

            // При победе все Closed/Flagged/Question — гарантированно мины: рисуем флаг поверх.
            if (_engine.State == GameState.Won
                && info.State is CellState.Closed or CellState.Flagged or CellState.Question)
            {
                Draw("cell_flag");
            }
        }
    }
}
