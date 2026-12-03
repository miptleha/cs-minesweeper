// Program (MewUI): регистрация платформы Win32 + Direct2D-бэкенда (по README
// MewUI — обязательный шаг перед Application.Run), запуск главного окна.

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MinesweeperMewUi;

// Платформенный хост Win32 + рендер-бэкенд Direct2D (рекомендованный по
// умолчанию для Windows; альтернативы — GdiBackend.Register() и
// MewVGWin32Backend.Register()).
Win32Platform.Register();
Direct2DBackend.Register();

var window = new MainWindow()
    .Title("Сапёр")
    // Начальный размер под уровень «Новичок»; MainWindow подгонит его сам (StartGame).
    .Fixed(300, 300)
    // Иконка окна: IconSource разбирает байты .ico (ICONDIR + ICONDIRENTRY),
    // поддерживает PNG- и DIB-записи и сам выбирает слой, ближайший к нужному
    // размеру. Embedded-подход группы A (Resources.icon.ico).
    .Icon(IconSource.FromBytes(Assets.GetIco("icon")))
    .StartCenterScreen();

Application.Run(window);
