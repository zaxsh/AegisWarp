using AegisWarp.Native;
using AegisWarp.OperatingSystems.Contracts;

namespace AegisWarp.OperatingSystems;

public sealed class PipeClientProcessIdentifier : IPipeClientProcessIdentifier
{
    public bool TryGetClientProcessInfo(nint pipeHandle, out int processId, out string? executablePath)
    {
        processId = 0;
        executablePath = null;

        if (pipeHandle == nint.Zero || pipeHandle == new nint(-1))
        {
            return false;
        }

        if (!Kernel32Native.GetNamedPipeClientProcessId(pipeHandle, out uint rawPid) || rawPid == 0)
        {
            return false;
        }

        if (!Kernel32Native.TryGetProcessExecutablePath(rawPid, out executablePath) || string.IsNullOrWhiteSpace(executablePath))
        {
            return false;
        }

        processId = unchecked((int)rawPid);
        return true;
    }
}
