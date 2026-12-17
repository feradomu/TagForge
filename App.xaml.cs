using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using CueForge.Services;

namespace CueForge;

public partial class App : System.Windows.Application
{
    private static readonly object ErrorLogGate = new();
    private int _fatalInterfaceErrorShown;
    private static readonly string ErrorLogFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CueForge", "Logs");

    public App()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            WriteErrorLog(args.ExceptionObject as Exception ?? new Exception(args.ExceptionObject?.ToString() ?? "Falha desconhecida"), "AppDomain");
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            WriteErrorLog(args.Exception, "Tarefa em segundo plano");
            args.SetObserved();
        };
    }


    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        var logPath = WriteErrorLog(e.Exception, "Interface");
        e.Handled = true;
        // A mesma falha de layout pode reaparecer várias vezes durante uma única
        // medição da janela. Exiba somente um aviso e encerre de forma controlada.
        if (Interlocked.Exchange(ref _fatalInterfaceErrorShown, 1) != 0) return;
        if (IsRecoverablePresentationError(e.Exception))
        {
            System.Windows.MessageBox.Show(
                $"O TagForge encontrou uma falha visual recuperável e continuou aberto.\n\nDetalhes salvos em:\n{logPath}",
                "TagForge · falha visual recuperada", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(-1);
            return;
        }

        System.Windows.MessageBox.Show(
            $"O TagForge encontrou um erro e foi fechado com segurança. Nenhum comando adicional será executado.\n\nDetalhes salvos em:\n{logPath}",
            "TagForge · erro protegido", MessageBoxButton.OK, MessageBoxImage.Error);
        Shutdown(-1);
    }

    private static bool IsRecoverablePresentationError(Exception exception) =>
        exception is InvalidOperationException &&
        exception.Message.Contains("TwoWay", StringComparison.OrdinalIgnoreCase) &&
        (exception.Message.Contains("somente leitura", StringComparison.OrdinalIgnoreCase) ||
         exception.Message.Contains("read-only", StringComparison.OrdinalIgnoreCase));

    private static string WriteErrorLog(Exception exception, string source)
    {
        try
        {
            Directory.CreateDirectory(ErrorLogFolder);
            var path = Path.Combine(ErrorLogFolder, $"erro-{DateTime.Now:yyyy-MM-dd}.log");
            var entry = $"[{DateTimeOffset.Now:O}] {source}{Environment.NewLine}{exception}{Environment.NewLine}{new string('-', 80)}{Environment.NewLine}";
            lock (ErrorLogGate) File.AppendAllText(path, entry, new UTF8Encoding(false));
            return path;
        }
        catch
        {
            return Path.Combine(ErrorLogFolder, "erro.log");
        }
    }
}
