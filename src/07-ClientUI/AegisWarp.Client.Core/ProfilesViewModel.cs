using System.Collections.ObjectModel;
using AegisWarp.Client.Logic.Contracts;
using AegisWarp.Configurations.Contracts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AegisWarp.Client.Core;

public sealed partial class ProfilesViewModel : ViewModelBase
{
    private readonly IProfilesManager _profilesManager;
    private readonly IProtectionOrchestrator _orchestrator;

    [ObservableProperty]
    private ConnectionProfile? _selectedProfile;

    [ObservableProperty]
    private string _newProfileName = string.Empty;

    [ObservableProperty]
    private string _newProfileDescription = string.Empty;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    public ObservableCollection<ConnectionProfile> Profiles { get; } = [];

    public ProfilesViewModel(IProfilesManager profilesManager, IProtectionOrchestrator orchestrator)
    {
        _profilesManager = profilesManager;
        _orchestrator = orchestrator;
        RefreshProfiles();
    }

    public void RefreshProfiles()
    {
        Profiles.Clear();
        foreach (ConnectionProfile profile in _profilesManager.GetProfiles())
        {
            Profiles.Add(profile);
        }
        SelectedProfile ??= Profiles.FirstOrDefault();
    }

    [RelayCommand]
    public async Task ApplyProfileAsync(ConnectionProfile? profile)
    {
        ConnectionProfile? target = profile ?? SelectedProfile;
        if (target is null)
        {
            return;
        }

        try
        {
            await _orchestrator.ApplySettingsAsync(target.Settings);
            StatusMessage = $"Applied profile '{target.Name}'.";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
    }

    [RelayCommand]
    public async Task CreateCustomProfileAsync()
    {
        string name = NewProfileName.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            StatusMessage = "Enter a profile name before saving.";
            return;
        }

        var profile = new ConnectionProfile(
            Id: $"custom-{Guid.NewGuid():N}",
            Name: name,
            Description: string.IsNullOrWhiteSpace(NewProfileDescription) ? "User-defined AegisWarp profile" : NewProfileDescription.Trim(),
            IsBuiltIn: false,
            Settings: new AegisSettings());

        try
        {
            await _profilesManager.SaveCustomProfileAsync(profile);
            NewProfileName = string.Empty;
            NewProfileDescription = string.Empty;
            RefreshProfiles();
            StatusMessage = $"Saved custom profile '{profile.Name}'.";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
    }

    [RelayCommand]
    public async Task DeleteCustomProfileAsync(ConnectionProfile? profile)
    {
        ConnectionProfile? target = profile ?? SelectedProfile;
        if (target is null)
        {
            return;
        }

        try
        {
            await _profilesManager.DeleteCustomProfileAsync(target.Id);
            RefreshProfiles();
            StatusMessage = $"Deleted custom profile '{target.Name}'.";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
    }
}
