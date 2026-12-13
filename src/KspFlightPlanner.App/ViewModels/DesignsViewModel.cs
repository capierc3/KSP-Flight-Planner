using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>A ship built from a design (docs/DESIGNS.md): where it is now and how it's linked.</summary>
public sealed record DesignShipRow(string Name, string Where, string How, bool CanUnlink, ICommand Open, ICommand Unlink);

/// <summary>A ship in the save that could be linked to the design.</summary>
public sealed record DesignShipChoice(SavedVessel Vessel, string Label)
{
    public override string ToString() => Label;
}

/// <summary>What a design report can do with its ships; each returns a problem to show, or null.</summary>
public sealed record DesignShipActions(Action<SavedVessel> Link, Action<SavedVessel> Unlink, Action<string> Open);

/// <summary>
/// The Engineering Designs pane and its Design report (docs/DESIGNS.md): every saved design in the save's VAB and SPH, and
/// the picked one taken apart, with the ships in the save built from it (linked by a mission or by hand).
/// </summary>
public sealed class DesignsViewModel : ObservableObject, IReportHost
{
    private readonly SaveSync _sync;
    private readonly DesignLibrary _designs;
    private readonly VesselProfiles _profiles;
    private readonly MissionRepository _missions;
    private string? _selectedPath;
    private object? _detail;
    private string _reportTitle = "Design report";
    private string _search = "";

