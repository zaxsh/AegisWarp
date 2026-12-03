using AegisWarp.Native;

namespace AegisWarp.Client.Modes;

internal static class ConsoleAttachHelper
{
    internal static void AttachParentConsoleIfInteractive()
    {
        if (!Console.IsOutputRedirected && !Console.IsErrorRedirected)
        {
            Kernel32Native.AttachConsole(Kernel32Native.AttachParentProcess);
        }
    }
}
