using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using KspFlightPlanner.Core;

namespace KspFlightPlanner.Data;

/// <summary>How much a <c>.kspmission</c> file carries (docs/PROGRAMS-AND-MISSIONS.md, "Import and export").</summary>
public enum PackageLevel
{
    /// <summary>Name, number, type, purpose, objectives, success criteria, risks; a program's report.</summary>
    Brief,
    /// <summary>Brief, plus the route, places, leg tools, phases, vessels and what each mission needs.</summary>
    Plan,
    /// <summary>Plan, plus each vessel's craft file and the program and mission flags.</summary>
    Full,
}

/// <summary>A craft file carried in a package: Ships/&lt;Editor&gt;/&lt;FileName&gt;.</summary>
public sealed record PackageCraft(string Editor, string FileName, byte[] Bytes);

/// <summary>One mission in a package, as written: nothing from the save it was flown in (links, ticks, dates, outcome).</summary>
public sealed record PackageMission(string Name, string? Number, MissionReport Report)
{
    /// <summary>The route and vessels (Plan and Full); null in a Brief.</summary>
    public MissionDefinition? Definition { get; init; }

    /// <summary>The missions in the package it needs first, by their place in <see cref="MissionPackage.Missions"/>.</summary>
    public IReadOnlyList<int> Needs { get; init; } = [];

    /// <summary>Its patch (Full).</summary>
    [JsonIgnore] public byte[]? Flag { get; init; }

    /// <summary>Missions already in the planner it needs first (picked in the import wizard), by id.</summary>
    [JsonIgnore] public IReadOnlyList<long> ExistingNeeds { get; init; } = [];

    /// <summary>
    /// Set when the import wizard linked one of its vessels to a craft already flying in the save: it comes in as In
    /// flight, started at the craft's launch (game time), rather than as a Draft.
    /// </summary>
    [JsonIgnore] public double? FlyingSinceUt { get; init; }
}

/// <summary>The program in a package (when a whole program was exported).</summary>
public sealed record PackageProgram(string Name, string Code, string? Overview, ProgramReport Report)
{
    [JsonIgnore] public byte[]? Flag { get; init; }
}

/// <summary>What an import did.</summary>
public sealed record PackageImportResult(long? ProgramId, IReadOnlyList<long> MissionIds, IReadOnlyList<string> CraftsWritten);

/// <summary>
/// A mission, or a program and its missions, as one file to share: <c>&lt;name&gt;.kspmission</c>, a zip holding
/// <c>manifest.json</c>, <c>program.json</c>, <c>missions/NN.json</c>, <c>flags/*.png</c> and <c>crafts/VAB|SPH/*.craft</c>.
/// Exported missions lose everything that belongs to the save they were flown in; imported ones arrive as Drafts.
/// </summary>
public sealed class MissionPackage
{
    public const string Extension = ".kspmission";
    public const string Format = "kspmission";
    public const int FormatVersion = 1;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public PackageLevel Level { get; init; }
    public string? AppVersion { get; init; }
    public PackageProgram? Program { get; init; }
    public IReadOnlyList<PackageMission> Missions { get; init; } = [];
    public IReadOnlyList<PackageCraft> Crafts { get; init; } = [];

    /// <summary>Milestones (by title) the import wizard adds to the program the missions join, so objectives can serve them.</summary>
    public IReadOnlyList<string> MilestonesToAdd { get; init; } = [];

    /// <summary>The same package with other missions (the import wizard's fixes).</summary>
    public MissionPackage With(IReadOnlyList<PackageMission> missions) => new()
    {
        Level = Level, AppVersion = AppVersion, Program = Program, Missions = missions, Crafts = Crafts, MilestonesToAdd = MilestonesToAdd,
    };

    /// <summary>The same package adding a milestone to the program the missions join.</summary>
    public MissionPackage WithMilestone(string title) => new()
    {
        Level = Level, AppVersion = AppVersion, Program = Program, Missions = Missions, Crafts = Crafts,
        MilestonesToAdd = MilestonesToAdd.Contains(title) ? MilestonesToAdd : [.. MilestonesToAdd, title],
    };

