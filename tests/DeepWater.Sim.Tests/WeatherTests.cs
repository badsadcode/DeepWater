using DeepWater.Sim;
using Xunit;

namespace DeepWater.Sim.Tests;

public class WeatherTests
{
    private static readonly DateTime Start = new(2026, 3, 9, 3, 47, 0);

    [Fact]
    public void SameSeedSameWeather()
    {
        var a = new WeatherTimeline(42);
        var b = new WeatherTimeline(42);
        // Query b out of order: lazily generated spells must not depend on the order of questions.
        b.At(Start.AddDays(20));
        for (int h = 0; h < 200; h += 7)
            Assert.Equal(a.At(Start.AddHours(h)), b.At(Start.AddHours(h)));
    }

    [Fact]
    public void WeatherChangesSmoothly()
    {
        var w = new WeatherTimeline(7);
        var prev = w.At(Start);
        for (int m = 1; m < 60 * 24 * 10; m++)
        {
            var now = w.At(Start.AddMinutes(m));
            Assert.True(Math.Abs(now.WindSpeed - prev.WindSpeed) < 0.6, $"wind jumped at minute {m}: {prev.WindSpeed:0.0} → {now.WindSpeed:0.0}");
            Assert.True(Math.Abs(SeaFrame.WrapDelta(now.WindFrom - prev.WindFrom)) < SeaFrame.Rad(2), $"wind direction jumped at minute {m}");
            Assert.True(Math.Abs(now.Rain - prev.Rain) < 0.1, $"rain jumped at minute {m}");
            prev = now;
        }
    }

    [Fact]
    public void AYearHasEveryKindOfWeather()
    {
        var w = new WeatherTimeline(3);
        var kinds = new HashSet<WeatherKind>();
        for (int h = 0; h < 24 * 365; h += 3) kinds.Add(w.KindAt(WeatherTimeline.Epoch.AddHours(h)));
        Assert.Equal(Enum.GetValues<WeatherKind>().Length, kinds.Count);
    }

    [Fact]
    public void StatesStayInRange()
    {
        var w = new WeatherTimeline(11);
        for (int h = 0; h < 24 * 120; h++)
        {
            var s = w.At(Start.AddHours(h));
            Assert.InRange(s.WindSpeed, 0.5, 32);
            Assert.InRange(s.Cloud, 0, 1);
            Assert.InRange(s.Rain, 0, 1);
            Assert.InRange(s.Visibility, 150, 41_000);
            Assert.InRange(s.Thunder, 0, 1);
        }
    }

    [Fact]
    public void FogOnlyInLightWinds()
    {
        var w = new WeatherTimeline(5);
        for (int h = 0; h < 24 * 200; h++)
        {
            var s = w.At(Start.AddHours(h));
            if (s.Visibility < 1000 && s.Rain < 0.5) Assert.True(s.WindSpeed < 8, $"fog in {s.WindSpeed:0} m/s wind at hour {h}");
        }
    }

    [Fact]
    public void HeavyRainCutsVisibility()
    {
        var w = new WeatherTimeline(9);
        for (int h = 0; h < 24 * 200; h++)
        {
            var s = w.At(Start.AddHours(h));
            if (s.Rain > 0.8) Assert.True(s.Visibility < 3000, $"heavy rain but visibility {s.Visibility:0} m");
        }
    }

    [Fact]
    public void GustsAverageOutToTheMeanWind()
    {
        var w = new WeatherTimeline(1);
        double sum = 0, max = 0, min = 9;
        for (int t = 0; t < 3600; t++)
        {
            double g = w.Gust(t, 15);
            sum += g;
            max = Math.Max(max, g);
            min = Math.Min(min, g);
        }
        Assert.InRange(sum / 3600, 0.95, 1.1);
        Assert.InRange(max, 1.2, 1.5);
        Assert.InRange(min, 0.7, 0.95);
    }
}

public class SeaStateTests
{
    private static WeatherState Wind(double from, double speed) => new(SeaFrame.Rad(from), speed, 0.5, 0, 20_000, 0);

    [Theory]
    [InlineData(8)]
    [InlineData(12)]
    [InlineData(20)]
    public void DevelopedSeaMatchesPiersonMoskowitz(double wind)
    {
        var sea = new SeaState(1, Wind(245, wind));
        double expected = 0.21 * wind * wind / SeaFrame.Gravity;
        Assert.InRange(sea.Waves.SignificantHeight, expected * 0.97, expected * 1.03);
    }

