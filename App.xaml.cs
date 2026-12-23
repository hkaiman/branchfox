using System.Windows;
using System.Windows.Threading;
using BranchFox.Services;

namespace BranchFox;

public partial class App : Application
{
    public App()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
                Log.Error("Unhandled domain exception", ex);
        };
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Unhandled UI exception", e.Exception);
        try
        {
            MessageBox.Show(
                $"An unexpected error occurred:\n\n{e.Exception.Message}\n\nDetails were written to the BranchFox log.",
                "BranchFox",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        catch
        {
        }
        e.Handled = true;
    }
}
