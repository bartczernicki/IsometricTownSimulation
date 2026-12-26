using IsometricTownSimulation.Workers;

namespace IsometricTownSimulation.Components.Startup;

/// <summary>Controls that belong to one saved simulation, independent of its population seed.</summary>
public sealed class TownPlayback
{
    public string Weather { get; set; } = TownSimulation.StartWeather;
    public double EventFrequency { get; set; } = 1;
    public double Speed { get; set; } = 1;
    public bool Paused { get; set; }
    public bool DayCycle { get; set; } = TownSimulation.StartDayCycle;

    // ImportMemory rebuilds routines using the host's weather and event controls.
    // Install these before import, while the candidate is still offscreen.
    internal async Task ApplyTo(LifeHost host)
    {
        if (Weather is not ("clear" or "cloudy" or "windy" or "rain") ||
            Speed is not (.5 or 1 or 2 or 4) || EventFrequency is not (>= 0 and <= 3))
            throw new InvalidDataException("The saved town has invalid playback settings.");

        await host.Configure("weather", Weather);
        await host.Configure("eventFrequency", EventFrequency);
        await host.Configure("speed", Speed);
        await host.Configure("dayCycle", DayCycle);
        await host.Configure("paused", Paused);
    }
}
