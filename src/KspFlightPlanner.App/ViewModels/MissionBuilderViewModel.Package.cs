using System.IO;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>What the Export window shows and gives back.</summary>
public sealed class PackageExportChoice(string what, bool hasProgram, int missions, int craftFiles)
{
    /// <summary>"the program FROST and its 3 missions", "the mission FROST-02 Probe".</summary>
    public string What { get; } = what;
    public bool HasProgram { get; } = hasProgram;
    public int Missions { get; } = missions;

    /// <summary>Craft files the vessels' designs point at that exist (Full carries them).</summary>
    public int CraftFiles { get; } = craftFiles;

    public PackageLevel Level { get; set; } = PackageLevel.Plan;

    /// <summary>Set by the window: the file to write.</summary>
    public string? Path { get; set; }

    public string SuggestedFileName { get; init; } = "mission" + MissionPackage.Extension;
}

/// <summary>What the Import window shows and gives back.</summary>
public sealed class PackageImportChoice(MissionPackage package, IReadOnlyList<MissionProgram> programs, string? saveName, bool canCopyCrafts)
{
    public MissionPackage Package { get; } = package;

    /// <summary>Where the missions can go: a new program from the file (when it has one), a program here, or none.</summary>
    public IReadOnlyList<Option> Targets { get; } =
    [
        .. package.Program is { } p ? [new Option(null, $"A new program: {p.Name}{(p.Code.Length > 0 ? $" ({p.Code})" : "")}", true)] : Array.Empty<Option>(),
        .. programs.Select(x => new Option(x, $"{x.Name}{(x.Code.Length > 0 ? $" ({x.Code})" : "")}: numbered after its missions", false)),
        new Option(null, "No program", false),
    ];

    public Option Target { get; set; } = null!;

    /// <summary>The missions in the file, a line each.</summary>
    public IReadOnlyList<string> MissionLines { get; } = package.Missions
        .Select(m => (m.Number is { Length: > 0 } n ? n + "  " : "") + m.Name + (m.Report.Purpose is { Length: > 0 } purpose ? $": {purpose}" : "")).ToList();

    public bool HasCrafts => Package.Crafts.Count > 0;
    public bool CanCopyCrafts { get; } = canCopyCrafts;

    /// <summary>"Copy 2 craft files into Protogen's Ships folder (never over a craft there)".</summary>
    public string CopyCraftsText => CanCopyCrafts
        ? $"Copy {Package.Crafts.Count} craft file{(Package.Crafts.Count == 1 ? "" : "s")} into {saveName}'s Ships folder (VAB/SPH; never over a craft there: a clash gets “(imported)”)"
        : "The file carries craft files: set the KSP folder and save in File › Settings to copy them in.";

    public bool CopyCrafts { get; set; } = canCopyCrafts;

    public sealed record Option(MissionProgram? Program, string Text, bool NewFromFile)
    {
        public override string ToString() => Text;
    }
}

public sealed partial class MissionBuilderViewModel
{
    public RelayCommand ExportCommand { get; private set; } = null!;
    public RelayCommand ImportCommand { get; private set; } = null!;

    /// <summary>Set by the window: shows the Export window (level, then where); true when a file was picked.</summary>
    public Func<PackageExportChoice, bool>? ShowExport { get; set; }

    /// <summary>Set by the window: picks a .kspmission file to import (null: cancelled).</summary>
    public Func<string?>? PickImportFile { get; set; }

    /// <summary>Set by the window: shows what a file holds and where it goes; true when Import was clicked.</summary>
    public Func<PackageImportChoice, bool>? ShowImport { get; set; }

    /// <summary>Set by the window: tells the user something went wrong (title, message).</summary>
    public Action<string, string>? ShowProblem { get; set; }

    private void InitPackages()
    {
        ExportCommand = new RelayCommand(Export, () => _missions is not null && (HasSelectedProgram || SelectedSavedMission is not null));
        ImportCommand = new RelayCommand(Import, () => _missions is not null);
    }

