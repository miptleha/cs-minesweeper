namespace MinesweeperEto
{
    /// <summary>Точка входа болванки: окно появится на фазе реализации фреймворка (§6.x).</summary>
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            // Проверка загрузки embedded-ассета (DoD болванки).
            try
            {
                _ = Assets.GetPng("smiley");
            }
            catch
            {
                // Ассет не вшит — для болванки не критично.
            }

            Eto.Platform.Initialize(Eto.Platforms.WinForms);

            var assets = new EtoAssets();
            var recordStore = new MinesweeperCore.Infrastructure.JsonRecordStore();
            var engine = new MinesweeperCore.Engine.GameEngine(
                new MinesweeperCore.Infrastructure.SystemRandomProvider(), recordStore);

            new Eto.Forms.Application().Run(new MainForm(assets, recordStore, engine));
        }
    }
}
