using System.Diagnostics;

namespace VoiSe.App;

internal static class VirtualCableCommand
{
    private const string ConfigureArgument = "--configure-vb-cable";
    private const string InstallArgument = "--install-configure-vb-cable";
    private const string InstallOnlyArgument = "--install-vb-cable";
    private const string ResumeConfigureArgument = "--resume-configure-vb-cable";
    private const string RestoreArgument = "--restore-vb-cable";

    public static bool TryRun(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (args.Length == 1 && string.Equals(args[0], ConfigureArgument, StringComparison.OrdinalIgnoreCase))
        {
            exitCode = ConfigureWithWait();
            return true;
        }

        if (args.Length == 2 && string.Equals(args[0], InstallArgument, StringComparison.OrdinalIgnoreCase))
        {
            exitCode = InstallAndConfigure(args[1]);
            return true;
        }

        if (args.Length == 2 && string.Equals(args[0], InstallOnlyArgument, StringComparison.OrdinalIgnoreCase))
        {
            exitCode = Install(args[1]);
            return true;
        }

        if (args.Length == 1 && string.Equals(args[0], ResumeConfigureArgument, StringComparison.OrdinalIgnoreCase))
        {
            exitCode = ResumeConfigurationAfterRestart();
            return true;
        }

        if (args.Length == 1 && string.Equals(args[0], RestoreArgument, StringComparison.OrdinalIgnoreCase))
        {
            foreach (var warning in VirtualCableEndpointManager.RestoreOriginalNames())
            {
                StartupLog.Write("VB-CABLE restore warning: " + warning);
            }
            return true;
        }

        return false;
    }

    public static ProcessStartInfo CreateConfigureStartInfo() => new(Environment.ProcessPath!)
    {
        UseShellExecute = true,
        Verb = "runas",
        WorkingDirectory = AppContext.BaseDirectory,
        Arguments = ConfigureArgument
    };

    public static ProcessStartInfo CreateInstallStartInfo(string installerPath) => new(Environment.ProcessPath!)
    {
        UseShellExecute = true,
        Verb = "runas",
        WorkingDirectory = AppContext.BaseDirectory,
        ArgumentList = { InstallArgument, installerPath }
    };

    private static int InstallAndConfigure(string installerPath)
    {
        var installExitCode = Install(installerPath);
        return installExitCode == 0 ? ConfigureWithWait() : installExitCode;
    }

    private static int Install(string installerPath)
    {
        try
        {
            var fullPath = ValidateInstallerPath(installerPath);
            using var installer = Process.Start(new ProcessStartInfo(fullPath)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(fullPath)!,
                WindowStyle = ProcessWindowStyle.Normal
            });

            if (installer is null)
            {
                StartupLog.Write("VB-CABLE setup process could not be started.");
                return 2;
            }

            installer.WaitForExit();
            StartupLog.Write($"VB-CABLE setup exited with code {installer.ExitCode}.");
            return installer.ExitCode;
        }
        catch (Exception ex)
        {
            StartupLog.Write("VB-CABLE install/configure command failed: " + ex);
            return 2;
        }
    }

    private static int ResumeConfigurationAfterRestart()
    {
        try
        {
            var current = VirtualCableEndpointManager.Inspect();
            if (current.FullyConfigured)
            {
                StartupLog.Write("Post-restart VoiSee Mic configuration is already complete.");
                return 0;
            }

            using var elevated = Process.Start(CreateConfigureStartInfo());
            if (elevated is null)
            {
                StartupLog.Write("Post-restart VoiSee Mic configuration could not request elevation.");
                return 2;
            }

            elevated.WaitForExit();
            StartupLog.Write($"Post-restart VoiSee Mic configuration exited with code {elevated.ExitCode}.");
            return elevated.ExitCode;
        }
        catch (Exception ex)
        {
            StartupLog.Write("Post-restart VoiSee Mic configuration failed: " + ex);
            return 2;
        }
    }

    private static int ConfigureWithWait()
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        VirtualCableConfigurationResult result;
        do
        {
            result = VirtualCableEndpointManager.Configure();
            foreach (var warning in result.Warnings)
            {
                StartupLog.Write("VB-CABLE configuration warning: " + warning);
            }

            if (result.RequiredEndpointsReady)
            {
                StartupLog.Write($"VB-CABLE configured: renamed={result.RenamedCount}, " +
                    $"multichannelFound={result.MultichannelFound}, hidden={result.MultichannelHidden}.");
                return result.FullyConfigured ? 0 : 4;
            }

            if (DateTime.UtcNow >= deadline)
            {
                StartupLog.Write("VB-CABLE endpoints did not become ready within 30 seconds.");
                return 3;
            }

            Thread.Sleep(TimeSpan.FromSeconds(1));
        }
        while (true);
    }

    private static string ValidateInstallerPath(string installerPath)
    {
        var fullPath = Path.GetFullPath(installerPath);
        var name = Path.GetFileName(fullPath);
        if (!File.Exists(fullPath)
            || (!string.Equals(name, "VBCABLE_Setup_x64.exe", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(name, "VBCABLE_Setup.exe", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("The selected file is not a VB-CABLE setup executable.");
        }

        var folder = Path.GetDirectoryName(fullPath)!;
        if (!Directory.EnumerateFiles(folder, "*.inf", SearchOption.AllDirectories).Any()
            || !Directory.EnumerateFiles(folder, "*.cat", SearchOption.AllDirectories).Any()
            || !Directory.EnumerateFiles(folder, "*.sys", SearchOption.AllDirectories).Any())
        {
            throw new InvalidOperationException("The complete signed VB-CABLE package was not found next to setup.");
        }

        return fullPath;
    }
}
