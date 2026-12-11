using System.Collections.ObjectModel;
using System.Globalization;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Core.Models;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>A constellation released at a stop, shown after the leg that arrives there, with the phase that flies it.</summary>
public sealed class DeployRowViewModel : ObservableObject
{
    private readonly Action<int> _phaseChanged;
    private PhaseViewModel _phase;

    public DeployRowViewModel(string title, DeployResult result, PhaseViewModel phase, Action<int> phaseChanged, IList<PhaseViewModel> phases)
    {
        Title = title;
        Result = result;
        _phase = phase;
        _phaseChanged = phaseChanged;
        Phases = phases;
    }

    private IList<PhaseViewModel> Phases { get; }
    public string Title { get; }
    public DeployResult Result { get; }
    public string DvText => Format.Speed0(Result.CarrierDv);

    public string Detail => $"Into the carrier orbit {Format.Speed0(Result.EnterDv)}" +
                            (Result.ReturnDv > 0 ? $", back to circular after the last release {Format.Speed0(Result.ReturnDv)}" : "") +
                            $" · each satellite circularizes itself: {Format.Speed0(Result.SatelliteDv)}";

    public PhaseViewModel Phase
    {
        get => _phase;
        set { if (value is not null && SetProperty(ref _phase, value)) _phaseChanged(Phases.IndexOf(value)); }
    }
}

/// <summary>One leg of the route with its phase and options.</summary>
public sealed class LegRowViewModel : ObservableObject
{
    private readonly Action _changed;
    private readonly Action<string, double?> _editDv;
    private PhaseViewModel _phase;
    private bool _useAerobrake;
    private bool _includePlaneChange;

    public LegRowViewModel(RouteLeg leg, int number, string? sectionHeader, PhaseViewModel phase, LegSetting setting,
        Action changed, Action<string, double?> editDv)
    {
        Leg = leg;
        Number = number;
        SectionHeader = sectionHeader;
        _phase = phase;
        _useAerobrake = setting.UseAerobrake;
        _includePlaneChange = setting.IncludePlaneChange;
        _changed = changed;
        _editDv = editDv;
    }

    public RouteLeg Leg { get; }
    public int Number { get; }

    /// <summary>The stop this leg's segment arrives at.</summary>
    public int ToStop { get; init; }

    /// <summary>A constellation released at the stop this leg arrives at (last leg of a segment only).</summary>
    public DeployRowViewModel? Deploy { get; internal set; }
    public bool HasDeploy => Deploy is not null;

    /// <summary>"To stop 2: Kerbin — Low orbit (Dock at station)" on the first leg of each segment.</summary>
    public string? SectionHeader { get; }
    public bool HasSectionHeader => SectionHeader is not null;

    private string _stepText = "";

    /// <summary>On a segment's first leg: "flown by Relay B · done" (the vessel when the mission has several, and whether the step's done).</summary>
    public string StepText { get => _stepText; set => SetProperty(ref _stepText, value); }

    public string FromText => Leg.From.DisplayName;
    public string ToText => Leg.To.DisplayName;
    public bool HasPlaneChange => Leg.PlaneChangeDv > 0;
    public string PlaneChangeText => $"+{Leg.PlaneChangeDv:N0}";
    public bool CanAerobrake => Leg.CanAerobrake;
    public bool IsEdited => Leg.IsOverridden;

    /// <summary>A leg tool supplies this value, so it can't be typed over (change it in the tool).</summary>
    public bool IsFromTool => Leg.IsFromTool;

    /// <summary>The value comes from a leg tool or adds up several map edges, so it isn't typed here.</summary>
    public bool IsReadOnly => Leg.IsFromTool || Leg.IsCombined;
    public string DvToolTip => Leg.ToolNote is { } tool ? $"{tool} — change it in the leg's tool. Map value: {Leg.MapDeltaV:N0} m/s."
        : Leg.Parts is { } parts ? string.Join(" + ", parts.Select(p => $"{p.To.DisplayName} {p.DeltaV:N0} m/s")) + ". Edit the steps on the Δv map."
        : Leg.IsOverridden
        ? $"Edited — map value is {Leg.MapDeltaV:N0} m/s. Clear to restore. Applies to all missions."
        : "Map value. Type a new value to adjust it for all missions.";

    /// <summary>Editable: writes a map override for this edge (both directions).</summary>
    public string DvText
    {
        get => Leg.DeltaV.ToString("0", CultureInfo.CurrentCulture);
        set
        {
            var text = value.Trim();
            if (IsReadOnly) return;
            if (text.Length == 0) { _editDv(Leg.EdgeKey, null); return; }
            if (double.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out var dv)
                && dv >= 0 && dv != Leg.DeltaV)
                _editDv(Leg.EdgeKey, dv == Leg.MapDeltaV ? null : dv);
        }
    }

    public string Notes => string.Join(" · ", new[]
    {
        Leg.ToolNote,
        Leg.Parts is { } parts && !Leg.IsFromTool ? $"Via {parts[0].To.Label}: {string.Join(" + ", parts.Select(p => p.DeltaV.ToString("N0", CultureInfo.CurrentCulture)))} m/s" : null,
        Leg.IsFromTool ? null : Leg.FlightTime is { } t ? $"Flight ≈ {t}" : null,
        Leg.CanAerobrake && Leg.AerobrakeDv > 0 ? $"Aerobraking possible (still needs a {Leg.AerobrakeDv:N0} m/s deorbit burn)"
            : Leg.CanAerobrake ? "Aerobraking possible" : null,
        Leg.To.JetEnginesPossible ? "Jet engines work here" : null,
    }.Where(s => s is not null));

    public PhaseViewModel Phase
    {
        get => _phase;
        set { if (value is not null && SetProperty(ref _phase, value)) _changed(); }
    }

    public bool UseAerobrake
    {
        get => _useAerobrake;
        set { if (SetProperty(ref _useAerobrake, value)) Changed(); }
    }

    public bool IncludePlaneChange
    {
        get => _includePlaneChange;
        set { if (SetProperty(ref _includePlaneChange, value)) Changed(); }
    }

    public LegSetting Setting(IList<PhaseViewModel> phases) => new(phases.IndexOf(Phase), UseAerobrake, IncludePlaneChange);

    public double EffectiveDv => MissionPlanner.EffectiveDv(Leg, new LegSetting(0, UseAerobrake, IncludePlaneChange));
    public string EffectiveText => Format.Speed0(EffectiveDv);

    private void Changed()
    {
        OnPropertyChanged(nameof(EffectiveDv));
        OnPropertyChanged(nameof(EffectiveText));
        _changed();
    }
}
