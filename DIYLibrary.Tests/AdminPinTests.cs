using DIYLibrary.Web.Services;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace DIYLibrary.Tests;

public sealed class AdminPinTests
{
    [Fact]
    public void Only_the_development_sample_may_be_shorter_than_six_digits()
    {
        Assert.True(PinRules.IsAcceptable("1234", allowDevelopmentPin: true));
        Assert.False(PinRules.IsAcceptable("1234", allowDevelopmentPin: false));
        Assert.False(PinRules.IsAcceptable("12345", allowDevelopmentPin: true));
        Assert.False(PinRules.IsAcceptable("12ab56", allowDevelopmentPin: false));
        Assert.True(PinRules.IsAcceptable("246810", allowDevelopmentPin: false));
    }

    [Fact]
    public void Production_rejects_a_short_pin_even_when_the_hash_matches()
    {
        var hash = PinHasher.Hash("1234");
        var verifier = new AdminCredentialVerifier(
            Options.Create(new LibraryOptions { Admin = new AdminOptions { PinHash = hash } }),
            new NamedEnvironment(Environments.Production));

        Assert.True(PinHasher.Verify("1234", hash));
        Assert.False(verifier.Verify("1234"));
    }

    [Fact]
    public void Development_accepts_the_sample_pin_only()
    {
        var verifier = new AdminCredentialVerifier(
            Options.Create(new LibraryOptions { Admin = new AdminOptions { Pin = "1234" } }),
            new NamedEnvironment(Environments.Development));

        Assert.True(verifier.Verify("1234"));
        Assert.False(verifier.Verify("9999"));
        Assert.False(verifier.Verify("000000"));
    }

    [Fact]
    public void Lockout_starts_after_five_failures_and_then_grows()
    {
        var throttle = new AdminLoginThrottle();
        var start = new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < 4; i++)
        {
            throttle.RecordFailure("10.0.0.8", start);
        }

        Assert.False(throttle.IsLocked("10.0.0.8", start));
        throttle.RecordFailure("10.0.0.8", start);
        Assert.Equal(TimeSpan.FromSeconds(30), throttle.RemainingLock("10.0.0.8", start));
        Assert.False(throttle.IsLocked("10.0.0.8", start.AddSeconds(30)));

        var later = start.AddSeconds(30);
        throttle.RecordFailure("10.0.0.8", later);
        Assert.Equal(TimeSpan.FromSeconds(60), throttle.RemainingLock("10.0.0.8", later));
        Assert.False(throttle.IsLocked("10.0.0.9", later));

        throttle.RecordSuccess("10.0.0.8");
        Assert.False(throttle.IsLocked("10.0.0.8", later));
    }

    private sealed class NamedEnvironment : IHostEnvironment
    {
        public NamedEnvironment(string name) => EnvironmentName = name;
        public string EnvironmentName { get; set; }
        public string ApplicationName { get; set; } = "tests";
        public string ContentRootPath { get; set; } = ".";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
