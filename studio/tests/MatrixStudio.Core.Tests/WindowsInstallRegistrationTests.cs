using MatrixStudio.Core;

namespace MatrixStudio.Core.Tests;

public sealed class WindowsInstallRegistrationTests
{
    public static bool IsWindows => OperatingSystem.IsWindows();

    [Theory(Skip = "Windows path semantics", SkipUnless = nameof(IsWindows))]
    [InlineData(@"C:\Users\Someone\AppData\Local\Programs\Matrix Screensaver Studio\wlmatrix.scr", true)]
    [InlineData("\"C:\\Users\\Someone\\AppData\\Local\\Programs\\Matrix Screensaver Studio\\wlmatrix.scr\"", true)]
    [InlineData("WLMATRIX.SCR", true)]
    [InlineData(@"C:\Other\wlmatrix.scr", true)]
    [InlineData(@"C:\Windows\System32\scrnsave.scr", false)]
    [InlineData("", false)]
    public void RefuseSelectedMatrixSaverWithoutRegistryWrites(string configured, bool blocked)
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.Equal(blocked, WindowsInstallRegistration.ReferencesSaver(configured,
            @"C:\Users\Someone\AppData\Local\Programs\Matrix Screensaver Studio\wlmatrix.scr"));
    }

    [Fact(Skip = "Windows path semantics", SkipUnless = nameof(IsWindows))]
    public void InstallerCommandRefusesPortableBuildDirectory()
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.Equal(WindowsInstallRegistration.InvalidInstallation,
            WindowsInstallRegistration.Check(Path.GetTempPath(), true));
    }
}