    /// <summary>Exports what's picked in Saved missions: a program with all its missions, or one mission.</summary>
    private void Export()
    {
        if (_missions is null || ShowExport is null) return;
        var program = _selectedProgramNode?.Program;
        IReadOnlyList<SavedMission> missions = program is not null ? ProgramDocument.Registry(program, _missions.GetAll())
            : SelectedSavedMission is { } item ? [item.Mission] : [];
        if (program is null && missions.Count == 0) return;
        var crafts = missions.SelectMany(m => m.Definition.AllVessels).Select(v => v.DesignPath)
            .Where(p => p is not null && !p.StartsWith("vessel:", StringComparison.Ordinal) && File.Exists(p)).Distinct().Count();
        var single = missions.Count == 1 && program is null ? missions[0] : null;
        var choice = new PackageExportChoice(
            program is not null ? $"the program {program.Name}{(program.Code.Length > 0 ? $" ({program.Code})" : "")} and its {missions.Count} mission{(missions.Count == 1 ? "" : "s")}"
                : $"the mission {(single!.Info.Number is { Length: > 0 } n ? n + " " : "")}{single.Name}",
            program is not null, missions.Count, crafts)
        {
            SuggestedFileName = (program is not null ? (program.Code.Length > 0 ? program.Code : program.Name) : single!.Info.Number ?? single.Name) + MissionPackage.Extension,
        };
        if (!ShowExport(choice) || choice.Path is not { } path) return;
        var package = MissionPackage.Export(choice.Level, program, missions, _locations.GetAll(), BuildInfo.Version,
            flagOf: id => id is { } missionId ? _missions.GetMissionFlag(missionId) : program is not null ? _missions.GetProgramFlag(program.Id) : null,
            craftOf: CraftOf);
        try
        {
            using var file = File.Create(path);
            package.Write(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowProblem?.Invoke("Export", $"Couldn't write the file: {ex.Message}");
        }
    }

    /// <summary>A design's craft file, to carry in a Full export.</summary>
    private static PackageCraft? CraftOf(string designPath)
    {
        if (designPath.StartsWith("vessel:", StringComparison.Ordinal) || !File.Exists(designPath)) return null;
        var editor = Path.GetFileName(Path.GetDirectoryName(designPath)) is "SPH" ? "SPH" : "VAB";
        try { return new PackageCraft(editor, Path.GetFileName(designPath), File.ReadAllBytes(designPath)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Imports a .kspmission file: shows what it holds, then adds its missions as Drafts.</summary>
    private void Import()
    {
        if (_missions is null || PickImportFile?.Invoke() is not { } path || ShowImport is null) return;
        MissionPackage package;
        try
        {
            using var file = File.OpenRead(path);
            package = MissionPackage.Read(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ShowProblem?.Invoke("Import", ex is InvalidDataException ? ex.Message : $"Couldn't read the file: {ex.Message}");
            return;
        }
        var ships = _sync?.InstallPath is { } install && _sync.SaveName is { } save && Directory.Exists(Path.Combine(install, "saves", save))
            ? CraftReader.ShipsFolder(install, save) : null;
        var choice = new PackageImportChoice(package, _missions.GetPrograms(), _sync?.SaveName, ships is not null);
        choice.Target = choice.Targets.FirstOrDefault(t => t.Program is not null && t.Program.Id == _treeProgram?.Id) ?? choice.Targets[0];
        if (!ShowImport(choice)) return;

        PackageImportResult result;
        try
        {
            result = package.Import(_missions, choice.Target.Program, choice.CopyCrafts ? ships : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowProblem?.Invoke("Import", $"Couldn't copy the craft files: {ex.Message}");
            return;
        }
        RefreshPrograms();
        RefreshSavedMissions();
        if (result.ProgramId is { } programId) TreeSelected(MissionTree.FirstOrDefault(n => n.Program?.Id == programId));
        if (result.CraftsWritten.Count > 0) _sync?.RefreshCrafts(); // craft files copied in show among the Rocket pane's designs
    }
}
