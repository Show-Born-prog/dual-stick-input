using System.IO;
using DualStick.Windows;

internal static class Program
{
    [STAThread]
    private static int Main() => SmokeTest.Run(Path.Combine(AppContext.BaseDirectory,"smoke-results"));
}
