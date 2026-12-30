using System.IO;
using System.Reflection;
using System.Security;
using System.Text.Json;
using Mica.Brightness;
using Velopack;
using Xunit;

namespace Mica.Displays.Tests;

public class StartupTests
{
    private static readonly StartupRegistration Rc = new(AppIdentity.Rc, @"C:\Local Data\YuukiAS.Mica.RC\current\Mica.RC.exe");
    private static readonly StartupRegistration Daily = new(AppIdentity.Stable, @"C:\Local Data\YuukiAS.Mica\current\Mica.App.exe");
    private readonly Dictionary<string, string> run = new(StringComparer.OrdinalIgnoreCase)
    {
        [Daily.Name] = Daily.Command
    };

    // Velopack.Run exits the process after a fast hook. Exercise the actual
    // delegates registered with the pinned SDK without exiting the test host.
    private void InvokeHook(string field, Action? cleanup = null, Action<string>? warn = null)
    {
        var app = Installer.Configure(cleanup ?? (() =>
            Rc.RemoveIfOwned(name => run.GetValueOrDefault(name), name => run.Remove(name))), warn);
        var hook = typeof(VelopackApp).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(hook);
        ((VelopackHook?)hook.GetValue(app))?.Invoke(new(0, 2, 0, "rc.1", ""));
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(SecurityException))]
    [InlineData(typeof(ArgumentException))]
    [InlineData(typeof(InvalidCastException))]
    public void RegistryFailureWarnsAndAllowsUninstall(Type type)
    {
        var error = (Exception)Activator.CreateInstance(type, Daily.Command)!;
        var warnings = new List<string>();
        InvokeHook("_uninstall", () => throw error, warnings.Add);

        var message = Assert.Single(warnings);
        using var json = JsonDocument.Parse(message);
        var entry = json.RootElement;
        Assert.Equal("StartupCleanupFailed", entry.GetProperty("Event").GetString());
        Assert.Equal("Uninstall", entry.GetProperty("Operation").GetString());
        Assert.Equal(AppIdentity.Id, entry.GetProperty("AppId").GetString());
        Assert.Equal(type.Name, entry.GetProperty("Error").GetString());
        Assert.Equal(error.HResult, entry.GetProperty("HResult").GetInt32());
        Assert.DoesNotContain("Mica.App.exe", message);
    }

    [Fact]
    public void FailedDeleteAndBrokenLogLeaveOtherRegistrationsIntact()
    {
        run[Rc.Name] = Rc.Command;
        bool warned = false;
        InvokeHook("_uninstall", () => Rc.RemoveIfOwned(name => run[name],
            _ => throw new IOException()), _ => { warned = true; throw new IOException(); });
        Assert.True(warned);
        Assert.Equal(Daily.Command, run[Daily.Name]);
        Assert.Equal(Rc.Command, run[Rc.Name]);
    }

    [Fact]
    public void MissingOrNonStringRunValuesAreIgnored()
    {
        var warnings = new List<string>();
        foreach (object? value in new object?[] { null, 1, new byte[] { 0 }, new[] { Rc.Command } })
            InvokeHook("_uninstall", () => Rc.RemoveIfOwned(_ => value, _ => Assert.Fail("Unexpected deletion")),
                warnings.Add);
        Assert.Empty(warnings);
        Assert.Equal(Daily.Command, Assert.Single(run).Value);
    }

    [Fact]
    public void UnrelatedFailuresStillSurface() =>
        Assert.Throws<InvalidOperationException>(() =>
            InvokeHook("_uninstall", () => throw new InvalidOperationException()));

    [Fact]
    public void DirectUninstallRemovesEnabledRcOnly()
    {
        Assert.Equal("YuukiAS.Mica.RC", Rc.Name);
        Assert.Equal("YuukiAS.Mica", Daily.Name);
        run[Rc.Name] = "\"C:\\Local Data\\YuukiAS.Mica.RC\\current\\Mica.RC.exe\"";
        InvokeHook("_uninstall");
        Assert.False(run.ContainsKey(Rc.Name));
        Assert.Equal(Daily.Command, Assert.Single(run).Value);
        InvokeHook("_uninstall");
        Assert.Equal(Daily.Command, run[Daily.Name]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SameChannelUpdateKeepsIntentAndDailyRegistration(bool enabled)
    {
        if (enabled) run[Rc.Name] = Rc.Command;
        InvokeHook("_obsolete"); // before update
        InvokeHook("_update");   // after update
        Assert.Equal(enabled, run.ContainsKey(Rc.Name));
        if (enabled) Assert.True(Rc.Owns(run[Rc.Name]));
        Assert.Equal(Daily.Command, run[Daily.Name]);
    }

    [Fact]
    public void UninstallDoesNotRemoveAnotherExecutableOrCommand()
    {
        foreach (var other in new[] { Daily.Command, Rc.Command + " --extra", "\"D:\\Other\\Mica.RC.exe\"" })
        {
            run[Rc.Name] = other;
            InvokeHook("_uninstall");
            Assert.Equal(other, run[Rc.Name]);
            Assert.Equal(Daily.Command, run[Daily.Name]);
        }
    }
}
