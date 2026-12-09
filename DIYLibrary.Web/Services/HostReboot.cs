using System.ComponentModel;
using System.Diagnostics;

namespace DIYLibrary.Web.Services;

public readonly record struct HostRebootResult(bool Started, string Message);

public interface IHostReboot
{
    Task<HostRebootResult> RequestAsync(CancellationToken cancellationToken = default);
}

public readonly record struct HostCommandResult(int ExitCode, string Error);

public interface IHostCommand
{
    Task<HostCommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken cancellationToken);
}

public sealed class ProcessHostCommand : IHostCommand
{
    public async Task<HostCommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo
        {
            FileName = fileName,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException($"{fileName} did not start.");
        try
        {
            var error = await process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            return new HostCommandResult(process.ExitCode, error.Trim());
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }
            }

            throw;
        }
    }
}

/// <summary>
/// Asks systemd to restart the machine. systemctl is not setuid, so this still works
/// when the service has NoNewPrivileges=true. The diylibrary user needs the polkit rule
/// installed by setup.sh; the app does not call sudo.
/// </summary>
public sealed class SystemdHostReboot : IHostReboot
{
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(8);
    private readonly IHostCommand _commands;
    private readonly ILogger<SystemdHostReboot> _logger;
    private readonly bool _linux;

    public SystemdHostReboot(IHostCommand commands, ILogger<SystemdHostReboot> logger)
        : this(commands, logger, OperatingSystem.IsLinux())
    {
    }

    public SystemdHostReboot(IHostCommand commands, ILogger<SystemdHostReboot> logger, bool linux)
    {
        _commands = commands;
        _logger = logger;
        _linux = linux;
    }

    public async Task<HostRebootResult> RequestAsync(CancellationToken cancellationToken = default)
    {
        if (!_linux)
        {
            return new HostRebootResult(false, "Reboot only works on the Raspberry Pi.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(CommandTimeout);
        try
        {
            var result = await _commands.RunAsync("systemctl", ["reboot", "--ignore-inhibitors"], timeout.Token);
            if (result.ExitCode == 0)
            {
                return new HostRebootResult(true, "The Raspberry Pi is restarting.");
            }

            _logger.LogWarning("Reboot was refused. {Error}", result.Error);
            return new HostRebootResult(false, "The Pi did not restart. Run setup again so this kiosk is allowed to reboot.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Reboot command timed out.");
            return new HostRebootResult(false, "The Pi did not restart. Run setup again so this kiosk is allowed to reboot.");
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "systemctl was not available.");
            return new HostRebootResult(false, "Reboot only works on the Raspberry Pi.");
        }
    }
}
