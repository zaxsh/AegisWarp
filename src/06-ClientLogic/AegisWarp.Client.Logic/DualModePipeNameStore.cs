using AegisWarp.ProcessCommunication.Common;
using Microsoft.Win32;

namespace AegisWarp.Client.Logic;

public sealed class DualModePipeNameStore : IPipeNameStore
{
    private readonly RegistryPipeNameStore _hklmStore = new(RegistryHive.LocalMachine);
    private readonly RegistryPipeNameStore _hkcuStore = new(RegistryHive.CurrentUser);

    public bool IsLastReadKernelMode { get; private set; }
    public bool PreferUserModeOnly { get; set; }

    public void PublishPipeName(string pipeName) => _hkcuStore.PublishPipeName(pipeName);

    public string? ReadPipeName()
    {
        if (!PreferUserModeOnly)
        {
            string? hklmPipe = _hklmStore.ReadPipeName();
            if (!string.IsNullOrWhiteSpace(hklmPipe))
            {
                IsLastReadKernelMode = true;
                return hklmPipe;
            }
        }

        IsLastReadKernelMode = false;
        return _hkcuStore.ReadPipeName();
    }

    public void DeletePipeName() => _hkcuStore.DeletePipeName();
}
