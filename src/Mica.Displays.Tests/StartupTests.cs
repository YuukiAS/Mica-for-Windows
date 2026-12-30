using System.Reflection;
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
    private void InvokeHook(string field)
    {
        var app = Installer.Configure(() => Rc.RemoveIfOwned(name => run.GetValueOrDefault(name), name => run.Remove(name)));
        var hook = typeof(VelopackApp).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(hook);
        ((VelopackHook?)hook.GetValue(app))?.Invoke(new(0, 2, 0, "rc.1", ""));
    }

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
