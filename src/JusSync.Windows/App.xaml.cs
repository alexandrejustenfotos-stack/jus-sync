using System.Windows;
using System.Windows.Threading;
using JusSync.Windows.Platform;

namespace JusSync.Windows;

public partial class App : Application
{
    private Mutex? instance;
    private bool desktop;
    private bool handlingFailure;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args is ["--guard", var id, var start, var generation] &&
            int.TryParse(id, out int parent) && long.TryParse(start, out long stamp) && Guid.TryParse(generation, out var lease))
        {
            WindowsRouting.Guard(parent, stamp, lease);
            Shutdown();
            return;
        }
        if (e.Args is ["--restore"])
        {
            int code;
            try { code = WindowsRouting.Restore() ? 0 : 1; }
            catch (Exception ex) { AppFiles.Error("Atalho de restauração", ex); code = 1; }
            Shutdown(code);
            return;
        }

        instance = new Mutex(true, @"Local\JusSync.Desktop", out bool first);
        if (!first)
        {
            if (!e.Args.Contains("--minimized"))
                MessageBox.Show("O Jus Sync já está aberto.", "Jus Sync", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        desktop = true;
        AppFiles.Log($"Aplicativo iniciado · Windows {Environment.OSVersion.Version} · runtime {Environment.Version}.");
        DispatcherUnhandledException += HandleInterfaceFailure;
        AppDomain.CurrentDomain.UnhandledException += LogUnhandledFailure;
        try { WindowsRouting.RecoverStale(); }
        catch (Exception ex) { AppFiles.Error("Recuperar rota na abertura", ex); }

        try
        {
            MainWindow = new MainWindow();
            if (e.Args.Contains("--minimized")) MainWindow.WindowState = WindowState.Minimized;
            MainWindow.Show();
        }
        catch (Exception ex) { CloseAfterFailure(ex); }
    }

    private void HandleInterfaceFailure(object sender, DispatcherUnhandledExceptionEventArgs args)
    {
        args.Handled = true;
        CloseAfterFailure(args.Exception);
    }

    private static void LogUnhandledFailure(object sender, UnhandledExceptionEventArgs args)
    {
        if (args.ExceptionObject is Exception exception)
            AppFiles.Error("Falha inesperada fora da interface", exception);
    }

    private void CloseAfterFailure(Exception exception)
    {
        if (handlingFailure) return;
        handlingFailure = true;
        AppFiles.Error("Falha inesperada na interface", exception);
        try
        {
            if (MainWindow is MainWindow window) window.CloseSession();
            TryRestoreOnExit();
            MessageBox.Show("O Jus Sync precisou encerrar. Veja o registro em %LOCALAPPDATA%\\JusSync\\jus-sync.log.",
                "Jus Sync", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch (Exception ex) { AppFiles.Error("Encerrar após falha de interface", ex); }
        finally { Shutdown(-1); }
    }

    private static void TryRestoreOnExit()
    {
        if (!WindowsRouting.HasLease) return;
        try
        {
            var recovery = Task.Run(WindowsRouting.RestoreOwned);
            if (!recovery.Wait(TimeSpan.FromSeconds(4)) || !recovery.Result)
                AppFiles.Log("A restauração segue pendente para o guardião.");
        }
        catch (Exception ex) { AppFiles.Error("Recuperar rota no encerramento", ex); }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (desktop)
        {
            AppDomain.CurrentDomain.UnhandledException -= LogUnhandledFailure;
            if (!handlingFailure) TryRestoreOnExit();
        }
        instance?.Dispose();
        base.OnExit(e);
    }
}
