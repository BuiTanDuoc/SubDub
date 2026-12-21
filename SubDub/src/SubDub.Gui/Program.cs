using Sunny.UI;

namespace SubDub.Gui;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        // Font mặc định của SunnyUI (Microsoft YaHei) hiển thị tiếng Việt không đẹp.
        UIStyles.GlobalFont = true;
        UIStyles.GlobalFontName = "Segoe UI";
        UIStyles.DPIScale = true;
        ViResources.Apply(); // hộp thoại SunnyUI dùng tiếng Việt thay vì tiếng Trung
        Application.Run(new MainForm());
    }
}
