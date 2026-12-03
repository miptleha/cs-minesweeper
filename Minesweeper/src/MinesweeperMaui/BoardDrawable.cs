using MinesweeperCore.Domain;
using MinesweeperCore.Engine;
using Microsoft.Maui.Graphics;

namespace MinesweeperMaui;

/// <summary>
/// Отрисовка поля в GraphicsView: клетки 24×24 (×масштаб) вплотную,
/// поверх состояний Won/Lost — дорисовка по спецификации 04-UI.
/// </summary>
internal sealed class BoardDrawable : IDrawable
{
    private readonly GameEngine _engine;
    private readonly MauiAssets _assets;
    private readonly Func<CellPoint?> _triggerCell;

    public BoardDrawable(GameEngine engine, MauiAssets assets, Func<CellPoint?> triggerCell)
    {
        _engine = engine;
        _assets = assets;
        _triggerCell = triggerCell;
    }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        float scale = _assets.Scale;
        int cell = _assets.CellSize(scale);

        var trigger = _triggerCell();
        for (int x = 0; x < _engine.Width; x++)
            for (int y = 0; y < _engine.Height; y++)
            {
                var info = _engine.GetCell(new CellPoint(x, y));
                float px = x * cell;
                float py = y * cell;
                DrawCell(canvas, px, py, cell, info, trigger);
            }
    }

    private void DrawCell(ICanvas canvas, float x, float y, int cell, CellInfo info, CellPoint? trigger)
    {
        void Draw(string name) => canvas.DrawImage(_assets.Get(name, cell, cell), x, y, cell, cell);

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
                if (info.Position == trigger)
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
