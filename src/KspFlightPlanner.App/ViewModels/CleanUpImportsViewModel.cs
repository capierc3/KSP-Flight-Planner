using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>One old import in the list.</summary>
public sealed class OldImportRow(OldImport import, Action changed) : ObservableObject
{
    private bool _isChecked = import.Suggested;

    public OldImport Import { get; } = import;
    public bool IsChecked { get => _isChecked; set { if (SetProperty(ref _isChecked, value)) changed(); } }
    public string Name => Import.Location.Name;
    public string Orbiting => Import.Location.BodyName;
    public string Orbit => CustomLocations.AltitudeText(Import.Location);
    public string Why => Import.Why;
    public string Keep => Import.Keep ?? "";
}

/// <summary>The Clean up old imports window: imported locations whose ship is gone, and extra copies, to remove.</summary>
public sealed class CleanUpImportsViewModel : ObservableObject
{
    private readonly SaveSync _sync;

    /// <param name="open">The mission open in Mission Planning, saved or not.</param>
    public CleanUpImportsViewModel(SaveSync sync, IReadOnlyList<SavedMission> missions, MissionDefinition open)
    {
        _sync = sync;
        var used = new Dictionary<string, string>();
        void Uses(MissionDefinition d, string who)
        {
            foreach (var s in d.Stops)
            {
                used.TryAdd(s.NodeKey, who);
                if (s.Rendezvous is { } r) used.TryAdd($"custom.{r.TargetLocationId}", who);
            }
        }
        foreach (var m in missions) Uses(m.Definition, $"mission {m.Info.Number ?? m.Name}");
        Uses(open, "the open mission");
        Rows = sync.OldImports(l => used.GetValueOrDefault(l.Key)).Select(o => new OldImportRow(o, () => OnPropertyChanged(nameof(RemoveText)))).ToList();
        RemoveCommand = new RelayCommand(Remove, () => Rows.Any(r => r.IsChecked));
        SelectAllCommand = new RelayCommand(() => { foreach (var r in Rows) r.IsChecked = true; });
        SelectNoneCommand = new RelayCommand(() => { foreach (var r in Rows) r.IsChecked = false; });
    }

    public string Header => $"Old imports in {_sync.SaveName}";
    public IReadOnlyList<OldImportRow> Rows { get; }
    public bool HasNone => Rows.Count == 0;
    public RelayCommand RemoveCommand { get; }
    public RelayCommand SelectAllCommand { get; }
    public RelayCommand SelectNoneCommand { get; }
    public string RemoveText => Rows.Count(r => r.IsChecked) is var n && n == 1 ? "Remove 1 import" : $"Remove {n} imports";

    /// <summary>Asks the player, and closes the window; set by the view.</summary>
    public Func<string, bool> Confirm { get; set; } = _ => false;
    public Action Close { get; set; } = () => { };

    private void Remove()
    {
        var ticked = Rows.Where(r => r.IsChecked).ToList();
        var inUse = ticked.Count(r => r.Import.Keep?.StartsWith("Used by", StringComparison.Ordinal) == true);
        if (!Confirm($"Remove {(ticked.Count == 1 ? $"\"{ticked[0].Name}\"" : $"{ticked.Count} imported locations")} from the planner? This can't be undone."
                     + (inUse > 0 ? $"\n\n{(inUse == 1 ? "One is" : $"{inUse} are")} used by a mission, which drops its stops there." : "")
                     + "\n\nNothing changes in KSP.")) return;
        _sync.Remove(ticked.Select(r => r.Import.Location.Id));
        Close();
    }
}