    /// <summary>"Plan of the program FROST (3 missions, 2 craft files)".</summary>
    public string Summary =>
        $"{Level} of " + (Program is { } p ? $"the program {(p.Code.Length > 0 ? p.Code : p.Name)} ({Plural(Missions.Count, "mission")})"
            : Missions.Count == 1 ? $"the mission {Missions[0].Number ?? Missions[0].Name}" : Plural(Missions.Count, "mission"))
        + (Crafts.Count > 0 ? $", {Plural(Crafts.Count, "craft file")}" : "");

    private static string Plural(int n, string what) => $"{n} {what}{(n == 1 ? "" : "s")}";

    // ---------------- Export ----------------

    /// <summary>
    /// Builds a package from saved missions (and their program, when <paramref name="program"/> is given).
    /// <paramref name="locations"/> are the Locations pane's places, so stops at them travel as the mission's own places.
    /// <paramref name="flagOf"/> and <paramref name="craftOf"/> give flags and craft files for Full (null: none).
    /// </summary>
    public static MissionPackage Export(PackageLevel level, MissionProgram? program, IReadOnlyList<SavedMission> missions,
        IReadOnlyList<CustomLocation> locations, string? appVersion = null,
        Func<long?, byte[]?>? flagOf = null, Func<string, PackageCraft?>? craftOf = null)
    {
        var full = level == PackageLevel.Full;
        var crafts = new List<PackageCraft>();
        var index = missions.Select((m, i) => (m.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var packed = new List<PackageMission>();
        foreach (var m in missions)
        {
            MissionDefinition? definition = null;
            if (level >= PackageLevel.Plan)
            {
                definition = Strip(m.Definition, locations);
                if (full && craftOf is not null)
                    definition = definition with
                    {
                        Vessels = definition.AllVessels.Select(v =>
                        {
                            if (m.Definition.AllVessels.FirstOrDefault(o => o.Tag == v.Tag)?.DesignPath is not { } path || craftOf(path) is not { } craft) return v;
                            if (!crafts.Any(c => c.Editor == craft.Editor && c.FileName == craft.FileName)) crafts.Add(craft);
                            return v with { DesignPath = $"{craft.Editor}/{craft.FileName}" };
                        }).ToList(),
                    };
            }
            packed.Add(new PackageMission(m.Name, m.Info.Number, StripReport(m.Info.Report))
            {
                Definition = definition,
                Needs = level >= PackageLevel.Plan ? m.Info.Needs.Where(index.ContainsKey).Select(id => index[id]).ToList() : [],
                Flag = full ? flagOf?.Invoke(m.Id) : null,
            });
        }
        return new MissionPackage
        {
            Level = level,
            AppVersion = appVersion,
            Program = program is null ? null : new PackageProgram(program.Name, program.Code, program.Notes, StripReport(program.Report))
            {
                Flag = full ? flagOf?.Invoke(null) : null,
            },
            Missions = packed,
            Crafts = crafts,
        };
    }

    /// <summary>The route without the save: no done ticks, no links to vessels, designs only by file name, places carried.</summary>
    private static MissionDefinition Strip(MissionDefinition d, IReadOnlyList<CustomLocation> locations)
    {
        // A stop (or rendezvous) at a Locations-pane place carries the place with it, as one of the mission's own.
        var places = (d.Places ?? []).ToList();
        var nextId = places.Count == 0 ? CustomLocation.MissionPlaceIdBase : places.Max(p => p.Id) + 1;
        var moved = new Dictionary<long, long>();
        long Carry(long id)
        {
            if (id >= CustomLocation.MissionPlaceIdBase || places.Any(p => p.Id == id)) return id;
            if (moved.TryGetValue(id, out var to)) return to;
            if (locations.FirstOrDefault(l => l.Id == id) is not { } place) return id;
            places.Add(place with { Id = nextId });
            moved[id] = nextId;
            return nextId++;
        }
        string Key(string key) => key.StartsWith("custom.", StringComparison.Ordinal) && long.TryParse(key[7..], out var id) ? $"custom.{Carry(id)}" : key;

        var stops = d.Stops.Select(s => s with
        {
            NodeKey = Key(s.NodeKey),
            Done = null,
            Events = s.Events?.Select(e => e with { Done = null }).ToList(),
            Rendezvous = s.Rendezvous is { } r ? r with { TargetLocationId = Carry(r.TargetLocationId) } : null,
        }).ToList();
        var vessels = d.AllVessels.Select(v => v with { SaveVesselId = null, RootUid = null, DesignPath = DesignName(v.DesignPath) }).ToList();
        return d with { Stops = stops, Vessels = vessels, DesignPath = null, Places = places.Count > 0 ? places : null };
    }

    /// <summary>A design as its file name (Ships/VAB/Probe.craft → VAB/Probe.craft); a craft in flight has none to carry.</summary>
    private static string? DesignName(string? path)
    {
        if (path is null || path.StartsWith("vessel:", StringComparison.Ordinal)) return null;
        var file = Path.GetFileName(path);
        var editor = Path.GetFileName(Path.GetDirectoryName(path) ?? "");
        return editor is "VAB" or "SPH" ? $"{editor}/{file}" : file;
    }

    private static MissionReport StripReport(MissionReport r) => r with
    {
        Objectives = r.Objectives.Select(o => o with { Done = false }).ToList(),
        OutcomeSummary = null,
    };

    private static ProgramReport StripReport(ProgramReport r) => r with
    {
        Objectives = r.Objectives.Select(o => o with { Done = false }).ToList(),
        Milestones = r.Milestones.Select(m => m with { Done = false, DoneUt = null }).ToList(),
        Related = [],
        EstablishedUt = null,
        EndUt = null,
    };

    // ---------------- File ----------------

    public void Write(Stream stream)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
        void Text(string name, object value)
        {
            using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open());
            w.Write(JsonSerializer.Serialize(value, Json));
        }
        void Bytes(string name, byte[] bytes)
        {
            using var s = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
            s.Write(bytes);
        }

        Text("manifest.json", new Manifest(Format, FormatVersion, Level, AppVersion, DateTime.UtcNow, Program is not null, Missions.Count));
        if (Program is { } program)
        {
            Text("program.json", program);
            if (program.Flag is { } flag) Bytes("flags/program.png", flag);
        }
        for (var i = 0; i < Missions.Count; i++)
        {
            Text($"missions/{i + 1:00}.json", Missions[i]);
            if (Missions[i].Flag is { } flag) Bytes($"flags/mission-{i + 1:00}.png", flag);
        }
        foreach (var craft in Crafts) Bytes($"crafts/{craft.Editor}/{craft.FileName}", craft.Bytes);
    }