    public DesignsViewModel(SaveSync sync, DesignLibrary designs, VesselProfiles profiles, MissionRepository missions)
    {
        _sync = sync;
        _designs = designs;
        _profiles = profiles;
        _missions = missions;
        designs.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(DesignLibrary.Entries)) Rebuild(); };
        sync.PropertyChanged += OnSyncChanged;
        profiles.Changed += _ => RefreshDetail();
        Rebuild();
    }

    /// <summary>A ship's row asked for its report in Tracking (its save id).</summary>
    public event Action<string>? OpenShipRequested;

    public ObservableCollection<VesselTreeItem> Tree { get; } = [];

    public string Search { get => _search; set { if (SetProperty(ref _search, value)) Rebuild(); } }

    public bool IsEmpty => Tree.Count == 0;

    public string Empty => _designs.Entries.Count == 0
        ? "No saved designs: link a KSP save (KSP › Link save…) and save a ship in the VAB or SPH."
        : "No design matches.";

    /// <summary>The picked design's report (a <see cref="DesignDetailViewModel"/>), or null.</summary>
    public object? Detail { get => _detail; private set => SetProperty(ref _detail, value); }

    /// <summary>The Design report tab's title: "Kerb Shuttle mk2 Report".</summary>
    public string ReportTitle { get => _reportTitle; private set => SetProperty(ref _reportTitle, value); }

    public string? ScreenshotsFolder => null;
    public bool IsPreview => false;

    /// <summary>Mission links can change while the app runs: the report reads them again when asked.</summary>
    public void RefreshDetail()
    {
        if (_selectedPath is not null && Find(_selectedPath) is { } item) Select(item);
    }

    public void Select(VesselTreeItem? item)
    {
        if (item?.Craft is not { } craft) return;
        _selectedPath = craft.Path;
        Detail = _designs.Entries.FirstOrDefault(d => d.File.Path == craft.Path) is { Report: { } report }
            ? new DesignDetailViewModel(report, craft) { Ships = ShipsOf(craft.Path), ShipChoices = ChoicesFor(craft.Path), ShipActions = Actions() }
            : null;
        ReportTitle = Detail is null ? "Design report" : $"{item.Title} Report";
    }

    private void OnSyncChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SaveSync.Save)) RefreshDetail();
    }

    private void Rebuild()
    {
        Tree.Clear();
        foreach (var facility in _designs.Entries.GroupBy(d => d.File.Facility))
        {
            var building = new VesselTreeItem(facility.Key, facility.Key == "VAB" ? "Vehicle Assembly Building" : "Spaceplane Hangar", "●");
            foreach (var design in facility)
            {
                if (design.Report is not { } report) continue;
                if (_search.Trim() is { Length: > 0 } text && !design.Title.Contains(text, StringComparison.OrdinalIgnoreCase)) continue;
                var dv = report.Stages.Count > 0 ? $"{Units.Dv(report.TotalDeltaVVacuum)} · {StageCount(report)} · " : "";
                building.Children.Add(new VesselTreeItem(design.Title, $"{dv}{Units.Tonnes(report.LaunchMassT)}", "◇", craft: design.File));
            }
            if (building.Children.Count > 0) Tree.Add(building);
        }
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(Empty));

        var leaves = Tree.SelectMany(b => b.Children).ToList();
        var selected = leaves.FirstOrDefault(i => i.Craft?.Path == _selectedPath) ?? leaves.FirstOrDefault();
        if (selected is null)
        {
            Detail = null;
            ReportTitle = "Design report";
            return;
        }
        selected.IsSelected = true;
        Select(selected);
    }

    private VesselTreeItem? Find(string path) => Tree.SelectMany(b => b.Children).FirstOrDefault(i => i.Craft?.Path == path);

    // Every vessel in the save, and the ones docked into others (they keep ids of their own).
    private List<SavedVessel> AllVessels() =>
        _sync.Save is { } save ? save.Vessels.Concat(save.Vessels.SelectMany(v => _sync.DockedIn(v).Select(p => p.Craft))).ToList() : [];

    /// <summary>
    /// The ships built from a design: those a mission flies with it, and those linked by hand (a hand link wins over a
    /// mission's, so a ship isn't listed twice).
    /// </summary>
    private IReadOnlyList<DesignShipRow> ShipsOf(string path)
    {
        var vessels = AllVessels().GroupBy(v => v.Id).ToDictionary(g => g.Key, g => g.First());
        var rows = new List<DesignShipRow>();
        var byHand = _profiles.DesignLinks().Where(l => SamePath(l.Value, path)).Select(l => l.Key).ToHashSet();
        foreach (var id in byHand)
        {
            var name = vessels.TryGetValue(id, out var v) ? v.Name : _profiles.NameOf(id) ?? id;
            rows.Add(Row(id, name, v, "Linked by hand", canUnlink: v is not null));
        }
        foreach (var group in _missions.DesignLinks().Where(l => SamePath(l.DesignPath, path) && !byHand.Contains(l.VesselId)).GroupBy(l => l.VesselId))
        {
            // A mission's vessel that's gone from the save isn't one of the ships any more.
            if (!vessels.TryGetValue(group.Key, out var v)) continue;
            var missions = group.Select(l => l.Mission).Distinct().ToList();
            rows.Add(Row(group.Key, v.Name, v, (missions.Count == 1 ? "Mission: " : "Missions: ") + string.Join(", ", missions), canUnlink: false));
        }
        return rows.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private DesignShipRow Row(string id, string name, SavedVessel? vessel, string how, bool canUnlink) => new(
        name,
        vessel is null ? "not in the save now" : $"{_profiles.RoleOf(vessel)} · {VesselsViewModel.Situation(vessel.Situation)}{(vessel.Orbit?.BodyName is { } body ? " " + body : "")}",
        how,
        canUnlink,
        new RelayCommand(() => OpenShipRequested?.Invoke(id), () => vessel is not null),
        new RelayCommand(() => { if (vessel is not null) Unlink(vessel); }));

    /// <summary>Ships that could be linked: craft in the save (no debris, asteroids or flags) not already built from it.</summary>
    private IReadOnlyList<DesignShipChoice> ChoicesFor(string path)
    {
        var linked = _profiles.DesignLinks();
        var mine = linked.Where(l => SamePath(l.Value, path)).Select(l => l.Key).ToHashSet();
        return AllVessels().Where(v => SaveImport.IsUsuallyWanted(v) && !mine.Contains(v.Id))
            .GroupBy(v => v.Id).Select(g => g.First())
            .OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(v => new DesignShipChoice(v, linked.TryGetValue(v.Id, out var other)
                ? $"{v.Name} (now linked to {System.IO.Path.GetFileNameWithoutExtension(other)})"
                : $"{v.Name} · {_profiles.RoleOf(v)}"))
            .ToList();
    }

    private DesignShipActions Actions() => new(
        v => { if (_selectedPath is { } path) _profiles.SetDesign(v, path); },
        Unlink,
        id => OpenShipRequested?.Invoke(id));

    private void Unlink(SavedVessel vessel) => _profiles.SetDesign(vessel, null);

    private static bool SamePath(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string StageCount(DesignReport report) => report.Stages.Count == 1 ? "1 stage" : $"{report.Stages.Count} stages";
}
