namespace CheckinHub.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        try
        {
            Log("starting");
            ApplicationConfiguration.Initialize();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (_, e) => ShowError(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (_, e) => ShowError(e.ExceptionObject as Exception);

            var form = new MainForm();
            form.Shown += (_, _) => Log("shown");
            Application.Run(form);
            Log("exited");
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private static void Log(string text)
    {
        try
        {
            var dir = Path.Combine(AppContext.BaseDirectory, "data");
            Directory.CreateDirectory(dir);
            File.AppendAllText(
                Path.Combine(dir, "startup.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}{Environment.NewLine}");
        }
        catch
        {
            // 诊断日志失败不影响启动
        }
    }

    private static void ShowError(Exception? ex)
    {
        if (ex == null)
            return;

        try
        {
            var dir = Path.Combine(AppContext.BaseDirectory, "data");
            Directory.CreateDirectory(dir);
            File.AppendAllText(
                Path.Combine(dir, "error.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}{Environment.NewLine}");
        }
        catch
        {
            // 写日志失败时仍要显示错误
        }

        MessageBox.Show(ex.ToString(), "CheckinHub 发生错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