    /// <summary>
    /// Reads a package: the zip form, or the single JSON file form (docs/KSPMISSION-FORMAT.md) that people and other tools
    /// can write by hand. Throws <see cref="InvalidDataException"/> for a file that isn't one (or is from a newer app).
    /// </summary>
    public static MissionPackage Read(Stream stream)
    {
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        var bytes = copy.ToArray();
        var zipped = bytes.Length >= 2 && bytes[0] == (byte)'P' && bytes[1] == (byte)'K';
        return Normalized(zipped ? ReadZip(new MemoryStream(bytes)) : ReadJson(bytes));
    }

    private static MissionPackage ReadJson(byte[] bytes)
    {
        SingleFile? file;
        try { file = JsonSerializer.Deserialize<SingleFile>(bytes, Json); }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"This isn't a mission file: {ex.Message}", ex);
        }
        if (file is null || !string.Equals(file.Format, Format, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"This isn't a mission file: it needs \"format\": \"{Format}\".");
        if (file.Version > FormatVersion)
            throw new InvalidDataException($"This mission file is from a newer version of the planner ({file.App}): update to import it.");
        var missions = file.Missions ?? [];
        return new MissionPackage
        {
            Level = file.Level ?? (missions.Any(m => m.Definition is not null) ? PackageLevel.Plan : PackageLevel.Brief),
            AppVersion = file.App,
            Program = file.Program,
            Missions = missions.Select((m, i) => m with { Needs = (m.Needs ?? []).Where(n => n >= 0 && n < missions.Count && n != i).ToList() }).ToList(),
        };
    }

    /// <summary>A package in one JSON file: no craft files or flags (those need the zip form).</summary>
    private sealed record SingleFile(string? Format, int Version, PackageLevel? Level, string? App, PackageProgram? Program, IReadOnlyList<PackageMission>? Missions);

    /// <summary>Writes the single JSON file form (Brief or Plan: craft files and flags need the zip form).</summary>
    public void WriteJson(Stream stream)
    {
        using var w = new StreamWriter(stream, leaveOpen: true);
        w.Write(JsonSerializer.Serialize(new SingleFile(Format, FormatVersion, Level, AppVersion, Program, Missions), Json));
    }

    /// <summary>
    /// Fills in what a hand-written file may leave out (lists, reports) and drops what can't be used (stops without a
    /// place), so the rest of the planner never sees a null list.
    /// </summary>
    private static MissionPackage Normalized(MissionPackage p)
    {
        static MissionReport Report(MissionReport? r) => (r ?? new MissionReport()) with
        {
            Objectives = (r?.Objectives ?? []).Where(o => !string.IsNullOrWhiteSpace(o?.Title)).ToList(),
            Risks = (r?.Risks ?? []).Where(k => !string.IsNullOrWhiteSpace(k?.Risk)).ToList(),
        };
        static MissionDefinition? Definition(MissionDefinition? d)
        {
            if (d is null) return null;
            var stops = (d.Stops ?? []).Where(s => !string.IsNullOrWhiteSpace(s?.NodeKey)).Select(s => s with { NodeKey = s.NodeKey.Trim().ToLowerInvariant() }).ToList();
            var vessels = (d.Vessels ?? []).Where(v => !string.IsNullOrWhiteSpace(v?.Tag)).Select(v => v with { Name = string.IsNullOrWhiteSpace(v.Name) ? "Vessel " + v.Tag : v.Name }).ToList();
            // A route starts on a surface: Kerbin's, unless the file starts it on another (and goes on from there).
            if (stops.Count > 0 && (!stops[0].NodeKey.EndsWith(".surface", StringComparison.Ordinal) || stops.Count == 1 && stops[0].NodeKey != "kerbin.surface"))
                stops.Insert(0, new MissionStop("kerbin.surface"));
            if (stops.Count == 0) return null;
            return d with { Stops = stops, Phases = d.Phases ?? [], Legs = d.Legs ?? [], Vessels = vessels.Count > 0 ? vessels : null };
        }
        static ProgramReport ProgramReport(ProgramReport? r) => (r ?? new ProgramReport()) with
        {
            Destinations = (r?.Destinations ?? []).Where(d => !string.IsNullOrWhiteSpace(d?.Body)).ToList(),
            Objectives = (r?.Objectives ?? []).Where(o => !string.IsNullOrWhiteSpace(o?.Title)).ToList(),
            Milestones = (r?.Milestones ?? []).Where(m => !string.IsNullOrWhiteSpace(m?.Title)).ToList(),
            Risks = (r?.Risks ?? []).Where(k => !string.IsNullOrWhiteSpace(k?.Risk)).ToList(),
            Related = [],
        };
        return new MissionPackage
        {
            Level = p.Level,
            AppVersion = p.AppVersion,
            Program = p.Program is { } program
                ? program with { Name = string.IsNullOrWhiteSpace(program.Name) ? "Imported program" : program.Name.Trim(), Code = (program.Code ?? "").Trim().ToUpperInvariant(), Report = ProgramReport(program.Report) }
                : null,
            Missions = p.Missions.Select(m => m with
            {
                Name = string.IsNullOrWhiteSpace(m.Name) ? "Imported mission" : m.Name.Trim(),
                Report = Report(m.Report),
                Definition = Definition(m.Definition),
                Needs = m.Needs ?? [],
            }).ToList(),
            Crafts = p.Crafts,
        };
    }

    /// <summary>
    /// What won't import as written: places the Δv map doesn't have (those stops are dropped when the mission opens),
    /// vessels named by steps but not listed. Empty when all is well.
    /// </summary>
    public IReadOnlyList<string> Problems(DeltaVMap map)
    {
        var problems = new List<string>();
        foreach (var m in Missions)
        {
            if (m.Definition is not { } d) continue;
            var label = m.Number is { Length: > 0 } n ? n : m.Name;
            var places = (d.Places ?? []).Select(p => p.Key).ToHashSet();
            var unknown = d.Stops.Select(s => s.NodeKey).Where(k => !map.TryGet(k, out _) && !places.Contains(k)).Distinct().ToList();
            if (unknown.Count > 0) problems.Add($"{label}: unknown places {string.Join(", ", unknown)} (dropped when it opens)");
            var tags = d.AllVessels.Select(v => v.Tag).ToHashSet();
            var missing = d.Stops.Select(s => s.FlownBy).Concat(d.Stops.SelectMany(s => s.Events ?? []).SelectMany(e => new[] { e.Vessel, e.Other }))
                .Where(t => t is not null && !tags.Contains(t)).Distinct().ToList();
            if (missing.Count > 0) problems.Add($"{label}: steps name vessels it doesn't list: {string.Join(", ", missing)}");
        }
        return problems;
    }

    private static MissionPackage ReadZip(Stream stream)
    {
        try
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            T? Json<T>(string name)
            {
                if (zip.GetEntry(name) is not { } entry) return default;
                using var s = entry.Open();
                return JsonSerializer.Deserialize<T>(s, MissionPackage.Json);
            }
            byte[]? Bytes(string name)
            {
                if (zip.GetEntry(name) is not { } entry) return null;
                using var s = entry.Open();
                using var copy = new MemoryStream();
                s.CopyTo(copy);
                return copy.ToArray();
            }

            var manifest = Json<Manifest>("manifest.json");
            if (manifest is null || manifest.Format != Format) throw new InvalidDataException("This isn't a mission file (no manifest).");
            if (manifest.Version > FormatVersion)
                throw new InvalidDataException($"This mission file is from a newer version of the planner ({manifest.App}): update to import it.");

            var program = manifest.HasProgram ? Json<PackageProgram>("program.json") : null;
            if (program is not null) program = program with { Flag = Bytes("flags/program.png") };
            var missions = new List<PackageMission>();
            for (var i = 0; i < manifest.Missions; i++)
            {
                var m = Json<PackageMission>($"missions/{i + 1:00}.json") ?? throw new InvalidDataException($"Mission {i + 1} is missing from the file.");
                missions.Add(m with { Flag = Bytes($"flags/mission-{i + 1:00}.png"), Needs = m.Needs.Where(n => n >= 0 && n < manifest.Missions && n != i).ToList() });
            }
            var crafts = zip.Entries
                .Where(e => e.FullName.StartsWith("crafts/", StringComparison.Ordinal) && e.FullName.EndsWith(".craft", StringComparison.OrdinalIgnoreCase))
                .Select(e =>
                {
                    var parts = e.FullName.Split('/');
                    using var s = e.Open();
                    using var copy = new MemoryStream();
                    s.CopyTo(copy);
                    return parts.Length == 3 && parts[1] is "VAB" or "SPH" ? new PackageCraft(parts[1], parts[2], copy.ToArray()) : null;
                })
                .OfType<PackageCraft>()
                .ToList();
            return new MissionPackage { Level = manifest.Level, AppVersion = manifest.App, Program = program, Missions = missions, Crafts = crafts };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException)
        {
            throw new InvalidDataException("The mission file is damaged: " + ex.Message, ex);
        }
    }

    private sealed record Manifest(string Format, int Version, PackageLevel Level, string? App, DateTime ExportedUtc, bool HasProgram, int Missions);

    // ---------------- Import ----------------

    /// <summary>
    /// Adds the package's missions as Drafts. <paramref name="intoProgram"/>: the program they join, numbered after its
    /// own; null makes a program from the package's (keeping its numbers), or none if it has no program.
    /// <paramref name="shipsFolder"/>: the save's Ships folder to copy craft files into (null: craft files aren't copied,
    /// and vessels keep a design only where the save already has a craft of that name).
    /// </summary>
    public PackageImportResult Import(MissionRepository repo, MissionProgram? intoProgram, string? shipsFolder)
    {
        var written = new List<string>();
        var designs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // VAB/Probe.craft → full path in the save
        if (shipsFolder is not null)
        {
            foreach (var craft in Crafts)
            {
                var path = WriteCraft(shipsFolder, craft);
                designs[$"{craft.Editor}/{craft.FileName}"] = path;
                written.Add(path);
            }
        }

        long? programId = intoProgram?.Id;
        var newMilestones = MilestonesToAdd.Select(t => new ProgramMilestone(t)).ToList();
        if (intoProgram is null && Program is { } p)
        {
            var code = UniqueCode(p.Code, repo.GetPrograms());
            var report = p.Report with { Milestones = [.. p.Report.Milestones, .. newMilestones.Where(n => p.Report.Milestones.All(m => m.Title != n.Title))] };
            programId = repo.AddProgram(p.Name, code, p.Overview, report);
            if (p.Flag is { } flag) repo.SetProgramFlag(programId.Value, flag);
        }
        var program = programId is { } pid ? repo.GetPrograms().FirstOrDefault(x => x.Id == pid) : null;
        if (intoProgram is not null && program is not null && newMilestones.Any(n => program.Report.Milestones.All(m => m.Title != n.Title)))
        {
            program = program with
            {
                Report = program.Report with { Milestones = [.. program.Report.Milestones, .. newMilestones.Where(n => program.Report.Milestones.All(m => m.Title != n.Title))] },
            };
            repo.UpdateProgram(program);
        }

        var ids = new List<long>();
        foreach (var m in Missions)
        {
            var number = intoProgram is not null && program is not null ? repo.NextNumber(program) : m.Number;
            // A brief has no route: it starts as Kerbin › low Kerbin orbit, for the planner to take on from there
            // (a mission is kept only with somewhere to go).
            var definition = m.Definition is { Stops.Count: >= 2 } d ? d : new MissionDefinition([new("kerbin.surface"), new("kerbin.lo")], [], []);
            definition = definition with
            {
                Vessels = definition.AllVessels.Select(v => v with { DesignPath = Design(v.DesignPath, designs, shipsFolder) }).ToList(),
            };
            var needs = m.Needs.Where(n => n < ids.Count).Select(n => ids[n]).Concat(m.ExistingNeeds).Distinct().ToList(); // needs come before in the file
            var info = m.FlyingSinceUt is { } since ? new MissionInfo(programId, number, MissionState.InFlight, since) : new MissionInfo(programId, number);
            var id = repo.Add(m.Name, definition, info with { Report = m.Report, Needs = needs });
            if (m.Flag is { } flag) repo.SetMissionFlag(id, flag);
            ids.Add(id);
        }
        // Needs on missions later in the file: set once they all have ids.
        for (var i = 0; i < Missions.Count; i++)
        {
            if (!Missions[i].Needs.Any(n => n >= i)) continue;
            if (repo.Get(ids[i]) is not { } saved) continue;
            repo.Update(ids[i], saved.Name, saved.Definition, saved.Info with { Needs = Missions[i].Needs.Select(n => ids[n]).Concat(Missions[i].ExistingNeeds).Distinct().ToList() });
        }
        return new PackageImportResult(programId, ids, written);
    }

    /// <summary>A design carried by name: the craft copied in, else one of that name already in the save, else none.</summary>
    private static string? Design(string? name, IReadOnlyDictionary<string, string> copied, string? shipsFolder)
    {
        if (name is null) return null;
        if (name.StartsWith("vessel:", StringComparison.Ordinal)) return name; // a craft in flight, linked in the import wizard
        if (copied.TryGetValue(name, out var path)) return path;
        if (shipsFolder is null) return null;
        var there = Path.Combine(shipsFolder, name.Replace('/', Path.DirectorySeparatorChar));
        return File.Exists(there) ? there : null;
    }

    /// <summary>Copies a craft into Ships/VAB or SPH, never over a file there: a clash gets " (imported)", then a number.</summary>
    public static string WriteCraft(string shipsFolder, PackageCraft craft)
    {
        var folder = Path.Combine(shipsFolder, craft.Editor);
        Directory.CreateDirectory(folder);
        var stem = Path.GetFileNameWithoutExtension(string.Concat(craft.FileName.Split(Path.GetInvalidFileNameChars())));
        if (stem.Length == 0) stem = "Imported craft";
        var path = Path.Combine(folder, stem + ".craft");
        for (var n = 1; File.Exists(path); n++)
            path = Path.Combine(folder, $"{stem} (imported{(n == 1 ? "" : $" {n}")}).craft");
        File.WriteAllBytes(path, craft.Bytes);
        return path;
    }

    /// <summary>The code, or with a number after it when a program already uses it (FROST → FROST2).</summary>
    private static string UniqueCode(string code, IReadOnlyList<MissionProgram> programs)
    {
        if (code.Length == 0 || programs.All(p => !p.Code.Equals(code, StringComparison.OrdinalIgnoreCase))) return code;
        for (var n = 2; ; n++)
            if (programs.All(p => !p.Code.Equals(code + n, StringComparison.OrdinalIgnoreCase))) return code + n;
    }
}
