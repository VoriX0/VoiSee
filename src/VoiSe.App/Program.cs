using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using System;
using System.Linq;
using System.Threading;
using WinRT;

namespace VoiSe.App;

public static class Program
{
    internal static bool StartInBackground { get; private set; }
    internal static SingleInstanceCoordinator? InstanceCoordinator { get; private set; }

    [STAThread]
    public static void Main(string[] args)
    {
        try
        {
            AppDomain.CurrentDomain.UnhandledException += (_, eventArgs) =>
                StartupLog.Write("AppDomain unhandled exception: " + eventArgs.ExceptionObject);
            TaskScheduler.UnobservedTaskException += (_, eventArgs) =>
            {
                StartupLog.Write("Unobserved task exception: " + eventArgs.Exception);
                eventArgs.SetObserved();
            };
            StartupLog.Write("Program.Main started.");
            if (VirtualCableCommand.TryRun(args, out var commandExitCode))
            {
                Environment.ExitCode = commandExitCode;
                StartupLog.Write($"Virtual cable command finished with exit code {commandExitCode}.");
                return;
            }

            StartInBackground = args.Any(argument =>
                string.Equals(argument, "--background", StringComparison.OrdinalIgnoreCase));

            InstanceCoordinator = SingleInstanceCoordinator.Create();
            if (!InstanceCoordinator.IsPrimary)
            {
                var signaled = InstanceCoordinator.SignalPrimaryInstanceAsync().GetAwaiter().GetResult();
                StartupLog.Write(signaled
                    ? "Existing VoiSee instance was activated; secondary process exits."
                    : "Existing VoiSee instance was detected, but activation signaling failed.");
                InstanceCoordinator.Dispose();
                InstanceCoordinator = null;
                return;
            }

            ComWrappersSupport.InitializeComWrappers();
            StartupLog.Write("WinRT COM wrappers initialized.");

            Microsoft.UI.Xaml.Application.Start(_initializationCallbackParams =>
            {
                try
                {
                    StartupLog.Write("Application.Start callback entered.");
                    var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                    SynchronizationContext.SetSynchronizationContext(context);
                    new App();
                    StartupLog.Write("App instance created from Program.Main.");
                }
                catch (Exception ex)
                {
                    StartupLog.Write("Application.Start callback error: " + ex);
                    throw;
                }
            });

            StartupLog.Write("Program.Main finished normally.");
        }
        catch (Exception ex)
        {
            StartupLog.Write("Program.Main fatal error: " + ex);
            Environment.ExitCode = 1;
        }
        finally
        {
            InstanceCoordinator?.Dispose();
            InstanceCoordinator = null;
        }
    }
}
