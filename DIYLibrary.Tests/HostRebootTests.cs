using System.ComponentModel;
using System.Net;
using System.Text.RegularExpressions;
using DIYLibrary.Web.Models;
using DIYLibrary.Web.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;

namespace DIYLibrary.Tests;

public sealed class HostRebootTests : IAsyncDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("diylibrary-reboot-").FullName;
    private readonly RecordingReboot _reboot = new();
    private readonly DiyLibraryFactory _factory;

    public HostRebootTests()
    {
        _factory = new DiyLibraryFactory(Path.Combine(_root, "library.db"), _reboot);
    }

    [Fact]
    public async Task A_non_linux_host_does_not_start_a_process()
    {
        var commands = new RecordingCommand();
        var reboot = new SystemdHostReboot(commands, NullLogger<SystemdHostReboot>.Instance, linux: false);

        var result = await reboot.RequestAsync();

        Assert.False(result.Started);
        Assert.Contains("Raspberry Pi", result.Message, StringComparison.Ordinal);
        Assert.Empty(commands.Calls);
    }

    [Fact]
    public async Task Linux_reboot_asks_systemd_and_does_not_use_sudo()
    {
        var commands = new RecordingCommand { Result = new HostCommandResult(0, "") };
        var reboot = new SystemdHostReboot(commands, NullLogger<SystemdHostReboot>.Instance, linux: true);

        var result = await reboot.RequestAsync();

        Assert.True(result.Started);
        var call = Assert.Single(commands.Calls);
        Assert.Equal("systemctl", call.FileName);
        Assert.Equal(["reboot", "--ignore-inhibitors"], call.Arguments);
    }

    [Fact]
    public async Task A_refused_or_missing_reboot_command_does_not_claim_success()
    {
        var refused = new SystemdHostReboot(
            new RecordingCommand { Result = new HostCommandResult(1, "Access denied") },
            NullLogger<SystemdHostReboot>.Instance,
            linux: true);
        var missing = new SystemdHostReboot(
            new ThrowingCommand(),
            NullLogger<SystemdHostReboot>.Instance,
            linux: true);

        var denied = await refused.RequestAsync();
        var unavailable = await missing.RequestAsync();

        Assert.False(denied.Started);
        Assert.Contains("setup", denied.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(unavailable.Started);
        Assert.Contains("Raspberry Pi", unavailable.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Anonymous_reboot_is_sent_to_the_kiosk_and_does_not_restart()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var get = await client.GetAsync("/Dashboard/Reboot");
        var post = await client.PostAsync("/Dashboard/Reboot", new FormUrlEncodedContent([]));
        var home = await client.GetStringAsync("/");

        Assert.Equal(HttpStatusCode.Redirect, get.StatusCode);
        Assert.Contains("/Kiosk/Checkout", get.Headers.Location?.OriginalString, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);
        Assert.DoesNotContain("/Dashboard/Reboot", home, StringComparison.Ordinal);
        Assert.Equal(0, _reboot.Calls);
    }

    [Fact]
    public async Task A_signed_in_librarian_confirms_reboot_without_restarting_the_test_host()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = true,
            HandleCookies = true
        });
        var checkout = await client.GetStringAsync("/Kiosk/Checkout");
        await PostFormAsync(client, "/Kiosk/Scan", checkout, new Dictionary<string, string>
        {
            ["code"] = SampleCatalog.LibrarianBarcode
        });

        var page = await client.GetStringAsync("/Dashboard/Reboot");
        Assert.Contains("Restart the Raspberry Pi?", page, StringComparison.Ordinal);
        Assert.Contains("Reboot", page, StringComparison.Ordinal);

        _reboot.Result = new HostRebootResult(false, "The Pi did not restart. Run setup again so this kiosk is allowed to reboot.");
        var refused = await client.PostAsync("/Dashboard/Reboot", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Token(page)
        }));
        var refusedBody = await refused.Content.ReadAsStringAsync();
        Assert.Contains("Run setup again", refusedBody, StringComparison.Ordinal);
        Assert.DoesNotContain("is restarting", refusedBody, StringComparison.Ordinal);

        page = await client.GetStringAsync("/Dashboard/Reboot");
        _reboot.Result = new HostRebootResult(true, "The Raspberry Pi is restarting.");
        var started = await client.PostAsync("/Dashboard/Reboot", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Token(page)
        }));
        var body = await started.Content.ReadAsStringAsync();
        var overview = await client.GetStringAsync("/Dashboard");

        Assert.Contains("The Raspberry Pi is restarting.", body, StringComparison.Ordinal);
        Assert.Contains(LibraryEventType.HostReboot, overview, StringComparison.Ordinal);
        Assert.Contains("restarted the Raspberry Pi", overview, StringComparison.Ordinal);
        Assert.Equal(2, _reboot.Calls);
    }

    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static async Task PostFormAsync(HttpClient client, string path, string page, Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = Token(page);
        var response = await client.PostAsync(path, new FormUrlEncodedContent(fields));
        response.EnsureSuccessStatusCode();
    }

    private static string Token(string html)
    {
        var match = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        if (!match.Success)
        {
            match = Regex.Match(html, "value=\"([^\"]+)\"[^>]*name=\"__RequestVerificationToken\"");
        }

        Assert.True(match.Success, "Antiforgery token was missing from the page.");
        return match.Groups[1].Value;
    }

    private sealed class RecordingReboot : IHostReboot
    {
        public int Calls { get; private set; }
        public HostRebootResult Result { get; set; } = new(true, "The Raspberry Pi is restarting.");

        public Task<HostRebootResult> RequestAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(Result);
        }
    }

    private sealed class RecordingCommand : IHostCommand
    {
        public List<(string FileName, string[] Arguments)> Calls { get; } = [];
        public HostCommandResult Result { get; set; } = new(0, "");

        public Task<HostCommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Calls.Add((fileName, arguments.ToArray()));
            return Task.FromResult(Result);
        }
    }

    private sealed class ThrowingCommand : IHostCommand
    {
        public Task<HostCommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
            throw new Win32Exception("systemctl was not found.");
    }

    private sealed class DiyLibraryFactory : WebApplicationFactory<Program>
    {
        private readonly string _databasePath;
        private readonly IHostReboot _reboot;

        public DiyLibraryFactory(string databasePath, IHostReboot reboot)
        {
            _databasePath = databasePath;
            _reboot = reboot;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("Library:DatabasePath", _databasePath);
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Library:DatabasePath"] = _databasePath
                });
            });
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IHostReboot>();
                services.AddSingleton(_reboot);
            });
        }
    }
}
