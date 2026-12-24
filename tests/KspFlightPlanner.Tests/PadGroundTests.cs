using KspFlightPlanner.LandingPad;

namespace KspFlightPlanner.Tests;

/// <summary>The folding landing pad's footing (mod/KspFlightPlanner.AddOns/LandingPad/PadGround.cs, built into the tests: it needs no KSP).</summary>
public class PadGroundTests
{
    private static readonly float[] AllRound = Enumerable.Range(0, 16).Select(i => i * MathF.PI / 8).ToArray();

    /// <summary>A plane falling toward a bearing (rad clockwise from +Z).</summary>
    private static Func<float, float, float> Slope(double deg, double toward) =>
        (x, z) => (float)(-Math.Tan(deg * Math.PI / 180) * (x * Math.Sin(toward) + z * Math.Cos(toward)));

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(10)]
    public void Every_leg_reaches_the_ground_and_the_deck_clears_it(double deg)
    {
        var ground = Slope(deg, 1);
        var pad = PadGround.Measure(ground, AllRound);
        Assert.Null(pad.Problem);
        Assert.Equal(deg, pad.SlopeDeg, 0.3);
        for (var i = 0; i < PadGround.LegCount; i++)
        {
            var a = PadGround.LegAngle(i);
            Assert.Equal(ground(MathF.Sin(a) * PadGround.LegRadius, MathF.Cos(a) * PadGround.LegRadius), pad.DeckBottom - pad.Legs[i], 0.001);
        }
        for (var a = 0f; a < 6.2f; a += 0.1f)
            Assert.True(pad.DeckBottom > ground(MathF.Sin(a) * PadGround.Radius, MathF.Cos(a) * PadGround.Radius));
    }

    [Fact]
    public void The_ramp_goes_on_the_high_side_and_ends_in_the_ground()
    {
        var ground = Slope(8, 0); // falls toward +Z, so it's high at the back
        var pad = PadGround.Measure(ground, AllRound);
        Assert.Equal(Math.PI, pad.RampAngle, 0.01);
        Assert.Equal(ground(0, -(PadGround.Radius + pad.RampLength)) - PadGround.RampToe, pad.DeckTop - PadGround.RampFall(pad.RampLength), 0.05);
        Assert.Equal(0, PadGround.Measure(ground, []).RampLength);
    }

    [Fact]
    public void A_ramp_with_no_room_for_its_toe_still_reaches_the_ground()
    {
        var ground = Slope(10, 0);
        var pad = PadGround.Measure(ground, [0f]); // down the low side, a long way
        var end = pad.DeckTop - PadGround.RampFall(pad.RampLength);
        Assert.True(pad.RampLength == 0 || end <= ground(0, PadGround.Radius + pad.RampLength) + 0.001f);
        var ledge = PadGround.Measure((_, z) => z > 10.2f ? float.NaN : 0, [0f]); // the ground stops just past where the ramp touches
        Assert.InRange(ledge.RampLength, 1.8f, 2.2f);
    }

    [Fact]
    public void Too_steep_or_no_ground_is_refused()
    {
        Assert.Contains("Too steep", PadGround.Measure(Slope(14, 0), AllRound).Problem);
        Assert.NotNull(PadGround.Measure((x, _) => x > 5 ? float.NaN : 0, AllRound).Problem);
    }
}
