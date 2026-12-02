using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CVC.RealtimeInterpreter.Core.Providers;

namespace CVC.RealtimeInterpreter.Desktop.ViewModels;

public sealed record AddModelChoice(ProviderConnectionType Type, string? ModelId, string Label);

/// <summary>One service (STT, translation, or speech generation) and the models managed for it.</summary>
public sealed partial class ServiceSectionViewModel : ObservableObject
{
    private readonly ProviderSettingsViewModel owner;

    public ServiceSectionViewModel(ProviderSettingsViewModel owner, ProviderCapability role)
    {
        this.owner = owner;
        Role = role;
        RefreshChoices();
    }

    public ProviderSettingsViewModel Owner => owner;
    public ProviderCapability Role
    {
        get;
    }
    public ObservableCollection<ServiceModelViewModel> Entries { get; } = [];
    public string Title => owner.RoleTitle(Role);
    public string Description => owner.RoleDescription(Role);
    public string AddLabel => owner.AddModelLabel;
    public string AddChoiceLabel => owner.AddChoiceLabel;
    public string EmptyText => owner.EmptySectionLabel;
    public bool IsEmpty => Entries.Count == 0;

    [ObservableProperty]
    private IReadOnlyList<AddModelChoice> addChoices = [];
    [ObservableProperty]
    private AddModelChoice? selectedAddChoice;

    public void Sync(ProviderConfiguration state)
    {
        ServiceSection section = state.SectionFor(Role);
        foreach (ServiceModelViewModel stale in Entries.Where(item => section.Models.All(model => model.Id != item.Id)).ToArray())
        {
            Entries.Remove(stale);
        }

        for (int index = 0; index < section.Models.Length; index++)
        {
            ServiceModel entry = section.Models[index];
            ServiceModelViewModel? existing = Entries.FirstOrDefault(item => item.Id == entry.Id);
            if (existing is null)
            {
                existing = new(owner, Role, entry);
                Entries.Insert(Math.Min(index, Entries.Count), existing);
            }

            bool active = section.ActiveId == entry.Id;
            if (existing.IsActive != active)
            {
                existing.Sync(entry, active);
            }
        }

        OnPropertyChanged(nameof(IsEmpty));
    }

    public void RefreshLabels()
    {
        RefreshChoices();
        foreach (string property in new[] { nameof(Title), nameof(Description), nameof(AddLabel), nameof(AddChoiceLabel), nameof(EmptyText) })
        {
            OnPropertyChanged(property);
        }

        foreach (ServiceModelViewModel entry in Entries)
        {
            entry.RefreshLabels();
        }
    }

    private void RefreshChoices()
    {
        AddModelChoice? previous = SelectedAddChoice;
        List<AddModelChoice> choices = [];
        foreach (ProviderConnectionType type in Enum.GetValues<ProviderConnectionType>())
        {
            if (!ProviderCatalog.SupportedCapabilities(type).HasFlag(Role))
            {
                continue;
            }

            string typeLabel = owner.ConnectionTypeLabel(type);
            if (type == ProviderConnectionType.OpenAiCompatible)
            {
                choices.Add(new(type, null, $"{typeLabel} · {owner.CustomModelChoiceLabel}"));
                continue;
            }

            choices.AddRange(ProviderCatalog.ModelsFor(type, Role).Select(model => new AddModelChoice(type, model.Id, $"{typeLabel} · {model.Id}")));
        }

        AddChoices = choices;
        SelectedAddChoice = choices.FirstOrDefault(choice => previous is not null && choice.Type == previous.Type &&
            choice.ModelId == previous.ModelId) ?? choices.FirstOrDefault();
    }

    [RelayCommand]
    private void AddModel()
    {
        if (SelectedAddChoice is not null)
        {
            owner.AddEntry(Role, SelectedAddChoice);
        }
    }
}