    [Fact]
    public void SeaBuildsSlowlyAfterTheWindRises()
    {
        var sea = new SeaState(1, Wind(245, 8));
        double before = sea.Waves.SignificantHeight;
        sea.Step(600, Wind(245, 20));
        double tenMinutes = sea.Waves.SignificantHeight;
        for (int i = 0; i < 6 * 6; i++) sea.Step(600, Wind(245, 20));
        double sixHours = sea.Waves.SignificantHeight;
        Assert.True(tenMinutes < before * 1.6, "a sea doesn't triple in ten minutes");
        Assert.InRange(sixHours, 0.9 * WaveSpectrum.SignificantHeight(20), 1.01 * WaveSpectrum.SignificantHeight(20));
    }

    [Fact]
    public void BigWindShiftCrossFadesWithoutAJump()
    {
        var sea = new SeaState(1, Wind(245, 12));
        double hs = sea.Waves.SignificantHeight;
        double height = sea.Waves.HeightAt(100, 50, 1000);
        sea.Step(1, Wind(330, 12)); // 85° veer: a new wind sea starts at zero
        Assert.True(sea.Waves.Waves.Count > WaveSpectrum.Count, "old and new seas overlap during the fade");
        Assert.InRange(sea.Waves.HeightAt(100, 50, 1000), height - 0.05, height + 0.05);
        for (int i = 0; i < 40; i++) sea.Step(60, Wind(330, 12));
        Assert.True(sea.Waves.Waves.Count <= WaveSpectrum.Count, "the old sea has faded out completely");
        Assert.InRange(sea.Waves.SignificantHeight, hs * 0.95, hs * 1.05);
        // Mean travel direction is now downwind of the new wind.
        double mean = Math.Atan2(sea.Waves.Waves.Sum(w => Math.Sin(w.Direction) * w.Amplitude), sea.Waves.Waves.Sum(w => Math.Cos(w.Direction) * w.Amplitude));
        Assert.InRange(Math.Abs(SeaFrame.WrapDelta(mean - SeaFrame.Rad(150))), 0, SeaFrame.Rad(20));
    }

    [Fact]
    public void NeverFlatCalm()
    {
        var sea = new SeaState(1, Wind(0, 0.5));
        Assert.True(sea.Waves.SignificantHeight > 0.3);
    }
}

public class ForecastTests
{
    [Theory]
    [InlineData(0.1, 0)]
    [InlineData(5.0, 3)]
    [InlineData(10.0, 5)]
    [InlineData(18.0, 8)]
    [InlineData(26.0, 10)]
    [InlineData(40.0, 12)]
    public void BeaufortScale(double ms, int force) => Assert.Equal(force, Forecast.Beaufort(ms));

    [Fact]
    public void ForcesAreWordedLikeTheBbc()
    {
        Assert.Equal("6", Forecast.Force(6));
        Assert.Equal("gale 8", Forecast.Force(8));
        Assert.Equal("severe gale 9", Forecast.Force(9));
    }

    [Fact]
    public void SeaAreasAlongTheFirstVoyage()
    {
        Assert.Equal("Plymouth", Forecast.SeaArea(new LatLon(49.9, -5.2)));   // off the Lizard
        Assert.Equal("Sole", Forecast.SeaArea(new LatLon(49.5, -8.0)));
        Assert.Equal("Dover", Forecast.SeaArea(new LatLon(51.0, 1.5)));
        Assert.Equal("North Atlantic", Forecast.SeaArea(new LatLon(45, -35)));
    }

    [Fact]
    public void ForecastReadsLikeAForecast()
    {
        var w = new WeatherTimeline(1947);
        var now = new DateTime(2026, 3, 9, 5, 20, 0);
        string text = Forecast.For(w, new LatLon(49.9, -5.2), now);
        Assert.StartsWith("Plymouth: ", text);
        Assert.Matches(@"^Plymouth: (North|Northeast|East|Southeast|South|Southwest|West|Northwest) ", text);
        Assert.Contains(". ", text);
        Assert.EndsWith(".", text);
        Assert.DoesNotContain("  ", text);
    }

    [Fact]
    public void CompassWords()
    {
        Assert.Equal("Southwest", Forecast.Compass(SeaFrame.Rad(225)));
        Assert.Equal("North", Forecast.Compass(SeaFrame.Rad(355)));
        Assert.Equal("W", Forecast.CompassShort(SeaFrame.Rad(268)));
    }
}
